using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NetVips;
using Npgsql;
using SpotMatch.Api.Modules.Boards;
using SpotMatch.Api.Modules.Spots;
using SpotMatch.Api.Modules.Voting;

namespace SpotMatch.IntegrationTests;

[Collection("Integration")]
public sealed class SpotsAndMediaTests(IntegrationTestFixture fixture)
{
    [Fact]
    public async Task CreateUploadModerateAndDeckPagination_ShouldWorkEndToEndWithMinioAndOutbox()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(200_001, "SpotAdmin");
        var member = await fixture.CreateAuthenticatedClientAsync(200_002, "SpotMember");

        var boardResponse = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Kyoto Cafes", null, "Food", MatchRule.Majority));
        var board = await boardResponse.Content.ReadFromJsonAsync<BoardDetailDto>();
        var joinResp = await member.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board!.InviteCode));
        joinResp.EnsureSuccessStatusCode();

        var spot1 = await CreateAndApproveSpotAsync(admin, board.Id, "Kurasu Coffee", "Kyoto Station");
        var spot2 = await CreateAndApproveSpotAsync(admin, board.Id, "Arabica Higashiyama", "Higashiyama");
        var spot3 = await CreateAndApproveSpotAsync(admin, board.Id, "Weekenders Coffee", "Nakagyo");

        await using var conn = new NpgsqlConnection(fixture.PostgresConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT to_regclass('wolverine.wolverine_outgoing_envelopes')::text";
        Assert.NotNull(await cmd.ExecuteScalarAsync());

        await TestEventCollector.WaitUntilAsync(() =>
            fixture.Events.EnrichmentRequests.Count(e => e.BoardId == board.Id) == 3);

        using var img = Image.Black(1600, 800);
        var pngBytes = img.PngsaveBuffer();

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(pngBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "file", "cafe.png");

        var uploadResponse = await admin.PostAsync($"/api/boards/{board.Id}/spots/{spot1.Id}/photos", form);
        Assert.Equal(HttpStatusCode.OK, uploadResponse.StatusCode);
        var uploaded = await uploadResponse.Content.ReadFromJsonAsync<PhotoUploadDto>();
        Assert.NotNull(uploaded);
        Assert.Equal(1200, uploaded.Width);
        Assert.Equal(600, uploaded.Height);

        var mediaGet = await fixture.Factory.CreateClient().GetAsync(uploaded.PhotoUrl);
        Assert.Equal(HttpStatusCode.OK, mediaGet.StatusCode);
        Assert.Equal("image/webp", mediaGet.Content.Headers.ContentType?.MediaType);

        var thumbGet = await fixture.Factory.CreateClient().GetAsync(uploaded.ThumbUrl);
        Assert.Equal(HttpStatusCode.OK, thumbGet.StatusCode);

        var deckPage1Response = await member.GetAsync($"/api/boards/{board.Id}/spots/deck?limit=2");
        Assert.Equal(HttpStatusCode.OK, deckPage1Response.StatusCode);
        var deckPage1Json = await deckPage1Response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("votes", deckPage1Json, StringComparison.OrdinalIgnoreCase);

        var deckPage1 = await deckPage1Response.Content.ReadFromJsonAsync<PagedSpotsDto>();
        Assert.NotNull(deckPage1);
        Assert.Equal(2, deckPage1.Items.Count);
        Assert.NotNull(deckPage1.NextCursor);

        var deckPage2Response = await member.GetAsync($"/api/boards/{board.Id}/spots/deck?limit=2&cursor={Uri.EscapeDataString(deckPage1.NextCursor)}");
        var deckPage2 = await deckPage2Response.Content.ReadFromJsonAsync<PagedSpotsDto>();
        Assert.Single(deckPage2!.Items);

        await member.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot2.Id, VoteValue.Yes));

        var deckAfterVote = await member.GetFromJsonAsync<PagedSpotsDto>($"/api/boards/{board.Id}/spots/deck?limit=10");
        Assert.Equal(2, deckAfterVote!.Items.Count);
        Assert.DoesNotContain(deckAfterVote.Items, x => x.Id == spot2.Id);
        Assert.Contains(deckAfterVote.Items, x => x.Id == spot1.Id);
        Assert.Contains(deckAfterVote.Items, x => x.Id == spot3.Id);
    }

    [Fact]
    public async Task CrossBoardIdor_ShouldBeBlockedWith403Or404()
    {
        var ownerA = await fixture.CreateAuthenticatedClientAsync(200_010, "OwnerA");
        var ownerB = await fixture.CreateAuthenticatedClientAsync(200_011, "OwnerB");

        var boardAResp = await ownerA.PostAsJsonAsync("/api/boards", new CreateBoardRequest("Board A", null, "Food"));
        var boardA = await boardAResp.Content.ReadFromJsonAsync<BoardDetailDto>();

        var boardBResp = await ownerB.PostAsJsonAsync("/api/boards", new CreateBoardRequest("Board B", null, "Food"));
        var boardB = await boardBResp.Content.ReadFromJsonAsync<BoardDetailDto>();

        var spotB = await CreateAndApproveSpotAsync(ownerB, boardB!.Id, "Secret B Spot", null);

        var idorVote = await ownerA.PostAsJsonAsync(
            $"/api/boards/{boardA!.Id}/votes",
            new CastVoteRequest(spotB.Id, VoteValue.Yes));
        Assert.Equal(HttpStatusCode.NotFound, idorVote.StatusCode);

        var idorBoardRead = await ownerA.GetAsync($"/api/boards/{boardB.Id}/spots/deck");
        Assert.Equal(HttpStatusCode.Forbidden, idorBoardRead.StatusCode);
    }

    private static async Task<SpotDto> CreateAndApproveSpotAsync(
        HttpClient admin,
        Guid boardId,
        string title,
        string? locationLabel)
    {
        var createResp = await admin.PostAsJsonAsync(
            $"/api/boards/{boardId}/spots",
            new CreateSpotRequest(title, "Great spot", locationLabel, "Cafe", 2, null, null, null, ["Matcha", "Cafe"]));
        Assert.Equal(HttpStatusCode.Accepted, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<SpotDto>();

        var modResp = await admin.PostAsJsonAsync(
            $"/api/boards/{boardId}/spots/{created!.Id}/moderate",
            new ModerateSpotRequest(true));
        Assert.Equal(HttpStatusCode.OK, modResp.StatusCode);
        return (await modResp.Content.ReadFromJsonAsync<SpotDto>())!;
    }
}
