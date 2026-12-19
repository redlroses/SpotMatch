using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SpotMatch.Enrichment.Worker.Places;

/// <summary>
/// Priority-40 fallback provider querying Unsplash search API for landscape place photography.
/// </summary>
public sealed class UnsplashPhotoProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<PlaceProvidersOptions> options,
    ILogger<UnsplashPhotoProvider> logger) : IPlaceDataProvider
{
    public string Name => "Unsplash";
    public int Priority => 40;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.UnsplashAccessKey);

    public async Task<PlaceLookupResult?> LookupAsync(PlaceLookupQuery query, CancellationToken ct)
    {
        var accessKey = options.Value.UnsplashAccessKey?.Trim();
        var maxPhotos = Math.Clamp(options.Value.MaxPhotosToFetch, 0, 5);
        if (string.IsNullOrWhiteSpace(accessKey) || maxPhotos == 0)
        {
            return null;
        }

        try
        {
            var client = httpClientFactory.CreateClient(PlaceEnrichmentWaterfall.HttpClientName);
            var url =
                $"https://api.unsplash.com/search/photos?query={Uri.EscapeDataString(query.Query)}&per_page={maxPhotos}&orientation=landscape";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Authorization", $"Client-ID {accessKey}");
            request.Headers.TryAddWithoutValidation("Accept-Version", "v1");

            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Unsplash search returned HTTP {StatusCode} for '{Query}'.", response.StatusCode, query.Query);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var photoUrls = new List<string>(maxPhotos);
            foreach (var item in results.EnumerateArray())
            {
                if (photoUrls.Count >= maxPhotos)
                {
                    break;
                }

                if (item.TryGetProperty("urls", out var urls) &&
                    urls.TryGetProperty("regular", out var regularEl))
                {
                    var photoUrl = regularEl.GetString();
                    if (!string.IsNullOrWhiteSpace(photoUrl) &&
                        photoUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        photoUrls.Add(photoUrl);
                    }
                }
            }

            if (photoUrls.Count == 0)
            {
                return null;
            }

            return new PlaceLookupResult(null, null, null, photoUrls, Name);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Unsplash lookup failed for '{Query}'.", query.Query);
            return null;
        }
    }
}
