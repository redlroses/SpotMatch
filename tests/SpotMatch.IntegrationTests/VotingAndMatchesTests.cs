using System.Net;
using System.Net.Http.Json;
using Npgsql;
using SpotMatch.Api.Modules.Boards;
using SpotMatch.Api.Modules.Spots;
using SpotMatch.Api.Modules.Voting;

namespace SpotMatch.IntegrationTests;

[Collection("Integration")]
public sealed class VotingAndMatchesTests(IntegrationTestFixture fixture)
{
    [Fact]
    public async Task ConcurrentFinalSwipes_ShouldCreateExactlyOneMatchAndNotFail()
    {
        var user1 = await fixture.CreateAuthenticatedClientAsync(300_001, "User1");
        var user2 = await fixture.CreateAuthenticatedClientAsync(300_002, "User2");

        var boardResp = await user1.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Date Night", null, "Dates", MatchRule.Unanimous));
        var board = await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>();
        var joinResp = await user2.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board!.InviteCode));
        joinResp.EnsureSuccessStatusCode();

        var spot = await CreateAndApproveSpotAsync(user1, board.Id, "Rooftop Jazz Bar");

        var t1 = user1.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes));
        var t2 = user2.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes));
        var responses = await Task.WhenAll(t1, t2);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        await TestEventCollector.WaitUntilAsync(() =>
            fixture.Events.MatchesCreated.Any(m => m.BoardId == board.Id && m.SpotId == spot.Id));
        Assert.Equal(1, fixture.Events.MatchesCreated.Count(m => m.BoardId == board.Id && m.SpotId == spot.Id));

        var matches = await user1.GetFromJsonAsync<IReadOnlyList<MatchDto>>($"/api/boards/{board.Id}/matches");
        Assert.NotNull(matches);
        Assert.Single(matches);
        Assert.Equal(spot.Id, matches[0].SpotId);

        await using var conn = new NpgsqlConnection(fixture.PostgresConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM voting.matches WHERE board_id = @b AND spot_id = @s";
        cmd.Parameters.AddWithValue("b", board.Id);
        cmd.Parameters.AddWithValue("s", spot.Id);
        Assert.Equal(1L, Convert.ToInt64(await cmd.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task SoloUserVote_ShouldNotTriggerMatch_AndNewMemberShouldPreserveExistingMatch()
    {
        var owner = await fixture.CreateAuthenticatedClientAsync(300_010, "Owner");
        var friend = await fixture.CreateAuthenticatedClientAsync(300_011, "Friend");
        var lateJoiner = await fixture.CreateAuthenticatedClientAsync(300_012, "LateJoiner");

        var boardResp = await owner.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Dinner", null, "Food", MatchRule.Unanimous));
        var board = await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>();
        var spot = await CreateAndApproveSpotAsync(owner, board!.Id, "Ramen Alley");

        var soloVote = await owner.PostAsJsonAsync(
            $"/api/boards/{board.Id}/votes",
            new CastVoteRequest(spot.Id, VoteValue.Yes));
        var soloResult = await soloVote.Content.ReadFromJsonAsync<VoteResultDto>();
        Assert.False(soloResult!.IsMatch);

        var joinFriendResp = await friend.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode));
        joinFriendResp.EnsureSuccessStatusCode();

        var friendVote = await friend.PostAsJsonAsync(
            $"/api/boards/{board.Id}/votes",
            new CastVoteRequest(spot.Id, VoteValue.Yes));
        var friendResult = await friendVote.Content.ReadFromJsonAsync<VoteResultDto>();
        Assert.True(friendResult!.IsMatch);

        var joinLateResp = await lateJoiner.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode));
        joinLateResp.EnsureSuccessStatusCode();

        var matches = await lateJoiner.GetFromJsonAsync<IReadOnlyList<MatchDto>>($"/api/boards/{board.Id}/matches");
        Assert.Single(matches!);
    }

    [Fact]
    public async Task ChangingMatchRule_ShouldInvalidateHybridCacheImmediately_AndConsensusShouldBeDoubleBlind()
    {
        var admin = await fixture.CreateAuthenticatedClientAsync(300_020, "Admin");
        var member2 = await fixture.CreateAuthenticatedClientAsync(300_021, "Member2");
        var member3 = await fixture.CreateAuthenticatedClientAsync(300_022, "Member3");

        var boardResp = await admin.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Weekend", null, "Activities", MatchRule.Unanimous));
        var board = await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>();
        var join2Resp = await member2.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board!.InviteCode));
        join2Resp.EnsureSuccessStatusCode();
        var join3Resp = await member3.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode));
        join3Resp.EnsureSuccessStatusCode();
        var boardAfterJoin = await join3Resp.Content.ReadFromJsonAsync<BoardDetailDto>();

        var spot1 = await CreateAndApproveSpotAsync(admin, board.Id, "Art Museum");
        var spot2 = await CreateAndApproveSpotAsync(admin, board.Id, "Botanical Garden");

        await admin.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot1.Id, VoteValue.Yes));
        var secondVoteResp = await member2.PostAsJsonAsync(
            $"/api/boards/{board.Id}/votes",
            new CastVoteRequest(spot1.Id, VoteValue.Yes));
        var secondVote = await secondVoteResp.Content.ReadFromJsonAsync<VoteResultDto>();
        Assert.False(secondVote!.IsMatch);

        var consensusBefore = await member3.GetFromJsonAsync<IReadOnlyList<ConsensusSpotDto>>($"/api/boards/{board.Id}/consensus");
        Assert.Empty(consensusBefore!);

        var updateResp = await admin.PatchAsJsonAsync(
            $"/api/boards/{board.Id}",
            new UpdateBoardRequest(
                "Weekend",
                null,
                "Activities",
                MatchRule.Threshold,
                2,
                null,
                false,
                null,
                false,
                boardAfterJoin!.Version));
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);

        await admin.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot2.Id, VoteValue.Yes));
        var thresholdMatchResp = await member2.PostAsJsonAsync(
            $"/api/boards/{board.Id}/votes",
            new CastVoteRequest(spot2.Id, VoteValue.Yes));
        var thresholdResult = await thresholdMatchResp.Content.ReadFromJsonAsync<VoteResultDto>();
        Assert.True(thresholdResult!.IsMatch);

        var consensusMember3 = await member3.GetFromJsonAsync<IReadOnlyList<ConsensusSpotDto>>($"/api/boards/{board.Id}/consensus");
        Assert.NotNull(consensusMember3);
        Assert.Single(consensusMember3);
        Assert.Equal(spot2.Id, consensusMember3[0].SpotId);
        Assert.Equal(4, consensusMember3[0].Score);
    }

    private static async Task<SpotDto> CreateAndApproveSpotAsync(HttpClient admin, Guid boardId, string title)
    {
        var createResp = await admin.PostAsJsonAsync(
            $"/api/boards/{boardId}/spots",
            new CreateSpotRequest(title, "Nice place", null, null, null, null, null, null, null));
        var created = await createResp.Content.ReadFromJsonAsync<SpotDto>();
        var modResp = await admin.PostAsJsonAsync(
            $"/api/boards/{boardId}/spots/{created!.Id}/moderate",
            new ModerateSpotRequest(true));
        return (await modResp.Content.ReadFromJsonAsync<SpotDto>())!;
    }
}
