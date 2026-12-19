using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SpotMatch.Enrichment.Worker.Places;

/// <summary>
/// Priority-20 provider querying Foursquare Places API v3 for coordinates and venue photos.
/// </summary>
public sealed class FoursquarePlacesProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<PlaceProvidersOptions> options,
    ILogger<FoursquarePlacesProvider> logger) : IPlaceDataProvider
{
    public string Name => "Foursquare";
    public int Priority => 20;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.FoursquareApiKey);

    public async Task<PlaceLookupResult?> LookupAsync(PlaceLookupQuery query, CancellationToken ct)
    {
        var apiKey = options.Value.FoursquareApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return null;
        }

        try
        {
            var client = httpClientFactory.CreateClient(PlaceEnrichmentWaterfall.HttpClientName);
            var url = $"https://api.foursquare.com/v3/places/search?query={Uri.EscapeDataString(query.Query)}&limit=1&fields=fsq_id,name,geocodes,photos";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Authorization", apiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Foursquare search returned HTTP {StatusCode} for '{Query}'.", response.StatusCode, query.Query);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            {
                return null;
            }

            var item = results[0];
            double? lat = null;
            double? lon = null;
            if (item.TryGetProperty("geocodes", out var geocodes) &&
                geocodes.TryGetProperty("main", out var main))
            {
                if (main.TryGetProperty("latitude", out var latEl) && latEl.TryGetDouble(out var parsedLat))
                {
                    lat = parsedLat;
                }

                if (main.TryGetProperty("longitude", out var lonEl) && lonEl.TryGetDouble(out var parsedLon))
                {
                    lon = parsedLon;
                }
            }

            var canonicalName = item.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
            var maxPhotos = Math.Clamp(options.Value.MaxPhotosToFetch, 0, 5);
            var photoUrls = new List<string>(maxPhotos);

            if (maxPhotos > 0 && item.TryGetProperty("photos", out var photos))
            {
                foreach (var photo in photos.EnumerateArray())
                {
                    if (photoUrls.Count >= maxPhotos)
                    {
                        break;
                    }

                    var prefix = photo.TryGetProperty("prefix", out var prefixEl) ? prefixEl.GetString() : null;
                    var suffix = photo.TryGetProperty("suffix", out var suffixEl) ? suffixEl.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(prefix) && !string.IsNullOrWhiteSpace(suffix))
                    {
                        photoUrls.Add($"{prefix}1200x900{suffix}");
                    }
                }
            }

            return new PlaceLookupResult(lat, lon, canonicalName, photoUrls, Name);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Foursquare lookup failed for '{Query}'.", query.Query);
            return null;
        }
    }
}
