using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Boards;

internal sealed class BoardReadService(BoardsDbContext db, HybridCache cache) : IBoardReadService
{
    public async Task<BoardAccessContext?> GetBoardContextAsync(Guid boardId, CancellationToken ct) =>
        await cache.GetOrCreateAsync(
            $"board-ctx:{boardId}",
            async cancel =>
            {
                var board = await db.Boards
                    .AsNoTracking()
                    .Include(b => b.Members)
                    .SingleOrDefaultAsync(b => b.Id == boardId, cancel);

                if (board is null)
                {
                    return null;
                }

                var members = board.Members.ToDictionary(m => m.TelegramId, m => m.Role);
                return new BoardAccessContext(
                    board.Id,
                    board.Name,
                    board.Category,
                    board.MatchRule,
                    board.MinMatchCount,
                    board.RequireApproval,
                    board.IsArchived,
                    board.ExpiresAt,
                    members.Count,
                    members);
            },
            tags: [$"board:{boardId}"],
            cancellationToken: ct);
}
