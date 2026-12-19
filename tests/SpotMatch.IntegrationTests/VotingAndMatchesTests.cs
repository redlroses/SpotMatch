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

    [Fact]
    public async Task GetMyVotes_ShouldReturnOnlyCurrentUserVotesWithVoteValues()
    {
        var user1 = await fixture.CreateAuthenticatedClientAsync(300_030, "VoterOne");
        var user2 = await fixture.CreateAuthenticatedClientAsync(300_031, "VoterTwo");

        var boardResp = await user1.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Cafes", null, "Food", MatchRule.Unanimous));
        var board = await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>();
        (await user2.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board!.InviteCode))).EnsureSuccessStatusCode();

        var spotYes = await CreateAndApproveSpotAsync(user1, board.Id, "Matcha Lab");
        var spotMaybe = await CreateAndApproveSpotAsync(user1, board.Id, "Espresso Bar");
        var spotNo = await CreateAndApproveSpotAsync(user1, board.Id, "Tea House");
        var spotOtherOnly = await CreateAndApproveSpotAsync(user1, board.Id, "Secret Bakery");

        await user1.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spotYes.Id, VoteValue.Yes));
        await user1.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spotMaybe.Id, VoteValue.Maybe));
        await user1.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spotNo.Id, VoteValue.No));
        await user2.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spotOtherOnly.Id, VoteValue.Yes));

        var myVotes1 = await user1.GetFromJsonAsync<IReadOnlyList<MyVotedSpotDto>>($"/api/boards/{board.Id}/votes/my");
        Assert.NotNull(myVotes1);
        Assert.Equal(3, myVotes1.Count);
        var yesItem = Assert.Single(myVotes1, x => x.Vote == VoteValue.Yes);
        Assert.Equal(spotYes.Id, yesItem.SpotId);
        Assert.Equal("Nice place", yesItem.BriefDescription);
        Assert.Equal(spotMaybe.Id, Assert.Single(myVotes1, x => x.Vote == VoteValue.Maybe).SpotId);
        Assert.Equal(spotNo.Id, Assert.Single(myVotes1, x => x.Vote == VoteValue.No).SpotId);

        var myVotes2 = await user2.GetFromJsonAsync<IReadOnlyList<MyVotedSpotDto>>($"/api/boards/{board.Id}/votes/my");
        Assert.NotNull(myVotes2);
        var otherItem = Assert.Single(myVotes2);
        Assert.Equal(spotOtherOnly.Id, otherItem.SpotId);
        Assert.Equal(VoteValue.Yes, otherItem.Vote);
    }

    [Fact]
    public async Task DeleteSingleVote_ShouldReturnSpotToDeckAndRevokeMatchWhenThresholdNoLongerMet()
    {
        var user1 = await fixture.CreateAuthenticatedClientAsync(300_040, "UndoOne");
        var user2 = await fixture.CreateAuthenticatedClientAsync(300_041, "UndoTwo");

        var boardResp = await user1.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Undo Board", null, "Dates", MatchRule.Unanimous));
        var board = await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>();
        (await user2.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board!.InviteCode))).EnsureSuccessStatusCode();

        var spot = await CreateAndApproveSpotAsync(user1, board.Id, "Sunset Pier");
        await user1.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes));
        var matchResp = await user2.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes));
        Assert.True((await matchResp.Content.ReadFromJsonAsync<VoteResultDto>())!.IsMatch);

        var deckBefore = await user2.GetFromJsonAsync<PagedSpotsDto>($"/api/boards/{board.Id}/spots/deck");
        Assert.DoesNotContain(deckBefore!.Items, s => s.Id == spot.Id);

        var deleteResp = await user2.DeleteAsync($"/api/boards/{board.Id}/votes/{spot.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);

        await TestEventCollector.WaitUntilAsync(() =>
            fixture.Events.MatchesRevoked.Any(m => m.BoardId == board.Id && m.SpotId == spot.Id));

        var matchesAfter = await user1.GetFromJsonAsync<IReadOnlyList<MatchDto>>($"/api/boards/{board.Id}/matches");
        Assert.Empty(matchesAfter!);

        var deckAfter = await user2.GetFromJsonAsync<PagedSpotsDto>($"/api/boards/{board.Id}/spots/deck");
        Assert.Contains(deckAfter!.Items, s => s.Id == spot.Id);
    }

    [Fact]
    public async Task ChangingYesVoteToNo_ShouldRevokeMatch_WhileKeepingMatchIfThresholdStillMet()
    {
        var user1 = await fixture.CreateAuthenticatedClientAsync(300_050, "RevoteOne");
        var user2 = await fixture.CreateAuthenticatedClientAsync(300_051, "RevoteTwo");
        var user3 = await fixture.CreateAuthenticatedClientAsync(300_052, "RevoteThree");

        var boardResp = await user1.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Majority Board", null, "Food", MatchRule.Majority));
        var board = await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>();
        (await user2.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board!.InviteCode))).EnsureSuccessStatusCode();
        (await user3.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode))).EnsureSuccessStatusCode();

        var spotKeep = await CreateAndApproveSpotAsync(user1, board.Id, "Pizza Place");
        var spotDrop = await CreateAndApproveSpotAsync(user1, board.Id, "Sushi Spot");

        await user1.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spotKeep.Id, VoteValue.Yes));
        await user2.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spotKeep.Id, VoteValue.Yes));
        await user3.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spotKeep.Id, VoteValue.Yes));

        var keepChangeResp = await user3.PostAsJsonAsync(
            $"/api/boards/{board.Id}/votes",
            new CastVoteRequest(spotKeep.Id, VoteValue.No));
        var keepResult = await keepChangeResp.Content.ReadFromJsonAsync<VoteResultDto>();
        Assert.True(keepResult!.IsMatch);

        await user1.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spotDrop.Id, VoteValue.Yes));
        await user2.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spotDrop.Id, VoteValue.Yes));

        var dropChangeResp = await user2.PostAsJsonAsync(
            $"/api/boards/{board.Id}/votes",
            new CastVoteRequest(spotDrop.Id, VoteValue.No));
        var dropResult = await dropChangeResp.Content.ReadFromJsonAsync<VoteResultDto>();
        Assert.False(dropResult!.IsMatch);

        var matches = await user1.GetFromJsonAsync<IReadOnlyList<MatchDto>>($"/api/boards/{board.Id}/matches");
        Assert.NotNull(matches);
        Assert.Single(matches);
        Assert.Equal(spotKeep.Id, matches[0].SpotId);
    }

    [Fact]
    public async Task ResetAllVotes_ShouldClearAllUserVotesRestoreDeckAndRevokeBrokenMatches()
    {
        var user1 = await fixture.CreateAuthenticatedClientAsync(300_060, "ResetOne");
        var user2 = await fixture.CreateAuthenticatedClientAsync(300_061, "ResetTwo");

        var boardResp = await user1.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Reset Board", null, "Travel", MatchRule.Unanimous));
        var board = await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>();
        (await user2.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board!.InviteCode))).EnsureSuccessStatusCode();

        var spot1 = await CreateAndApproveSpotAsync(user1, board.Id, "Castle Hill");
        var spot2 = await CreateAndApproveSpotAsync(user1, board.Id, "Harbor Walk");

        await user1.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot1.Id, VoteValue.Yes));
        await user2.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot1.Id, VoteValue.Yes));
        await user2.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot2.Id, VoteValue.Maybe));

        var resetResp = await user2.DeleteAsync($"/api/boards/{board.Id}/votes");
        Assert.Equal(HttpStatusCode.NoContent, resetResp.StatusCode);

        await TestEventCollector.WaitUntilAsync(() =>
            fixture.Events.MatchesRevoked.Any(m => m.BoardId == board.Id && m.SpotId == spot1.Id));

        var myVotesAfter = await user2.GetFromJsonAsync<IReadOnlyList<MyVotedSpotDto>>($"/api/boards/{board.Id}/votes/my");
        Assert.NotNull(myVotesAfter);
        Assert.Empty(myVotesAfter);

        var deckAfter = await user2.GetFromJsonAsync<PagedSpotsDto>($"/api/boards/{board.Id}/spots/deck");
        Assert.Contains(deckAfter!.Items, s => s.Id == spot1.Id);
        Assert.Contains(deckAfter.Items, s => s.Id == spot2.Id);

        var matchesAfter = await user1.GetFromJsonAsync<IReadOnlyList<MatchDto>>($"/api/boards/{board.Id}/matches");
        Assert.Empty(matchesAfter!);
    }

    [Fact]
    public async Task GetMatches_ShouldIncludeYesVotersWithProfiles_WhileKeepingConsensusDoubleBlind()
    {
        var user1 = await fixture.CreateAuthenticatedClientAsync(300_070, "Elena", "elena_v");
        var user2 = await fixture.CreateAuthenticatedClientAsync(300_071, "Mark", "mark_v");
        var user3 = await fixture.CreateAuthenticatedClientAsync(300_072, "Nina", "nina_v");

        var boardResp = await user1.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Voters Board", null, "Dates", MatchRule.Threshold, 2));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;
        (await user2.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode))).EnsureSuccessStatusCode();
        (await user3.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode))).EnsureSuccessStatusCode();

        var spot = await CreateAndApproveSpotAsync(user1, board.Id, "Sky Bar");
        await user1.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes));
        await user2.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes));
        await user3.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.No));

        var matches = await user1.GetFromJsonAsync<IReadOnlyList<MatchDto>>($"/api/boards/{board.Id}/matches");
        Assert.NotNull(matches);
        var match = Assert.Single(matches);
        Assert.NotNull(match.Voters);
        Assert.Equal(2, match.Voters.Count);
        Assert.Contains(match.Voters, v => v.TelegramId == 300_070 && v.FirstName == "Elena" && v.Username == "elena_v");
        Assert.Contains(match.Voters, v => v.TelegramId == 300_071 && v.FirstName == "Mark" && v.Username == "mark_v");
        Assert.DoesNotContain(match.Voters, v => v.TelegramId == 300_072);

        var consensusJson = await user1.GetStringAsync($"/api/boards/{board.Id}/consensus");
        Assert.DoesNotContain("voters", consensusJson, StringComparison.OrdinalIgnoreCase);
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
