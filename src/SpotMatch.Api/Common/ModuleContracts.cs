using SpotMatch.Api.Modules.Boards;

namespace SpotMatch.Api.Common;

public sealed record BoardAccessContext(
    Guid BoardId,
    string Name,
    string Category,
    MatchRule MatchRule,
    int? MinMatchCount,
    bool RequireApproval,
    bool IsArchived,
    DateTimeOffset? ExpiresAt,
    int MemberCount,
    IReadOnlyDictionary<long, BoardRole> Members)
{
    public bool IsActive(DateTimeOffset now) =>
        !IsArchived && (ExpiresAt is null || ExpiresAt > now);
}

public interface IBoardReadService
{
    Task<BoardAccessContext?> GetBoardContextAsync(Guid boardId, CancellationToken ct);
}

public sealed record SpotVoteTarget(
    Guid SpotId,
    Guid BoardId,
    string Title,
    bool IsApproved,
    string[] PhotoKeys,
    double? Latitude,
    double? Longitude,
    string? SearchName);

public interface ISpotReadService
{
    Task<SpotVoteTarget?> GetSpotForVotingAsync(Guid boardId, Guid spotId, CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, SpotVoteTarget>> GetSpotsByIdsAsync(
        Guid boardId,
        IReadOnlyCollection<Guid> spotIds,
        CancellationToken ct);
}

public interface IVotingReadService
{
    Task<HashSet<Guid>> GetVotedSpotIdsAsync(Guid boardId, long telegramId, CancellationToken ct);
}
