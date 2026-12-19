namespace SpotMatch.Enrichment.Worker.Places;

/// <summary>
/// Configuration for external place geocoding and photo lookup providers executed in priority order.
/// </summary>
public sealed class PlaceProvidersOptions
{
    public const string SectionName = "Places";

    public bool Enabled { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 8;
    public int MaxPhotosToFetch { get; set; } = 3;
    public string? GooglePlacesApiKey { get; set; }
    public string? FoursquareApiKey { get; set; }
    public string? UnsplashAccessKey { get; set; }
    public string NominatimUserAgent { get; set; } = "SpotMatch/1.0 (+https://spotmatch.app)";
}

public sealed record PlaceLookupQuery(
    string Query,
    string Title,
    string? LocationLabel,
    string BoardCategory,
    double? Latitude,
    double? Longitude,
    string? LanguageCode = null);

public sealed record PlaceLookupResult(
    double? Latitude,
    double? Longitude,
    string? CanonicalName,
    IReadOnlyList<string> CandidatePhotoUrls,
    string ProviderName,
    string? FormattedAddress = null,
    string? PrimaryType = null,
    IReadOnlyList<string>? Types = null);

/// <summary>
/// Contract for a single external place and photo discovery provider in the fallback waterfall.
/// </summary>
public interface IPlaceDataProvider
{
    string Name { get; }
    int Priority { get; }
    bool IsConfigured { get; }
    Task<PlaceLookupResult?> LookupAsync(PlaceLookupQuery query, CancellationToken ct);
}
