using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SpotMatch.Enrichment.Worker.Places;

/// <summary>
/// Priority-10 provider querying Google Places API (New) for authoritative coordinates and photo URIs.
/// </summary>
public sealed class GooglePlacesProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<PlaceProvidersOptions> options,
    ILogger<GooglePlacesProvider> logger) : IPlaceDataProvider
{
    public string Name => "GooglePlaces";
    public int Priority => 10;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.GooglePlacesApiKey);

    private static readonly HashSet<string> IgnoredPlaceTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "establishment",
        "point_of_interest",
        "premise",
        "geocode"
    };

    public async Task<PlaceLookupResult?> LookupAsync(PlaceLookupQuery query, CancellationToken ct)
    {
        var apiKey = options.Value.GooglePlacesApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return null;
        }

        try
        {
            var client = httpClientFactory.CreateClient(PlaceEnrichmentWaterfall.HttpClientName);
            var languageCode = PromptBuilder.NormalizeLanguageCode(query.LanguageCode);
            object payload = languageCode is not null
                ? new { textQuery = query.Query, maxResultCount = 1, languageCode }
                : new { textQuery = query.Query, maxResultCount = 1 };

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://places.googleapis.com/v1/places:searchText")
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.Add("X-Goog-Api-Key", apiKey);
            request.Headers.Add("X-Goog-FieldMask", "places.displayName,places.formattedAddress,places.primaryTypeDisplayName,places.types,places.location,places.photos");

            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Google Places search returned HTTP {StatusCode} for '{Query}'.", response.StatusCode, query.Query);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("places", out var places) || places.GetArrayLength() == 0)
            {
                return null;
            }

            var place = places[0];
            double? lat = null;
            double? lon = null;
            if (place.TryGetProperty("location", out var location))
            {
                if (location.TryGetProperty("latitude", out var latEl) && latEl.TryGetDouble(out var parsedLat))
                {
                    lat = parsedLat;
                }

                if (location.TryGetProperty("longitude", out var lonEl) && lonEl.TryGetDouble(out var parsedLon))
                {
                    lon = parsedLon;
                }
            }

            string? canonicalName = null;
            if (place.TryGetProperty("displayName", out var displayName) &&
                displayName.TryGetProperty("text", out var textEl))
            {
                canonicalName = textEl.GetString();
            }

            var formattedAddress = place.TryGetProperty("formattedAddress", out var addressEl)
                ? addressEl.GetString()
                : null;

            string? primaryType = null;
            if (place.TryGetProperty("primaryTypeDisplayName", out var primaryTypeEl) &&
                primaryTypeEl.TryGetProperty("text", out var primaryTypeTextEl))
            {
                primaryType = primaryTypeTextEl.GetString();
            }

            string[]? types = null;
            if (place.TryGetProperty("types", out var typesEl) && typesEl.ValueKind == JsonValueKind.Array)
            {
                var filtered = typesEl.EnumerateArray()
                    .Select(el => el.GetString())
                    .Where(t => !string.IsNullOrWhiteSpace(t) &&
                                !IgnoredPlaceTypes.Contains(t))
                    .Select(t => t!.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .ToArray();

                if (filtered.Length > 0)
                {
                    types = filtered;
                }
            }

            var maxPhotos = Math.Clamp(options.Value.MaxPhotosToFetch, 0, 5);
            var photoUrls = new List<string>(maxPhotos);
            if (maxPhotos > 0 && place.TryGetProperty("photos", out var photos))
            {
                foreach (var photo in photos.EnumerateArray())
                {
                    if (photoUrls.Count >= maxPhotos)
                    {
                        break;
                    }

                    if (!photo.TryGetProperty("name", out var nameEl))
                    {
                        continue;
                    }

                    var photoName = nameEl.GetString();
                    if (string.IsNullOrWhiteSpace(photoName))
                    {
                        continue;
                    }

                    var photoUri = await ResolvePhotoUriAsync(client, apiKey, photoName, ct);
                    if (!string.IsNullOrWhiteSpace(photoUri))
                    {
                        photoUrls.Add(photoUri);
                    }
                }
            }

            return new PlaceLookupResult(lat, lon, canonicalName, photoUrls, Name, formattedAddress, primaryType, types);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Google Places lookup failed for '{Query}'.", query.Query);
            return null;
        }
    }

    private async Task<string?> ResolvePhotoUriAsync(
        HttpClient client,
        string apiKey,
        string photoName,
        CancellationToken ct)
    {
        try
        {
            var url = $"https://places.googleapis.com/v1/{photoName}/media?maxWidthPx=1200&skipHttpRedirect=true";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("X-Goog-Api-Key", apiKey);

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            return doc.RootElement.TryGetProperty("photoUri", out var uriEl) ? uriEl.GetString() : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Google Places photo URI resolution failed for {PhotoName}.", photoName);
            return null;
        }
    }
}
