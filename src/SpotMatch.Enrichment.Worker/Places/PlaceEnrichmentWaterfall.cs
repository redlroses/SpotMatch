using Microsoft.Extensions.Options;

namespace SpotMatch.Enrichment.Worker.Places;

public sealed record WaterfallEnrichmentOutcome(
    double? Latitude,
    double? Longitude,
    string? CanonicalName,
    string[] PhotoKeys,
    string? CoordinatesProvider,
    string? PhotoProvider,
    string? FormattedAddress = null,
    string? PrimaryType = null,
    string[]? Types = null);

/// <summary>
/// Orchestrates external place and photo providers in priority order, storing fetched photos as local WebP.
/// </summary>
public sealed class PlaceEnrichmentWaterfall(
    IEnumerable<IPlaceDataProvider> providers,
    RemoteImageFetcher remoteImageFetcher,
    IOptions<PlaceProvidersOptions> options,
    ILogger<PlaceEnrichmentWaterfall> logger)
{
    public const string HttpClientName = "place-providers";

    public async Task<WaterfallEnrichmentOutcome> EnrichAsync(
        PlaceLookupQuery query,
        CancellationToken ct)
    {
        var opts = options.Value;
        if (!opts.Enabled)
        {
            return new WaterfallEnrichmentOutcome(query.Latitude, query.Longitude, null, [], null, null);
        }

        var (lat, lon) = EnrichmentSanitizer.SanitizeCoordinates(query.Latitude, query.Longitude);
        string? canonicalName = null;
        string? formattedAddress = null;
        string? primaryType = null;
        string[]? types = null;
        string? coordinatesProvider = null;
        string? photoProvider = null;
        var storedKeys = new List<string>();
        var maxPhotos = Math.Clamp(opts.MaxPhotosToFetch, 0, 5);

        foreach (var provider in providers.Where(p => p.IsConfigured).OrderBy(p => p.Priority))
        {
            if (lat is not null && lon is not null && (maxPhotos == 0 || storedKeys.Count >= 1))
            {
                break;
            }

            PlaceLookupResult? result;
            try
            {
                result = await provider.LookupAsync(query, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Provider {Provider} threw unexpectedly for '{Query}'.", provider.Name, query.Query);
                continue;
            }

            if (result is null)
            {
                continue;
            }

            canonicalName ??= result.CanonicalName;
            formattedAddress ??= result.FormattedAddress;
            primaryType ??= result.PrimaryType;
            if (types is null && result.Types is { Count: > 0 })
            {
                var normalizedTypes = result.Types
                    .Where(t => !string.IsNullOrWhiteSpace(t))
                    .Select(t => t.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .ToArray();

                if (normalizedTypes.Length > 0)
                {
                    types = normalizedTypes;
                }
            }

            if (lat is null || lon is null)
            {
                var (candidateLat, candidateLon) = EnrichmentSanitizer.SanitizeCoordinates(
                    result.Latitude,
                    result.Longitude);
                if (candidateLat is not null && candidateLon is not null)
                {
                    lat = candidateLat;
                    lon = candidateLon;
                    coordinatesProvider = provider.Name;
                }
            }

            if (maxPhotos > 0 && storedKeys.Count < maxPhotos && result.CandidatePhotoUrls.Count > 0)
            {
                foreach (var candidateUrl in result.CandidatePhotoUrls)
                {
                    if (storedKeys.Count >= maxPhotos)
                    {
                        break;
                    }

                    var key = await remoteImageFetcher.TryFetchAndStoreAsync(candidateUrl, ct);
                    if (key is not null && !storedKeys.Contains(key, StringComparer.Ordinal))
                    {
                        storedKeys.Add(key);
                        photoProvider ??= provider.Name;
                    }
                }
            }
        }

        return new WaterfallEnrichmentOutcome(
            lat,
            lon,
            canonicalName,
            [.. storedKeys],
            coordinatesProvider,
            photoProvider,
            formattedAddress,
            primaryType,
            types);
    }
}
