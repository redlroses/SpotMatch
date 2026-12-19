using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;
using SpotMatch.Contracts.Events;
using Wolverine;

namespace SpotMatch.Api.Modules.Spots;

/// <summary>
/// Idempotently applies AI enrichment completions and failure diagnostics to board places.
/// </summary>
public sealed class SpotEnrichmentResultHandler
{
    private const int MaxPhotosPerSpot = 10;
    private const int MaxTagsPerSpot = 8;

    public async Task HandleAsync(
        SpotEnriched message,
        SpotsDbContext db,
        IBoardReadService boardReadService,
        IMessageContext context,
        TimeProvider timeProvider,
        ILogger<SpotEnrichmentResultHandler> logger,
        CancellationToken ct)
    {
        var spot = await db.Spots.SingleOrDefaultAsync(s => s.Id == message.SpotId, ct);
        if (spot is null)
        {
            logger.LogWarning("Received SpotEnriched for unknown spot {SpotId}", message.SpotId);
            return;
        }

        if (!message.PreserveStatus && spot.Status != SpotStatus.PendingEnrichment)
        {
            logger.LogInformation(
                "Ignored SpotEnriched for spot {SpotId} in non-pending status {Status}",
                spot.Id,
                spot.Status);
            return;
        }

        var board = await boardReadService.GetBoardContextAsync(spot.BoardId, ct);

        if (!string.IsNullOrWhiteSpace(message.DetailedDescription))
        {
            var desc = message.DetailedDescription.Trim();
            spot.DetailedDescription = desc.Length > 2000 ? desc[..2000] : desc;
        }

        if (!string.IsNullOrWhiteSpace(message.SearchName))
        {
            var searchName = message.SearchName.Trim();
            spot.SearchName = searchName.Length > 200 ? searchName[..200] : searchName;
        }

        if (spot.PriceTier is null && message.PriceTier is >= 1 and <= 4)
        {
            spot.PriceTier = message.PriceTier;
        }

        if (spot.Latitude is null &&
            spot.Longitude is null &&
            message.Latitude is double lat &&
            message.Longitude is double lon &&
            IsValidCoordinates(lat, lon))
        {
            spot.Latitude = lat;
            spot.Longitude = lon;
        }

        spot.Tags = MergeTags(spot.Tags, message.Tags);
        spot.PhotoKeys = MergePhotoKeys(spot.PhotoKeys, message.PhotoKeys);
        spot.EnrichmentError = null;

        var existingCandidates = await db.Spots
            .AsNoTracking()
            .Where(s => s.BoardId == spot.BoardId &&
                        s.Id != spot.Id &&
                        (s.Status == SpotStatus.Approved || s.Status == SpotStatus.PendingApproval))
            .Select(s => new SpotDuplicateCandidate(s.Id, s.Title, s.Latitude, s.Longitude))
            .ToListAsync(ct);

        var duplicateMatch = DuplicateSpotDetector.FindMatches(
            new SpotDuplicateCandidate(spot.Id, spot.Title, spot.Latitude, spot.Longitude),
            existingCandidates,
            100.0).FirstOrDefault();

        spot.Metadata = MergeMetadata(spot.Metadata, message.MetadataJson, duplicateMatch);
        if (!message.PreserveStatus)
        {
            spot.Status = (board?.RequireApproval ?? false)
                ? SpotStatus.PendingApproval
                : SpotStatus.Approved;
        }

        spot.UpdatedAt = timeProvider.GetUtcNow();

        await db.SaveChangesAsync(ct);

        if (!message.PreserveStatus && spot.Status == SpotStatus.PendingApproval)
        {
            await context.PublishAsync(new SpotPendingApproval(
                spot.BoardId,
                spot.Id,
                spot.Title,
                spot.CreatedBy));
        }

        await context.PublishAsync(new SpotUpdated(spot.BoardId, spot.Id, spot.Status.ToString(), "enriched"));
    }

    public async Task HandleAsync(
        SpotEnrichmentFailed message,
        SpotsDbContext db,
        IMessageContext context,
        TimeProvider timeProvider,
        ILogger<SpotEnrichmentResultHandler> logger,
        CancellationToken ct)
    {
        var spot = await db.Spots.SingleOrDefaultAsync(s => s.Id == message.SpotId, ct);
        if (spot is null || (!message.PreserveStatus && spot.Status != SpotStatus.PendingEnrichment))
        {
            return;
        }

        var error = string.IsNullOrWhiteSpace(message.Error)
            ? "AI enrichment failed."
            : message.Error.Trim();

        spot.EnrichmentError = error.Length > 500 ? error[..500] : error;
        spot.UpdatedAt = timeProvider.GetUtcNow();

        logger.LogWarning("Recorded enrichment failure for spot {SpotId}: {Error}", spot.Id, spot.EnrichmentError);
        await db.SaveChangesAsync(ct);
        await context.PublishAsync(new SpotUpdated(spot.BoardId, spot.Id, spot.Status.ToString(), "enrichment_failed"));
    }

    private static bool IsValidCoordinates(double lat, double lon) =>
        double.IsFinite(lat) &&
        double.IsFinite(lon) &&
        lat is >= -90.0 and <= 90.0 &&
        lon is >= -180.0 and <= 180.0 &&
        !(Math.Abs(lat) < 0.0001 && Math.Abs(lon) < 0.0001);

    private static string[] MergeTags(string[] existing, string[]? incoming)
    {
        if (incoming is null || incoming.Length == 0)
        {
            return existing.Take(MaxTagsPerSpot).ToArray();
        }

        return existing
            .Concat(incoming)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim().TrimStart('#').Trim().ToLowerInvariant())
            .Where(t => t.Length > 0)
            .Select(t => t.Length > 40 ? t[..40] : t)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxTagsPerSpot)
            .ToArray();
    }

    private static string[] MergePhotoKeys(string[] existing, string[]? incoming)
    {
        if (incoming is null || incoming.Length == 0)
        {
            return existing.Take(MaxPhotosPerSpot).ToArray();
        }

        return existing
            .Concat(incoming)
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k.Trim())
            .Distinct(StringComparer.Ordinal)
            .Take(MaxPhotosPerSpot)
            .ToArray();
    }

    private static string MergeMetadata(
        string existingJson,
        string incomingJson,
        DuplicateMatch? duplicateMatch)
    {
        var merged = ParseObjectOrEmpty(existingJson);
        var incoming = ParseObjectOrEmpty(incomingJson);

        foreach (var kvp in incoming)
        {
            if (kvp.Value is not null)
            {
                merged[kvp.Key] = kvp.Value.DeepClone();
            }
        }

        if (duplicateMatch is not null)
        {
            merged["possibleDuplicateOfSpotId"] = duplicateMatch.SpotId.ToString();
            merged["possibleDuplicateOfTitle"] = duplicateMatch.Title;
        }

        return merged.ToJsonString();
    }

    private static JsonObject ParseObjectOrEmpty(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new JsonObject();
        }

        try
        {
            return JsonNode.Parse(json) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            return new JsonObject();
        }
    }
}
