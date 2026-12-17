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
