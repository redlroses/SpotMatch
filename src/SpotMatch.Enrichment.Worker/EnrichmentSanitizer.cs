using System.Text.Json;

namespace SpotMatch.Enrichment.Worker;

/// <summary>
/// Sanitizes raw LLM outputs against coordinate hallucinations, invalid tiers, and oversized fields.
/// </summary>
public static class EnrichmentSanitizer
{
    private const int MaxDescriptionLength = 2000;
    private const int MaxSearchNameLength = 200;
    private const int MaxTags = 8;
    private const int MaxTagLength = 40;
    private const int MaxMetadataEntries = 12;
    private const int MaxMetadataKeyLength = 50;
    private const int MaxMetadataValueLength = 250;

    public static SanitizedEnrichment Sanitize(EnrichedSpotResult raw)
    {
        var (latitude, longitude) = SanitizeCoordinates(raw.Latitude, raw.Longitude);
        short? priceTier = raw.PriceTier is >= 1 and <= 4 ? (short)raw.PriceTier.Value : null;

        var tags = SanitizeTags(raw.Tags);
        var detailedDescription = TruncateOrNull(raw.DetailedDescription, MaxDescriptionLength);
        var searchName = TruncateOrNull(raw.SearchName, MaxSearchNameLength);
        var candidatePhotoUrl = TruncateOrNull(raw.CandidatePhotoUrl, 2048);
        var metadataJson = SanitizeMetadata(raw.ExtraMetadata);

        return new SanitizedEnrichment(
            detailedDescription,
            tags,
            priceTier,
            searchName,
            latitude,
            longitude,
            candidatePhotoUrl,
            metadataJson);
    }

    public static (double? Latitude, double? Longitude) SanitizeCoordinates(double? lat, double? lon)
    {
        if (lat is null || lon is null)
        {
            return (null, null);
        }

        var latVal = lat.Value;
        var lonVal = lon.Value;

        if (!double.IsFinite(latVal) ||
            !double.IsFinite(lonVal) ||
            latVal is < -90.0 or > 90.0 ||
            lonVal is < -180.0 or > 180.0)
        {
            return (null, null);
        }

        if (Math.Abs(latVal) < 0.0001 && Math.Abs(lonVal) < 0.0001)
        {
            return (null, null);
        }

        return (latVal, lonVal);
    }

    public static string[] SanitizeTags(IEnumerable<string?>? rawTags)
    {
        if (rawTags is null)
        {
            return [];
        }

        var list = new List<string>(MaxTags);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rawTag in rawTags)
        {
            if (string.IsNullOrWhiteSpace(rawTag))
            {
                continue;
            }

            var cleaned = rawTag.Trim().TrimStart('#').Trim().ToLowerInvariant();
            if (cleaned.Length == 0)
            {
                continue;
            }

            if (cleaned.Length > MaxTagLength)
            {
                cleaned = cleaned[..MaxTagLength];
            }

            if (seen.Add(cleaned))
            {
                list.Add(cleaned);
                if (list.Count == MaxTags)
                {
                    break;
                }
            }
        }

        return [.. list];
    }

    private static string SanitizeMetadata(Dictionary<string, string>? extraMetadata)
    {
        if (extraMetadata is null || extraMetadata.Count == 0)
        {
            return "{}";
        }

        var sanitized = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rawKey, rawValue) in extraMetadata)
        {
            if (string.IsNullOrWhiteSpace(rawKey) || string.IsNullOrWhiteSpace(rawValue))
            {
                continue;
            }

            var key = TruncateOrNull(rawKey, MaxMetadataKeyLength);
            var value = TruncateOrNull(rawValue, MaxMetadataValueLength);
            if (key is null || value is null)
            {
                continue;
            }

            sanitized[key] = value;
            if (sanitized.Count == MaxMetadataEntries)
            {
                break;
            }
        }

        return sanitized.Count == 0 ? "{}" : JsonSerializer.Serialize(sanitized);
    }

    private static string? TruncateOrNull(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }
}
