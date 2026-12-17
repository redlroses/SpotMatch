using System.Net;
using System.Net.Http.Json;
using SpotMatch.Api.Modules.Boards;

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
}
