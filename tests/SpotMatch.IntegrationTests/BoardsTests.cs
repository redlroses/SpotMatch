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
public sealed class BoardsTests(IntegrationTestFixture fixture)
{
    [Fact]
    public async Task CreateJoinAndRotateInviteCode_ShouldWorkAndInvalidateOldCode()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(100_001, "Admin");
        var friend = await fixture.CreateAuthenticatedClientAsync(100_002, "Friend");

        var createResponse = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Friday Dinner", "Best ramen spots", "Food", MatchRule.Majority));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var board = await createResponse.Content.ReadFromJsonAsync<BoardDetailDto>();
        Assert.NotNull(board);
        Assert.Equal("Food", board.Category);
        Assert.Equal(8, board.InviteCode.Length);

        var joinResponse = await friend.PostAsJsonAsync(
            "/api/boards/join",
            new JoinBoardRequest(board.InviteCode.ToLowerInvariant()));

        Assert.Equal(HttpStatusCode.OK, joinResponse.StatusCode);
        var joined = await joinResponse.Content.ReadFromJsonAsync<BoardDetailDto>();
        Assert.Equal(2, joined!.Members.Count);

        var rotateResponse = await admin.PostAsync($"/api/boards/{board.Id}/invite-code/rotate", null);
        Assert.Equal(HttpStatusCode.OK, rotateResponse.StatusCode);
        var rotated = await rotateResponse.Content.ReadFromJsonAsync<RotateInviteCodeResponse>();
        Assert.NotNull(rotated);
        Assert.NotEqual(board.InviteCode, rotated.InviteCode);

