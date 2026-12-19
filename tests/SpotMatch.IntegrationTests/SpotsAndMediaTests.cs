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

    [Fact]
    public async Task UpdateSpot_ShouldPersistEditsRemovePhotosAndEnforceConcurrencyAndCreatorRules()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(200_020, "EditAdmin");
        var creator = await fixture.CreateAuthenticatedClientAsync(200_021, "EditCreator");

        var boardResp = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Edit Board", null, "Food"));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;
        (await creator.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode))).EnsureSuccessStatusCode();

        var createResp = await creator.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest("Old Title", "Old brief", "Tokyo", "Cafe", 2, null, null, null, ["coffee"]));
        var created = (await createResp.Content.ReadFromJsonAsync<SpotDto>())!;

        using var img = Image.Black(600, 400);
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(img.PngsaveBuffer());
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "file", "edit-spot.png");
        var uploadResp = await creator.PostAsync($"/api/boards/{board.Id}/spots/{created.Id}/photos", form);
        var uploaded = (await uploadResp.Content.ReadFromJsonAsync<PhotoUploadDto>())!;

        var refreshed = (await creator.GetFromJsonAsync<PagedSpotsDto>($"/api/boards/{board.Id}/spots"))!.Items.Single(s => s.Id == created.Id);

        var creatorEditResp = await creator.PatchAsJsonAsync(
            $"/api/boards/{board.Id}/spots/{created.Id}",
            new UpdateSpotRequest(
                "Creator Title",
                "Creator brief",
                "Full details",
                "Shibuya",
                "Cafe",
                3,
                ["matcha", "quiet"],
                "https://example.com/place",
                35.6598,
                139.7006,
                "Creator Title Shibuya",
                refreshed.Version));
        Assert.Equal(HttpStatusCode.OK, creatorEditResp.StatusCode);
        var creatorEdited = (await creatorEditResp.Content.ReadFromJsonAsync<SpotDto>())!;
        Assert.Equal("Creator Title", creatorEdited.Title);
        Assert.Equal((short)3, creatorEdited.PriceTier);

        var staleEdit = await admin.PatchAsJsonAsync(
            $"/api/boards/{board.Id}/spots/{created.Id}",
            new UpdateSpotRequest(
                "Stale",
                "Stale",
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                refreshed.Version));
        Assert.Equal(HttpStatusCode.Conflict, staleEdit.StatusCode);

        var approveResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots/{created.Id}/moderate",
            new ModerateSpotRequest(true));
        var approved = (await approveResp.Content.ReadFromJsonAsync<SpotDto>())!;

        var creatorAfterApprove = await creator.PatchAsJsonAsync(
            $"/api/boards/{board.Id}/spots/{created.Id}",
            new UpdateSpotRequest(
                "Forbidden Edit",
                "Should fail",
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                approved.Version));
        Assert.Equal(HttpStatusCode.Forbidden, creatorAfterApprove.StatusCode);

        var adminRemovePhotoResp = await admin.PatchAsJsonAsync(
            $"/api/boards/{board.Id}/spots/{created.Id}",
            new UpdateSpotRequest(
                "Admin Final",
                "Admin brief",
                "Updated details",
                "Shibuya",
                "Cafe",
                2,
                ["specialty"],
                null,
                null,
                null,
                null,
                approved.Version,
                [uploaded.PhotoUrl]));
        Assert.Equal(HttpStatusCode.OK, adminRemovePhotoResp.StatusCode);
        var adminEdited = (await adminRemovePhotoResp.Content.ReadFromJsonAsync<SpotDto>())!;
        Assert.Empty(adminEdited.PhotoUrls);

        var photoAfter = await fixture.Factory.CreateClient().GetAsync(uploaded.PhotoUrl);
        Assert.Equal(HttpStatusCode.NotFound, photoAfter.StatusCode);
    }

    [Fact]
    public async Task ModerateSpotWithEdits_ShouldAtomicallyApplyEditsAndApprove()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(200_030, "ModAdmin");
        var boardResp = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Mod Edit Board", null, "Food"));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var createResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest("Draft Spot", "Draft brief", null, null, null, null, null, null, null));
        var created = (await createResp.Content.ReadFromJsonAsync<SpotDto>())!;

        var modResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots/{created.Id}/moderate",
            new ModerateSpotRequest(
                true,
                new UpdateSpotRequest(
                    "Polished Spot",
                    "Polished brief",
                    "Rich details",
                    "Kyoto",
                    "Ramen",
                    2,
                    ["ramen", "local"],
                    null,
                    35.0116,
                    135.7681,
                    "Polished Spot Kyoto",
                    created.Version)));

        Assert.Equal(HttpStatusCode.OK, modResp.StatusCode);
        var moderated = (await modResp.Content.ReadFromJsonAsync<SpotDto>())!;
        Assert.Equal(SpotStatus.Approved, moderated.Status);
        Assert.Equal("Polished Spot", moderated.Title);
        Assert.Equal("Kyoto", moderated.LocationLabel);
    }

    [Fact]
    public async Task DeleteSpot_ShouldRemoveSpotVotesMatchesAndMediaViaOutbox()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(200_040, "SpotDelAdmin");
        var member = await fixture.CreateAuthenticatedClientAsync(200_041, "SpotDelMember");

        var boardResp = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Spot Del Board", null, "Travel", MatchRule.Unanimous));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;
        (await member.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode))).EnsureSuccessStatusCode();

        var spot = await CreateAndApproveSpotAsync(admin, board.Id, "Delete Me Spot", "Osaka");

        using var img = Image.Grey(500, 500);
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(img.PngsaveBuffer());
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "file", "spot-remove.png");
        var uploaded = (await (await admin.PostAsync($"/api/boards/{board.Id}/spots/{spot.Id}/photos", form))
            .Content.ReadFromJsonAsync<PhotoUploadDto>())!;

        (await admin.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes)))
            .EnsureSuccessStatusCode();
        (await member.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes)))
            .EnsureSuccessStatusCode();

        var memberDelete = await member.DeleteAsync($"/api/boards/{board.Id}/spots/{spot.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, memberDelete.StatusCode);

        var adminDelete = await admin.DeleteAsync($"/api/boards/{board.Id}/spots/{spot.Id}");
        Assert.Equal(HttpStatusCode.NoContent, adminDelete.StatusCode);

        await TestEventCollector.WaitUntilAsync(() =>
            fixture.Events.SpotsDeleted.Any(e => e.BoardId == board.Id && e.SpotId == spot.Id));

        await using var conn = new NpgsqlConnection(fixture.PostgresConnectionString);
        await conn.OpenAsync();
        await TestEventCollector.WaitUntilAsync(async () =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT
                  (SELECT count(*) FROM voting.votes WHERE board_id = @b AND spot_id = @s) +
                  (SELECT count(*) FROM voting.matches WHERE board_id = @b AND spot_id = @s)
                """;
            cmd.Parameters.AddWithValue("b", board.Id);
            cmd.Parameters.AddWithValue("s", spot.Id);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync()) == 0;
        });

        await TestEventCollector.WaitUntilAsync(async () =>
        {
            var r = await fixture.Factory.CreateClient().GetAsync(uploaded.PhotoUrl);
            return r.StatusCode == HttpStatusCode.NotFound;
        });
    }

    [Fact]
    public async Task ImportPhotoFromUrl_ShouldRejectUnsafeSsrfUrlWith400()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(200_050, "SsrfAdmin");
        var boardResp = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("SSRF Board", null, "Food"));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;
        var spot = await CreateAndApproveSpotAsync(admin, board.Id, "SSRF Spot", null);

        var badResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots/{spot.Id}/photos/from-url",
            new ImportPhotoFromUrlRequest("http://127.0.0.1/internal.png"));

        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);
    }

    [Fact]
    public async Task CheckDuplicates_SkipAiEnrichment_AndFacets_ShouldWorkEndToEnd()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(200_060, "Phase4Admin");
        var boardResp = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Phase 4 Board", null, "Food", MatchRule.Majority, null, null, false));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var directResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(
                "Ichiran Ramen Shibuya",
                "Classic tonkotsu",
                "Shibuya",
                "Ramen",
                2,
                null,
                35.6598,
                139.7006,
                ["ramen", "tokyo", "cozy"],
                DetailedDescription: "Open late night.",
                SearchName: "Ichiran Shibuya",
                PhotoUrls: ["https://cdn.example.com/blocked.jpg"],
                SkipAiEnrichment: true));

        Assert.Equal(HttpStatusCode.Accepted, directResp.StatusCode);
        var created = (await directResp.Content.ReadFromJsonAsync<SpotDto>())!;
        Assert.Equal(SpotStatus.Approved, created.Status);
        Assert.Equal("Open late night.", created.DetailedDescription);
        Assert.Empty(created.PhotoUrls);

        Assert.DoesNotContain(fixture.Events.EnrichmentRequests, e => e.SpotId == created.Id);

        var dupResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots/check-duplicates",
            new CheckDuplicatesRequest("Ичиран Рамен Сибуя", "Tokyo"));
        Assert.Equal(HttpStatusCode.OK, dupResp.StatusCode);
        var dups = (await dupResp.Content.ReadFromJsonAsync<IReadOnlyList<DuplicateCandidateDto>>())!;
        var dup = Assert.Single(dups);
        Assert.Equal(created.Id, dup.SpotId);
        Assert.Equal("Ichiran Ramen Shibuya", dup.Title);

        var facets = (await admin.GetFromJsonAsync<BoardSpotFacetsDto>($"/api/boards/{board.Id}/spots/facets"))!;
        Assert.Contains("Ramen", facets.Categories);
        Assert.Contains("ramen", facets.Tags);
        Assert.Contains("tokyo", facets.Tags);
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
