namespace SpotMatch.Contracts.Events;

/// <summary>
/// Shared RabbitMQ queue names used by the API and background workers.
/// </summary>
public static class MessagingQueues
{
    public const string SpotEnrichmentRequests = "spot-enrichment-requests";
    public const string SpotEnrichmentResults = "spot-enrichment-results";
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
    string? LocationLabel);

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
    string MetadataJson);

/// <summary>
/// Signals that AI enrichment permanently failed so the spot does not stay stuck in PendingEnrichment.
/// </summary>
public sealed record SpotEnrichmentFailed(Guid SpotId, string Error);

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
/// Published when an enriched spot enters moderation so board admins can be notified.
/// </summary>
public sealed record SpotPendingApproval(
    Guid BoardId,
    Guid SpotId,
    string SpotTitle,
    long? CreatedBy);
