using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Spots;

internal sealed class SpotReadService(SpotsDbContext db) : ISpotReadService
{
    public async Task<SpotVoteTarget?> GetSpotForVotingAsync(Guid boardId, Guid spotId, CancellationToken ct) =>
        await db.Spots
            .AsNoTracking()
            .Where(s => s.Id == spotId && s.BoardId == boardId)
            .Select(s => new SpotVoteTarget(
                s.Id,
                s.BoardId,
                s.Title,
                s.Status == SpotStatus.Approved,
                s.PhotoKeys,
                s.Latitude,
                s.Longitude,
                s.SearchName,
                s.LocationLabel,
                s.Category,
                s.PriceTier,
                s.BriefDescription,
                s.DetailedDescription,
                s.Tags,
                s.SourceUrl))
            .SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, SpotVoteTarget>> GetSpotsByIdsAsync(
        Guid boardId,
        IReadOnlyCollection<Guid> spotIds,
        CancellationToken ct)
    {
        if (spotIds.Count == 0)
        {
            return new Dictionary<Guid, SpotVoteTarget>();
        }

        return await db.Spots
            .AsNoTracking()
            .Where(s => s.BoardId == boardId && spotIds.Contains(s.Id))
            .Select(s => new SpotVoteTarget(
                s.Id,
                s.BoardId,
                s.Title,
                s.Status == SpotStatus.Approved,
                s.PhotoKeys,
                s.Latitude,
                s.Longitude,
                s.SearchName,
                s.LocationLabel,
                s.Category,
                s.PriceTier,
                s.BriefDescription,
                s.DetailedDescription,
                s.Tags,
                s.SourceUrl))
            .ToDictionaryAsync(s => s.SpotId, ct);
    }
}