        var outsider = await fixture.CreateAuthenticatedClientAsync(100_003, "Outsider");
        var oldCodeAttempt = await outsider.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode));
        Assert.Equal(HttpStatusCode.NotFound, oldCodeAttempt.StatusCode);
    }

    [Fact]
    public async Task NonMember_ShouldReceive403_WhenReadingBoard()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(100_010, "Owner");
        var outsider = await fixture.CreateAuthenticatedClientAsync(100_011, "Outsider");

        var createResponse = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Private Board", null, "Dates"));
        var board = await createResponse.Content.ReadFromJsonAsync<BoardDetailDto>();

        var response = await outsider.GetAsync($"/api/boards/{board!.Id}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task LastAdmin_ShouldReceive409_WhenLeavingOrDemotingWhileOtherMembersExist()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(100_020, "Admin");
        var member = await fixture.CreateAuthenticatedClientAsync(100_021, "Member");

        var createResponse = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Team Lunch", null, "Food"));
        var board = await createResponse.Content.ReadFromJsonAsync<BoardDetailDto>();

        var memberJoin = await member.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board!.InviteCode));
        memberJoin.EnsureSuccessStatusCode();

        var demoteResponse = await admin.PatchAsJsonAsync(
            $"/api/boards/{board.Id}/members/100020/role",
            new UpdateMemberRoleRequest(BoardRole.Member));
        Assert.Equal(HttpStatusCode.Conflict, demoteResponse.StatusCode);

        var leaveResponse = await admin.DeleteAsync($"/api/boards/{board.Id}/members/me");
        Assert.Equal(HttpStatusCode.Conflict, leaveResponse.StatusCode);

        var memberLeave = await member.DeleteAsync($"/api/boards/{board.Id}/members/me");
        Assert.Equal(HttpStatusCode.NoContent, memberLeave.StatusCode);

        var soloAdminLeave = await admin.DeleteAsync($"/api/boards/{board.Id}/members/me");
        Assert.Equal(HttpStatusCode.NoContent, soloAdminLeave.StatusCode);
    }

    [Fact]
    public async Task UpdateBoard_ShouldReturn409_OnConcurrencyConflictAndWhenArchived()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(100_030, "Admin");

        var createResponse = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Tokyo Spots", null, "Travel"));
        var board = await createResponse.Content.ReadFromJsonAsync<BoardDetailDto>();

        var firstUpdate = await admin.PatchAsJsonAsync(
            $"/api/boards/{board!.Id}",
            new UpdateBoardRequest(
                "Tokyo Updated",
                "Updated desc",
                "Travel",
                MatchRule.Unanimous,
                null,
                null,
                false,
                null,
                false,
                board.Version));
        Assert.Equal(HttpStatusCode.OK, firstUpdate.StatusCode);
        var updated = await firstUpdate.Content.ReadFromJsonAsync<BoardDetailDto>();

        var staleUpdate = await admin.PatchAsJsonAsync(
            $"/api/boards/{board.Id}",
            new UpdateBoardRequest(
                "Tokyo Stale",
                null,
                "Travel",
                MatchRule.Unanimous,
                null,
                null,
                false,
                null,
                false,
                board.Version));
        Assert.Equal(HttpStatusCode.Conflict, staleUpdate.StatusCode);

        var archiveUpdate = await admin.PatchAsJsonAsync(
            $"/api/boards/{board.Id}",
            new UpdateBoardRequest(
                "Tokyo Archived",
                null,
                "Travel",
                MatchRule.Unanimous,
                null,
                null,
                false,
                null,
                true,
                updated!.Version));
        Assert.Equal(HttpStatusCode.OK, archiveUpdate.StatusCode);
        var archived = await archiveUpdate.Content.ReadFromJsonAsync<BoardDetailDto>();

        var mutateArchived = await admin.PatchAsJsonAsync(
            $"/api/boards/{board.Id}",
            new UpdateBoardRequest(
                "Should Fail",
                null,
                "Travel",
                MatchRule.Unanimous,
                null,
                null,
                false,
                null,
                true,
                archived!.Version));
        Assert.Equal(HttpStatusCode.Conflict, mutateArchived.StatusCode);
    }

    [Fact]
    public async Task BoardMembers_ShouldIncludeRealUserProfiles()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(100_040, "Alice", "alice_tg");
        var friend = await fixture.CreateAuthenticatedClientAsync(100_041, "Bob", "bob_tg");

        var createResp = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Profiles Board", null, "Food"));
        var board = (await createResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var joinResp = await friend.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode));
        var joined = (await joinResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var alice = Assert.Single(joined.Members, m => m.TelegramId == 100_040);
        Assert.Equal("Alice", alice.FirstName);
        Assert.Equal("alice_tg", alice.Username);

        var bob = Assert.Single(joined.Members, m => m.TelegramId == 100_041);
        Assert.Equal("Bob", bob.FirstName);
        Assert.Equal("bob_tg", bob.Username);
    }

    [Fact]
    public async Task BoardIcon_UploadAndDelete_ShouldStoreAndRemoveWebpInMinio()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(100_050, "IconAdmin");
        var boardResp = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Icon Board", null, "Travel"));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        using var img = Image.Black(600, 600);
        var pngBytes = img.PngsaveBuffer();
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(pngBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "file", "icon.png");

        var uploadResp = await admin.PostAsync($"/api/boards/{board.Id}/icon", form);
        Assert.Equal(HttpStatusCode.OK, uploadResp.StatusCode);
        var uploaded = (await uploadResp.Content.ReadFromJsonAsync<BoardIconUploadDto>())!;
        Assert.StartsWith("/api/media/media/", uploaded.IconUrl);

        var anonymous = fixture.Factory.CreateClient();
        var iconGet = await anonymous.GetAsync(uploaded.IconUrl);
        Assert.Equal(HttpStatusCode.OK, iconGet.StatusCode);
        Assert.Equal("image/webp", iconGet.Content.Headers.ContentType?.MediaType);

        var deleteResp = await admin.DeleteAsync($"/api/boards/{board.Id}/icon");
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);

        var detail = (await admin.GetFromJsonAsync<BoardDetailDto>($"/api/boards/{board.Id}"))!;
        Assert.Null(detail.IconUrl);

        var iconGetAfter = await anonymous.GetAsync(uploaded.IconUrl);
        Assert.Equal(HttpStatusCode.NotFound, iconGetAfter.StatusCode);
    }

    [Fact]
    public async Task KickMember_ShouldRemoveMemberDeleteVotesAndRevokeMatch()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(100_060, "KickAdmin");
        var member2 = await fixture.CreateAuthenticatedClientAsync(100_061, "KickTarget");
        var member3 = await fixture.CreateAuthenticatedClientAsync(100_062, "KickOther");

        var boardResp = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Kick Board", null, "Food", MatchRule.Threshold, 2));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;
        (await member2.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode))).EnsureSuccessStatusCode();
        (await member3.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode))).EnsureSuccessStatusCode();

        var spotResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest("Taco Bar", "Great tacos", null, null, null, null, null, null, null));
        var spot = (await spotResp.Content.ReadFromJsonAsync<SpotDto>())!;
        (await admin.PostAsJsonAsync($"/api/boards/{board.Id}/spots/{spot.Id}/moderate", new ModerateSpotRequest(true)))
            .EnsureSuccessStatusCode();

        (await admin.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes)))
            .EnsureSuccessStatusCode();
        var matchVote = await member2.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes));
        Assert.True((await matchVote.Content.ReadFromJsonAsync<VoteResultDto>())!.IsMatch);

        var selfKick = await admin.DeleteAsync($"/api/boards/{board.Id}/members/100060");
        Assert.Equal(HttpStatusCode.BadRequest, selfKick.StatusCode);

        var kickResp = await admin.DeleteAsync($"/api/boards/{board.Id}/members/100061");
        Assert.Equal(HttpStatusCode.NoContent, kickResp.StatusCode);

        await TestEventCollector.WaitUntilAsync(() =>
            fixture.Events.BoardMembersRemoved.Any(e => e.BoardId == board.Id && e.TelegramId == 100_061));
        await TestEventCollector.WaitUntilAsync(() =>
            fixture.Events.MatchesRevoked.Any(e => e.BoardId == board.Id && e.SpotId == spot.Id));

        var boardAfter = (await admin.GetFromJsonAsync<BoardDetailDto>($"/api/boards/{board.Id}"))!;
        Assert.DoesNotContain(boardAfter.Members, m => m.TelegramId == 100_061);

        var matchesAfter = (await admin.GetFromJsonAsync<IReadOnlyList<MatchDto>>($"/api/boards/{board.Id}/matches"))!;
        Assert.Empty(matchesAfter);
    }

    [Fact]
    public async Task DeleteBoard_ShouldCascadeSpotsVotesMatchesAndMediaViaOutbox()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(100_070, "DelAdmin");
        var member = await fixture.CreateAuthenticatedClientAsync(100_071, "DelMember");

        var boardResp = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Temp Board", null, "Dates", MatchRule.Unanimous));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;
        (await member.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode))).EnsureSuccessStatusCode();

        using var iconImg = Image.Black(400, 400);
        using var iconForm = new MultipartFormDataContent();
        var iconContent = new ByteArrayContent(iconImg.PngsaveBuffer());
        iconContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        iconForm.Add(iconContent, "file", "board-del-icon.png");
        var iconResp = await admin.PostAsync($"/api/boards/{board.Id}/icon", iconForm);
        var uploadedIcon = (await iconResp.Content.ReadFromJsonAsync<BoardIconUploadDto>())!;

        var spotResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest("Temp Spot", "Going away", null, null, null, null, null, null, null));
        var spot = (await spotResp.Content.ReadFromJsonAsync<SpotDto>())!;
        (await admin.PostAsJsonAsync($"/api/boards/{board.Id}/spots/{spot.Id}/moderate", new ModerateSpotRequest(true)))
            .EnsureSuccessStatusCode();

        using var spotImg = Image.Black(500, 300).Invert();
        using var spotForm = new MultipartFormDataContent();
        var spotContent = new ByteArrayContent(spotImg.PngsaveBuffer());
        spotContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        spotForm.Add(spotContent, "file", "spot-del.png");
        var photoResp = await admin.PostAsync($"/api/boards/{board.Id}/spots/{spot.Id}/photos", spotForm);
        var uploadedPhoto = (await photoResp.Content.ReadFromJsonAsync<PhotoUploadDto>())!;

        (await admin.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes)))
            .EnsureSuccessStatusCode();
        (await member.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes)))
            .EnsureSuccessStatusCode();

        var deleteResp = await admin.DeleteAsync($"/api/boards/{board.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);

        await TestEventCollector.WaitUntilAsync(() =>
            fixture.Events.BoardsDeleted.Any(e => e.BoardId == board.Id));

        await using var conn = new NpgsqlConnection(fixture.PostgresConnectionString);
        await conn.OpenAsync();
        await TestEventCollector.WaitUntilAsync(async () =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT
                  (SELECT count(*) FROM spots.spots WHERE board_id = @b) +
                  (SELECT count(*) FROM voting.votes WHERE board_id = @b) +
                  (SELECT count(*) FROM voting.matches WHERE board_id = @b)
                """;
            cmd.Parameters.AddWithValue("b", board.Id);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync()) == 0;
        });

        var anonymous = fixture.Factory.CreateClient();
        await TestEventCollector.WaitUntilAsync(async () =>
        {
            var r1 = await anonymous.GetAsync(uploadedIcon.IconUrl);
            var r2 = await anonymous.GetAsync(uploadedPhoto.PhotoUrl);
            return r1.StatusCode == HttpStatusCode.NotFound && r2.StatusCode == HttpStatusCode.NotFound;
        });
    }
}
