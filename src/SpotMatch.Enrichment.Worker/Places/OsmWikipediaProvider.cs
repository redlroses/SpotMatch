using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SpotMatch.Enrichment.Worker.Places;

/// <summary>
/// Priority-30 zero-config provider combining OpenStreetMap Nominatim geocoding with Wikipedia PageImages.
/// </summary>
public sealed class OsmWikipediaProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<PlaceProvidersOptions> options,
    ILogger<OsmWikipediaProvider> logger) : IPlaceDataProvider
{
    public string Name => "OsmWikipedia";
    public int Priority => 30;
    public bool IsConfigured => true;

    public async Task<PlaceLookupResult?> LookupAsync(PlaceLookupQuery query, CancellationToken ct)
    {
        try
        {
            var client = httpClientFactory.CreateClient(PlaceEnrichmentWaterfall.HttpClientName);
            var userAgent = string.IsNullOrWhiteSpace(options.Value.NominatimUserAgent)
                ? "SpotMatch/1.0 (+https://spotmatch.app)"
                : options.Value.NominatimUserAgent.Trim();

            double? lat = null;
            double? lon = null;
            string? canonicalName = null;
            string? wikipediaTag = null;

            var languageCode = PromptBuilder.NormalizeLanguageCode(query.LanguageCode);
            var nominatimUrl =
                $"https://nominatim.openstreetmap.org/search?q={Uri.EscapeDataString(query.Query)}&format=jsonv2&limit=1&extratags=1";
            using (var req = new HttpRequestMessage(HttpMethod.Get, nominatimUrl))
            {
                req.Headers.UserAgent.ParseAdd(userAgent);
                if (languageCode is not null)
                {
                    req.Headers.TryAddWithoutValidation("Accept-Language", languageCode);
                }

                using var resp = await client.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                {
                    await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                    using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                    {
                        var first = doc.RootElement[0];
                        if (first.TryGetProperty("lat", out var latEl) &&
                            double.TryParse(latEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedLat))
                        {
                            lat = parsedLat;
                        }

                        if (first.TryGetProperty("lon", out var lonEl) &&
                            double.TryParse(lonEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedLon))
                        {
                            lon = parsedLon;
                        }

                        if (first.TryGetProperty("display_name", out var nameEl))
                        {
                            canonicalName = nameEl.GetString();
                        }

                        if (first.TryGetProperty("extratags", out var tags) &&
                            tags.ValueKind == JsonValueKind.Object &&
                            tags.TryGetProperty("wikipedia", out var wikiEl))
                        {
                            wikipediaTag = wikiEl.GetString();
                        }
                    }
                }
                else
                {
                    logger.LogWarning("Nominatim search returned HTTP {StatusCode} for '{Query}'.", resp.StatusCode, query.Query);
                }
            }

            var maxPhotos = Math.Clamp(options.Value.MaxPhotosToFetch, 0, 5);
            var photoUrls = maxPhotos > 0
                ? await FetchWikipediaPhotosAsync(client, userAgent, query.Title, wikipediaTag, languageCode, maxPhotos, ct)
                : [];

            if (lat is null && lon is null && photoUrls.Count == 0)
            {
                return null;
            }

            return new PlaceLookupResult(lat, lon, canonicalName, photoUrls, Name, FormattedAddress: canonicalName);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "OSM/Wikipedia lookup failed for '{Query}'.", query.Query);
            return null;
        }
    }

    private async Task<List<string>> FetchWikipediaPhotosAsync(
        HttpClient client,
        string userAgent,
        string title,
        string? wikipediaTag,
        string? languageCode,
        int maxPhotos,
        CancellationToken ct)
    {
        var photoUrls = new List<string>(maxPhotos);
        string apiUrl;

        if (!string.IsNullOrWhiteSpace(wikipediaTag) && wikipediaTag.Contains(':', StringComparison.Ordinal))
        {
            var split = wikipediaTag.Split(':', 2);
            var lang = split[0].Trim().ToLowerInvariant();
            var pageTitle = split[1].Trim();
            if (lang.Length is < 2 or > 8 || !lang.All(char.IsAsciiLetter) || pageTitle.Length == 0)
            {
                return photoUrls;
            }

            apiUrl =
                $"https://{lang}.wikipedia.org/w/api.php?action=query&titles={Uri.EscapeDataString(pageTitle)}&prop=pageimages&pithumbsize=1200&format=json";
        }
        else
        {
            var lang = languageCode ?? (ContainsCyrillic(title) ? "ru" : "en");
            apiUrl =
                $"https://{lang}.wikipedia.org/w/api.php?action=query&generator=search&gsrsearch={Uri.EscapeDataString(title)}&gsrlimit=2&prop=pageimages&pithumbsize=1200&format=json";
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            req.Headers.UserAgent.ParseAdd(userAgent);
            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return photoUrls;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("query", out var queryEl) ||
                !queryEl.TryGetProperty("pages", out var pagesEl) ||
                pagesEl.ValueKind != JsonValueKind.Object)
            {
                return photoUrls;
            }

            foreach (var page in pagesEl.EnumerateObject())
            {
                if (photoUrls.Count >= maxPhotos)
                {
                    break;
                }

                if (page.Value.TryGetProperty("thumbnail", out var thumbEl) &&
                    thumbEl.TryGetProperty("source", out var sourceEl))
                {
                    var src = sourceEl.GetString();
                    if (!string.IsNullOrWhiteSpace(src) && src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        photoUrls.Add(src);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Wikipedia photo lookup failed for '{Title}'.", title);
        }

        return photoUrls;
    }

    private static bool ContainsCyrillic(string value) =>
        value.Any(c => c is >= '\u0400' and <= '\u04FF');
}
