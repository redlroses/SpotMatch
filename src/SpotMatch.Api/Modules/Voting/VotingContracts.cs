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
/// Public summary of a board member who voted Yes on a matched spot.
/// </summary>
public sealed record VoterDto(
    long TelegramId,
    string FirstName,
    string? Username,
    string? PhotoUrl);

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
    string? SearchName,
    string? LocationLabel = null,
    string? Category = null,
    short? PriceTier = null,
    string BriefDescription = "",
    string? DetailedDescription = null,
    string[]? Tags = null,
    string? SourceUrl = null,
    IReadOnlyList<VoterDto>? Voters = null);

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
    VoteValue? MyVote,
    string? LocationLabel = null,
    string? Category = null,
    short? PriceTier = null,
    string BriefDescription = "",
    string? DetailedDescription = null,
    string[]? Tags = null,
    string? SourceUrl = null,
    double? Latitude = null,
    double? Longitude = null,
    string? SearchName = null);

/// <summary>
/// Personal voted spot details returned inside the authenticated user's list.
/// </summary>
public sealed record MyVotedSpotDto(
    Guid SpotId,
    string Title,
    string? LocationLabel,
    string? Category,
    short? PriceTier,
    string BriefDescription,
    string? DetailedDescription,
    string[] Tags,
    string? SourceUrl,
    double? Latitude,
    double? Longitude,
    string? SearchName,
    string[] PhotoUrls,
    string[] ThumbUrls,
    VoteValue Vote,
    DateTimeOffset VotedAt);
