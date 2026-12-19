namespace SpotMatch.Contracts.Events;

/// <summary>
/// Shared RabbitMQ queue names used by the API and background workers.
/// </summary>
public static class MessagingQueues
{
    public const string SpotEnrichmentRequests = "spot-enrichment-requests";
    public const string SpotEnrichmentResults = "spot-enrichment-results";
    public const string SpotAiDraftRequests = "spot-ai-draft-requests";
}

/// <summary>
/// Requests asynchronous AI enrichment for a newly created or retried spot.
/// </summary>
public sealed record SpotEnrichmentRequested(
    Guid SpotId,
    Guid BoardId,
    string BoardCategory,
    string Title,
    string BriefDescription,
    string? SourceUrl,
    string? LocationLabel,
    bool PreserveStatus = false,
    double? ExistingLatitude = null,
    double? ExistingLongitude = null,
    string? LanguageCode = null);

/// <summary>
/// Carries structured AI enrichment results and compressed media keys back to the API.
/// </summary>
public sealed record SpotEnriched(
    Guid SpotId,
    string? DetailedDescription,
    string[] Tags,
    short? PriceTier,
    string? SearchName,
    double? Latitude,
    double? Longitude,
    string[] PhotoKeys,
    string MetadataJson,
    bool PreserveStatus = false);

/// <summary>
/// Signals that AI enrichment permanently failed so the spot does not stay stuck in PendingEnrichment.
/// </summary>
public sealed record SpotEnrichmentFailed(Guid SpotId, string Error, bool PreserveStatus = false);

/// <summary>
/// Published when a spot changes state or content so connected SignalR clients refresh live.
/// </summary>
public sealed record SpotUpdated(Guid BoardId, Guid SpotId, string Status, string Reason);

/// <summary>
/// Published atomically when a spot reaches the board match threshold for the first time.
/// </summary>
public sealed record MatchCreated(
    Guid BoardId,
    Guid SpotId,
    string SpotTitle,
    int MatchedVotesCount,
    DateTimeOffset MatchedAt);

/// <summary>
/// Published when a vote change or deletion drops a previously matched spot below the board match threshold.
/// </summary>
public sealed record MatchRevoked(Guid BoardId, Guid SpotId);

/// <summary>
/// Published when an enriched spot enters moderation so board admins can be notified.
/// </summary>
public sealed record SpotPendingApproval(
    Guid BoardId,
    Guid SpotId,
    string SpotTitle,
    long? CreatedBy);

/// <summary>
/// Published atomically when a spot is deleted so votes, matches, and media can be cleaned up.
/// </summary>
public sealed record SpotDeleted(Guid BoardId, Guid SpotId, string[] PhotoKeys);

/// <summary>
/// Published atomically when a board is deleted so dependent module data and media can be cleaned up.
/// </summary>
public sealed record BoardDeleted(Guid BoardId, string? IconKey);

/// <summary>
/// Published atomically when a user is removed from or leaves a board so votes and matches stay consistent.
/// </summary>
public sealed record BoardMemberRemoved(Guid BoardId, long TelegramId);

/// <summary>
/// Requests an interactive AI draft and external place lookup before saving a new spot.
/// </summary>
public sealed record SpotAiDraftRequested(
    string BoardCategory,
    string? Title,
    string? BriefDescription,
    string? SourceUrl,
    string? LocationLabel,
    string? LanguageCode = null);

/// <summary>
/// Returns an interactive AI draft with compressed media keys ready for pre-save editing.
/// </summary>
public sealed record SpotAiDraftResult(
    string Title,
    string BriefDescription,
    string? DetailedDescription,
    string? LocationLabel,
    string? Category,
    short? PriceTier,
    string[] Tags,
    string? SearchName,
    double? Latitude,
    double? Longitude,
    string[] PhotoKeys,
    string MetadataJson,
    string? Error = null);

/// <summary>
/// Candidate summary passed to the AI worker for semantic duplicate comparison.
/// </summary>
public sealed record ExistingSpotSummary(Guid SpotId, string Title, string? LocationLabel);

/// <summary>
/// Requests an optional semantic AI duplicate check against existing board places.
/// </summary>
public sealed record SpotDuplicateCheckRequested(
    string BoardCategory,
    string Title,
    string? LocationLabel,
    ExistingSpotSummary[] ExistingSpots);

/// <summary>
/// Returns spot IDs identified by the LLM as semantic duplicates of a candidate place.
/// </summary>
public sealed record SpotDuplicateCheckResult(Guid[] DuplicateSpotIds, string? Error = null);
