namespace SpotMatch.Api.Modules.Voting;

/// <summary>
/// Payload for casting or updating a user's vote on a spot.
/// </summary>
public sealed record CastVoteRequest(Guid SpotId, VoteValue Vote);

/// <summary>
/// Result of casting a vote, including whether a board match exists.
/// </summary>
public sealed record VoteResultDto(
    Guid BoardId,
    Guid SpotId,
    VoteValue Vote,
    bool IsMatch,
    DateTimeOffset? MatchedAt);

/// <summary>
/// Matched spot details returned by the matches endpoint.
/// </summary>
public sealed record MatchDto(
    Guid BoardId,
    Guid SpotId,
    string SpotTitle,
    string[] PhotoUrls,
    string[] ThumbUrls,
    int MatchedVotesCount,
    int YesCount,
    int MaybeCount,
    int NoCount,
    DateTimeOffset MatchedAt,
    double? Latitude,
    double? Longitude,
    string? SearchName);

/// <summary>
/// Consensus-ranked spot with aggregated scores for voted or matched spots.
/// </summary>
public sealed record ConsensusSpotDto(
    Guid SpotId,
    string SpotTitle,
    string[] PhotoUrls,
    string[] ThumbUrls,
    int Score,
    int YesCount,
    int MaybeCount,
    int NoCount,
    bool IsMatch,
    VoteValue? MyVote);
