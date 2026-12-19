using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using SpotMatch.Contracts.Events;
using SpotMatch.Enrichment.Worker.Places;
using SpotMatch.Media;

namespace SpotMatch.Enrichment.Worker;

/// <summary>
/// Handles interactive RPC requests for pre-save AI spot drafts and semantic duplicate checks.
/// </summary>
public sealed class SpotAiDraftHandler(
    IChatClient chatClient,
    RemoteImageFetcher remoteImageFetcher,
    PlaceEnrichmentWaterfall waterfall,
    ILogger<SpotAiDraftHandler> logger)
{
    public async Task<SpotAiDraftResult> HandleAsync(
        SpotAiDraftRequested request,
        CancellationToken ct)
    {
        double? mapLat = null;
        double? mapLon = null;
        if (MapUrlCoordinateParser.TryParse(request.SourceUrl, out var parsedLat, out var parsedLon))
        {
            mapLat = parsedLat;
            mapLon = parsedLon;
        }

        WaterfallEnrichmentOutcome? external = null;
        var initialSearchText = SpotEnrichmentHandler.BuildInitialSearchText(request.Title, request.LocationLabel);
        if (!string.IsNullOrWhiteSpace(initialSearchText))
        {
            external = await waterfall.EnrichAsync(
                new PlaceLookupQuery(
                    initialSearchText,
                    request.Title!.Trim(),
                    request.LocationLabel?.Trim(),
                    request.BoardCategory,
                    mapLat,
                    mapLon,
                    request.LanguageCode),
                ct);
        }

        var grounding = SpotEnrichmentHandler.BuildGroundingContext(external, mapLat, mapLon);
        DraftSpotAiOutput? rawOutput = null;
        string? error = null;

        try
        {
            var response = await chatClient.GetResponseAsync<DraftSpotAiOutput>(
                PromptBuilder.BuildDraft(request, grounding),
                cancellationToken: ct);

            if (!response.TryGetResult(out rawOutput) || rawOutput is null)
            {
                error = "AI returned an invalid draft format.";
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "AI draft generation failed for title '{Title}'.", request.Title);
            error = "AI draft generation failed. Please try again.";
        }

        if (rawOutput is null)
        {
            return new SpotAiDraftResult(
                request.Title?.Trim() ?? string.Empty,
                request.BriefDescription?.Trim() ?? string.Empty,
                null,
                request.LocationLabel?.Trim(),
                null,
                null,
                [],
                null,
                null,
                null,
                [],
                "{}",
                error ?? "AI draft generation failed.");
        }

        var sanitized = EnrichmentSanitizer.Sanitize(new EnrichedSpotResult(
            rawOutput.DetailedDescription,
            rawOutput.Tags,
            rawOutput.PriceTier,
            rawOutput.SearchName,
            rawOutput.Latitude,
            rawOutput.Longitude,
            rawOutput.CandidatePhotoUrl,
            rawOutput.ExtraMetadata));

        var finalTitle = Truncate(
            !string.IsNullOrWhiteSpace(rawOutput.Title) ? rawOutput.Title : (!string.IsNullOrWhiteSpace(request.Title) ? request.Title : external?.CanonicalName),
            200) ?? string.Empty;
        var finalBrief = Truncate(
            !string.IsNullOrWhiteSpace(rawOutput.BriefDescription) ? rawOutput.BriefDescription : request.BriefDescription,
            500) ?? string.Empty;
        var finalLocation = Truncate(
            !string.IsNullOrWhiteSpace(rawOutput.LocationLabel) ? rawOutput.LocationLabel : (!string.IsNullOrWhiteSpace(request.LocationLabel) ? request.LocationLabel : external?.FormattedAddress),
            200);
        var finalCategory = Truncate(rawOutput.Category, 64);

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
            var directKey = await remoteImageFetcher.TryFetchAndStoreAsync(sanitized.CandidatePhotoUrl, ct);
            if (directKey is not null)
            {
                photoKeys.Add(directKey);
            }
        }

        if (external is null && (mapLat is null || photoKeys.Count == 0))
        {
            var searchText = !string.IsNullOrWhiteSpace(sanitized.SearchName)
                ? sanitized.SearchName
                : (!string.IsNullOrWhiteSpace(finalLocation) ? $"{finalTitle} {finalLocation}" : finalTitle);

            if (!string.IsNullOrWhiteSpace(searchText))
            {
                external = await waterfall.EnrichAsync(
                    new PlaceLookupQuery(
                        searchText,
                        finalTitle,
                        finalLocation,
                        request.BoardCategory,
                        mapLat,
                        mapLon,
                        request.LanguageCode),
                    ct);

                foreach (var key in external.PhotoKeys)
                {
                    if (!photoKeys.Contains(key, StringComparer.Ordinal))
                    {
                        photoKeys.Add(key);
                    }
                }
            }
        }

        var finalLat = mapLat ?? external?.Latitude ?? sanitized.Latitude;
        var finalLon = mapLon ?? external?.Longitude ?? sanitized.Longitude;
        var metadataJson = external is not null
            ? MergeProviderMetadata(sanitized.MetadataJson, external.CoordinatesProvider, external.PhotoProvider)
            : sanitized.MetadataJson;

        return new SpotAiDraftResult(
            finalTitle,
            finalBrief,
            sanitized.DetailedDescription,
            finalLocation,
            finalCategory,
            sanitized.PriceTier,
            sanitized.Tags,
            sanitized.SearchName,
            finalLat,
            finalLon,
            [.. photoKeys],
            metadataJson);
    }

    public async Task<SpotDuplicateCheckResult> HandleAsync(
        SpotDuplicateCheckRequested request,
        CancellationToken ct)
    {
        if (request.ExistingSpots.Length == 0 || string.IsNullOrWhiteSpace(request.Title))
        {
            return new SpotDuplicateCheckResult([]);
        }

        try
        {
            var response = await chatClient.GetResponseAsync<SemanticDuplicateAiOutput>(
                PromptBuilder.BuildDuplicateCheck(request),
                cancellationToken: ct);

            if (!response.TryGetResult(out var output) || output?.DuplicateSpotIds is null)
            {
                return new SpotDuplicateCheckResult([]);
            }

            var allowedIds = request.ExistingSpots.Select(s => s.SpotId).ToHashSet();
            var matched = new List<Guid>();
            foreach (var rawId in output.DuplicateSpotIds)
            {
                if (Guid.TryParse(rawId, out var id) && allowedIds.Contains(id) && !matched.Contains(id))
                {
                    matched.Add(id);
                }
            }

            return new SpotDuplicateCheckResult([.. matched]);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Semantic AI duplicate check failed for '{Title}'.", request.Title);
            return new SpotDuplicateCheckResult([], "AI duplicate check failed.");
        }
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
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
}
