using System.ClientModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using SpotMatch.Contracts.Events;
using SpotMatch.Enrichment.Worker.Places;
using SpotMatch.Media;
using Wolverine;

namespace SpotMatch.Enrichment.Worker;

/// <summary>
/// Consumes place enrichment requests from RabbitMQ, invokes IChatClient and external place providers, and publishes results.
/// </summary>
public sealed class SpotEnrichmentHandler(
    IChatClient chatClient,
    RemoteImageFetcher remoteImageFetcher,
    PlaceEnrichmentWaterfall waterfall,
    ILogger<SpotEnrichmentHandler> logger)
{
    public async Task HandleAsync(
        SpotEnrichmentRequested message,
        IMessageContext context,
        CancellationToken ct)
    {
        var (existingLat, existingLon) = EnrichmentSanitizer.SanitizeCoordinates(
            message.ExistingLatitude,
            message.ExistingLongitude);

        double? mapLat = null;
        double? mapLon = null;
        if (existingLat is null && MapUrlCoordinateParser.TryParse(message.SourceUrl, out var parsedLat, out var parsedLon))
        {
            mapLat = parsedLat;
            mapLon = parsedLon;
        }

        var verifiedLat = existingLat ?? mapLat;
        var verifiedLon = existingLon ?? mapLon;

        WaterfallEnrichmentOutcome? external = null;
        var initialSearchText = BuildInitialSearchText(message.Title, message.LocationLabel);
        if (!string.IsNullOrWhiteSpace(initialSearchText))
        {
            external = await waterfall.EnrichAsync(
                new PlaceLookupQuery(
                    initialSearchText,
                    message.Title,
                    message.LocationLabel,
                    message.BoardCategory,
                    verifiedLat,
                    verifiedLon,
                    message.LanguageCode),
                ct);
        }

        var grounding = BuildGroundingContext(external, verifiedLat, verifiedLon);
        var messages = PromptBuilder.Build(message, grounding);
        ChatResponse<EnrichedSpotResult> response;

        try
        {
            response = await chatClient.GetResponseAsync<EnrichedSpotResult>(
                messages,
                cancellationToken: ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (JsonException ex)
        {
            throw new PermanentEnrichmentException("AI returned malformed JSON response.", ex);
        }
        catch (Exception ex) when (IsTransientException(ex))
        {
            logger.LogWarning(ex, "Transient AI failure for spot {SpotId}", message.SpotId);
            throw new TransientEnrichmentException(ex.Message, ex);
        }
        catch (ClientResultException ex)
        {
            throw new PermanentEnrichmentException($"AI provider rejected request with HTTP {ex.Status}.", ex);
        }

        if (!response.TryGetResult(out var rawResult) || rawResult is null)
        {
            logger.LogWarning("AI returned unparseable payload for spot {SpotId}", message.SpotId);
            throw new PermanentEnrichmentException("AI response did not match the expected schema.");
        }

        var sanitized = EnrichmentSanitizer.Sanitize(rawResult);
        var photoKeys = new List<string>();
        if (external is not null)
        {
            foreach (var key in external.PhotoKeys)
            {
                if (!photoKeys.Contains(key, StringComparer.Ordinal))
                {
                    photoKeys.Add(key);
                }
            }
        }

        if (photoKeys.Count == 0)
        {
            foreach (var key in await FetchPhotoKeysAsync(sanitized.CandidatePhotoUrl, message.SourceUrl, ct))
            {
                if (!photoKeys.Contains(key, StringComparer.Ordinal))
                {
                    photoKeys.Add(key);
                }
            }
        }

        var finalLat = verifiedLat ?? external?.Latitude ?? sanitized.Latitude;
        var finalLon = verifiedLon ?? external?.Longitude ?? sanitized.Longitude;
        var metadataJson = external is not null
            ? MergeProviderMetadata(sanitized.MetadataJson, external.CoordinatesProvider, external.PhotoProvider)
            : sanitized.MetadataJson;

        await context.PublishAsync(new SpotEnriched(
            message.SpotId,
            sanitized.DetailedDescription,
            sanitized.Tags,
            sanitized.PriceTier,
            sanitized.SearchName,
            finalLat,
            finalLon,
            [.. photoKeys],
            metadataJson,
            message.PreserveStatus));
    }

    internal static string BuildInitialSearchText(string? title, string? locationLabel)
    {
        var trimmedTitle = title?.Trim() ?? string.Empty;
        var trimmedLocation = locationLabel?.Trim();

        if (string.IsNullOrWhiteSpace(trimmedTitle))
        {
            return string.Empty;
        }

        return !string.IsNullOrWhiteSpace(trimmedLocation)
            ? $"{trimmedTitle} {trimmedLocation}"
            : trimmedTitle;
    }

    internal static PlaceGroundingContext? BuildGroundingContext(
        WaterfallEnrichmentOutcome? external,
        double? verifiedLat,
        double? verifiedLon)
    {
        if (external is null)
        {
            return null;
        }

        var lat = verifiedLat ?? external.Latitude;
        var lon = verifiedLon ?? external.Longitude;
        var hasContent = !string.IsNullOrWhiteSpace(external.CanonicalName) ||
                         !string.IsNullOrWhiteSpace(external.FormattedAddress) ||
                         !string.IsNullOrWhiteSpace(external.PrimaryType) ||
                         external.Types is { Length: > 0 } ||
                         (lat is not null && lon is not null);

        if (!hasContent)
        {
            return null;
        }

        var sourceProvider = external.CoordinatesProvider ?? external.PhotoProvider;
        return new PlaceGroundingContext(
            external.CanonicalName,
            external.FormattedAddress,
            external.PrimaryType,
            external.Types,
            lat,
            lon,
            sourceProvider);
    }

    private async Task<string[]> FetchPhotoKeysAsync(
        string? candidatePhotoUrl,
        string? sourceUrl,
        CancellationToken ct)
    {
        var key = await remoteImageFetcher.TryFetchAndStoreAsync(candidatePhotoUrl, ct);
        if (key is not null)
        {
            return [key];
        }

        if (!string.IsNullOrWhiteSpace(sourceUrl) &&
            !string.Equals(candidatePhotoUrl?.Trim(), sourceUrl.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            var fallbackKey = await remoteImageFetcher.TryFetchAndStoreAsync(sourceUrl, ct);
            if (fallbackKey is not null)
            {
                return [fallbackKey];
            }
        }

        return [];
    }

    private static string MergeProviderMetadata(
        string existingJson,
        string? coordsProvider,
        string? photoProvider)
    {
        if (coordsProvider is null && photoProvider is null)
        {
            return existingJson;
        }

        JsonObject obj;
        try
        {
            obj = JsonNode.Parse(existingJson) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            obj = new JsonObject();
        }

        if (coordsProvider is not null)
        {
            obj["coordinatesProvider"] = coordsProvider;
        }

        if (photoProvider is not null)
        {
            obj["photoProvider"] = photoProvider;
        }

        return obj.ToJsonString();
    }

    private static bool IsTransientException(Exception ex) =>
        ex is TransientEnrichmentException or HttpRequestException or TimeoutException or TaskCanceledException ||
        ex is ClientResultException { Status: 429 or >= 500 } ||
        ex.GetType().FullName is "Polly.Timeout.TimeoutRejectedException" or "Polly.CircuitBreaker.BrokenCircuitException";
}
