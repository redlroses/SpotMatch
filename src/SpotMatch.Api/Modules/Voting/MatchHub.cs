using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Voting;

/// <summary>
/// Authorized SignalR hub delivering real-time match notifications per board group.
/// </summary>
[Authorize]
public sealed class MatchHub(IBoardReadService boardReadService) : Hub
{
    public const string Route = "/hubs/matches";
    public const string MatchCreatedEvent = "MatchCreated";
    public const string MatchRevokedEvent = "MatchRevoked";
    public const string SpotUpdatedEvent = "SpotUpdated";

    public static string BoardGroup(Guid boardId) => $"board:{boardId}";

    public async Task JoinBoard(Guid boardId)
    {
        var telegramId = Context.User?.GetTelegramId()
            ?? throw new HubException("Authentication is required.");

        var board = await boardReadService.GetBoardContextAsync(boardId, Context.ConnectionAborted);
        if (board is null || !board.Members.ContainsKey(telegramId))
        {
            throw new HubException("Access denied to board.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, BoardGroup(boardId), Context.ConnectionAborted);
    }

    public Task LeaveBoard(Guid boardId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, BoardGroup(boardId), Context.ConnectionAborted);
}
