namespace SpotMatch.Enrichment.Worker;

/// <summary>
/// Structured JSON payload returned by the LLM chat client for a place.
/// </summary>
public sealed record EnrichedSpotResult(
    string? DetailedDescription,
    string[]? Tags,
    int? PriceTier,
    string? SearchName,
    double? Latitude,
    double? Longitude,
    string? CandidatePhotoUrl,
    Dictionary<string, string>? ExtraMetadata);

/// <summary>
/// Validated and normalized enrichment data ready for publication back to the API.
/// </summary>
public sealed record SanitizedEnrichment(
    string? DetailedDescription,
    string[] Tags,
    short? PriceTier,
    string? SearchName,
    double? Latitude,
    double? Longitude,
    string? CandidatePhotoUrl,
    string MetadataJson);

public sealed class PermanentEnrichmentException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class TransientEnrichmentException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Structured JSON payload returned by the LLM when generating an editable pre-save spot draft.
/// </summary>
public sealed record DraftSpotAiOutput(
    string? Title,
    string? BriefDescription,
    string? DetailedDescription,
    string? LocationLabel,
    string? Category,
    int? PriceTier,
    string[]? Tags,
    string? SearchName,
    double? Latitude,
    double? Longitude,
    string? CandidatePhotoUrl,
    Dictionary<string, string>? ExtraMetadata);

/// <summary>
/// Structured JSON payload returned by the LLM for semantic duplicate detection.
/// </summary>
public sealed record SemanticDuplicateAiOutput(string[]? DuplicateSpotIds);
