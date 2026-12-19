using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;
using SpotMatch.Contracts.Events;
using Wolverine;

namespace SpotMatch.Api.Modules.Voting;

/// <summary>
/// Handles asynchronous cleanup of votes and matches when spots, boards, or members are removed.
/// </summary>
public sealed class VotingCleanupHandler
{
    public async Task HandleAsync(
        SpotDeleted message,
        VotingDbContext db,
        CancellationToken ct)
    {
        await db.Votes
            .Where(v => v.BoardId == message.BoardId && v.SpotId == message.SpotId)
            .ExecuteDeleteAsync(ct);

        await db.Matches
            .Where(m => m.BoardId == message.BoardId && m.SpotId == message.SpotId)
            .ExecuteDeleteAsync(ct);
    }

    public async Task HandleAsync(
        BoardDeleted message,
        VotingDbContext db,
        CancellationToken ct)
    {
        await db.Votes
            .Where(v => v.BoardId == message.BoardId)
            .ExecuteDeleteAsync(ct);

        await db.Matches
            .Where(m => m.BoardId == message.BoardId)
            .ExecuteDeleteAsync(ct);
    }

    public async Task HandleAsync(
        BoardMemberRemoved message,
        VotingDbContext db,
        IBoardReadService boardReadService,
        IMessageContext context,
        CancellationToken ct)
    {
        await db.Votes
            .Where(v => v.BoardId == message.BoardId && v.TelegramId == message.TelegramId)
            .ExecuteDeleteAsync(ct);

        var board = await boardReadService.GetBoardContextAsync(message.BoardId, ct);
        if (board is null || board.MemberCount <= 0)
        {
            return;
        }

        var matchedSpotIds = await db.Matches
            .AsNoTracking()
            .Where(m => m.BoardId == message.BoardId)
            .Select(m => m.SpotId)
            .ToListAsync(ct);

        if (matchedSpotIds.Count == 0)
        {
            return;
        }

        var yesCounts = await db.Votes
            .AsNoTracking()
            .Where(v => v.BoardId == message.BoardId &&
                        matchedSpotIds.Contains(v.SpotId) &&
                        v.VoteValue == VoteValue.Yes)
            .GroupBy(v => v.SpotId)
            .Select(g => new { SpotId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.SpotId, x => x.Count, ct);

        foreach (var spotId in matchedSpotIds)
        {
            var yesCount = yesCounts.GetValueOrDefault(spotId);
            if (MatchEvaluator.IsMatchReached(board.MatchRule, board.MinMatchCount, board.MemberCount, yesCount))
            {
                continue;
            }

            var deleted = await db.Database
                .SqlQuery<Guid>(
                    $"""
                    DELETE FROM voting.matches
                    WHERE board_id = {message.BoardId}
                      AND spot_id = {spotId}
                    RETURNING board_id AS "Value";
                    """)
                .ToListAsync(ct);

            if (deleted.Count > 0)
            {
                await context.PublishAsync(new MatchRevoked(message.BoardId, spotId));
            }
        }
    }
}
