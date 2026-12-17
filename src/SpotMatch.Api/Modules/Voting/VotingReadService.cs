using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Voting;

internal sealed class VotingReadService(VotingDbContext db) : IVotingReadService
{
    public async Task<HashSet<Guid>> GetVotedSpotIdsAsync(Guid boardId, long telegramId, CancellationToken ct)
    {
        var ids = await db.Votes
            .AsNoTracking()
            .Where(v => v.BoardId == boardId && v.TelegramId == telegramId)
            .Select(v => v.SpotId)
            .ToListAsync(ct);

        return [.. ids];
    }
}
