using System.Text;
using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;
using SpotMatch.Api.Modules.Boards;
using SpotMatch.Contracts.Events;
using SpotMatch.Media;
using Wolverine.EntityFrameworkCore;

namespace SpotMatch.Api.Modules.Spots;

public sealed class SpotService(
    IDbContextOutbox<SpotsDbContext> outbox,
    IBoardReadService boardReadService,
    IVotingReadService votingReadService,
    IMediaStorage mediaStorage,
    ImageProcessor imageProcessor,
    TimeProvider timeProvider)
{
    private const int MaxPhotosPerSpot = 10;

    public async Task<Result<SpotDto>> CreateAsync(
        Guid boardId,
        long telegramId,
        CreateSpotRequest request,
        CancellationToken ct)
    {
        var board = await boardReadService.GetBoardContextAsync(boardId, ct);
        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        if (!board.Members.ContainsKey(telegramId))
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        var now = timeProvider.GetUtcNow();
        if (!board.IsActive(now))
        {
            return Error.Conflict("boards.inactive", "Archived or expired boards cannot be modified.");
        }

        var title = request.Title.Trim();
        if (title.Length is < 1 or > 200)
        {
            return Error.Validation("spots.invalid_title", "Spot title must be between 1 and 200 characters.");
        }

        var briefDescription = request.BriefDescription.Trim();
        if (briefDescription.Length is < 1 or > 500)
        {
            return Error.Validation("spots.invalid_description", "Brief description must be between 1 and 500 characters.");
        }

        if (request.PriceTier is < 1 or > 4)
        {
            return Error.Validation("spots.invalid_price_tier", "Price tier must be between 1 and 4.");
        }

        if ((request.Latitude is null) != (request.Longitude is null) ||
            request.Latitude is < -90 or > 90 ||
            request.Longitude is < -180 or > 180)
        {
            return Error.Validation("spots.invalid_coordinates", "Coordinates must both be within valid latitude and longitude ranges.");
        }

        string? sourceUrl = null;
        if (!string.IsNullOrWhiteSpace(request.SourceUrl))
        {
            var candidateUrl = request.SourceUrl.Trim();
            if (candidateUrl.Length > 2048 ||
                !Uri.TryCreate(candidateUrl, UriKind.Absolute, out var parsedSourceUri) ||
                (parsedSourceUri.Scheme != Uri.UriSchemeHttp && parsedSourceUri.Scheme != Uri.UriSchemeHttps))
            {
                return Error.Validation("spots.invalid_source_url", "Source URL must be an absolute HTTP or HTTPS URL.");
            }

            sourceUrl = candidateUrl;
        }

        var normalizedTags = NormalizeTags(request.Tags);
        var spot = new Spot
        {
            Id = Guid.CreateVersion7(),
            BoardId = boardId,
            Title = title,
            LocationLabel = request.LocationLabel?.Trim(),
            Category = request.Category?.Trim(),
            PriceTier = request.PriceTier,
            BriefDescription = briefDescription,
            Tags = normalizedTags,
            SourceUrl = sourceUrl,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            Status = SpotStatus.PendingEnrichment,
            CreatedBy = telegramId,
            CreatedAt = now,
            UpdatedAt = now
        };

        outbox.DbContext.Spots.Add(spot);

        await outbox.PublishAsync(new SpotEnrichmentRequested(
            spot.Id,
            boardId,
            board.Category,
            spot.Title,
            spot.BriefDescription,
            spot.SourceUrl,
            spot.LocationLabel));

        await outbox.SaveChangesAndFlushMessagesAsync(ct);

        return ToDto(spot);
    }

    public async Task<Result<PagedSpotsDto>> GetDeckAsync(
        Guid boardId,
        long telegramId,
        string? cursor,
        int limit,
        CancellationToken ct)
    {
        var board = await boardReadService.GetBoardContextAsync(boardId, ct);
        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        if (!board.Members.ContainsKey(telegramId))
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        var pageSize = Math.Clamp(limit, 1, 50);
        var votedIds = await votingReadService.GetVotedSpotIdsAsync(boardId, telegramId, ct);

        var query = outbox.DbContext.Spots
            .AsNoTracking()
            .Where(s => s.BoardId == boardId && s.Status == SpotStatus.Approved);

        if (votedIds.Count > 0)
        {
            query = query.Where(s => !votedIds.Contains(s.Id));
        }

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (!TryDecodeCursor(cursor, out var cursorTime, out var cursorId))
            {
                return Error.Validation("spots.invalid_cursor", "Invalid pagination cursor.");
            }

            query = query.Where(s =>
                s.CreatedAt < cursorTime ||
                (s.CreatedAt == cursorTime && s.Id.CompareTo(cursorId) < 0));
        }

        var items = await query
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        return BuildPage(items, pageSize);
    }

    public async Task<Result<PagedSpotsDto>> GetSpotsAsync(
        Guid boardId,
        long telegramId,
        SpotStatus? status,
        string? category,
        string? tag,
        string? q,
        string? cursor,
        int limit,
        CancellationToken ct)
    {
        var board = await boardReadService.GetBoardContextAsync(boardId, ct);
        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        if (!board.Members.ContainsKey(telegramId))
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        var pageSize = Math.Clamp(limit, 1, 50);

        var query = outbox.DbContext.Spots
            .AsNoTracking()
            .Where(s => s.BoardId == boardId);

        if (status is not null)
        {
            query = query.Where(s => s.Status == status.Value);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var trimmedCategory = category.Trim();
            query = query.Where(s => s.Category == trimmedCategory);
        }

        if (!string.IsNullOrWhiteSpace(tag))
        {
            var normalizedTag = tag.Trim().ToLowerInvariant();
            query = query.Where(s => s.Tags.Contains(normalizedTag));
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = $"%{q.Trim()}%";
            query = query.Where(s =>
                EF.Functions.ILike(s.Title, pattern) ||
                (s.LocationLabel != null && EF.Functions.ILike(s.LocationLabel, pattern)));
        }

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (!TryDecodeCursor(cursor, out var cursorTime, out var cursorId))
            {
                return Error.Validation("spots.invalid_cursor", "Invalid pagination cursor.");
            }

            query = query.Where(s =>
                s.CreatedAt < cursorTime ||
                (s.CreatedAt == cursorTime && s.Id.CompareTo(cursorId) < 0));
        }

        var items = await query
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        return BuildPage(items, pageSize);
    }

    public async Task<Result<PhotoUploadDto>> UploadPhotoAsync(
        Guid boardId,
        Guid spotId,
        long telegramId,
        byte[] imageBytes,
        CancellationToken ct)
    {
        var board = await boardReadService.GetBoardContextAsync(boardId, ct);
        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        if (!board.Members.TryGetValue(telegramId, out var role))
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        if (!board.IsActive(timeProvider.GetUtcNow()))
        {
            return Error.Conflict("boards.inactive", "Archived or expired boards cannot be modified.");
        }

        var spot = await outbox.DbContext.Spots.SingleOrDefaultAsync(
            s => s.Id == spotId && s.BoardId == boardId,
            ct);

        if (spot is null)
        {
            return Error.NotFound("spots.not_found", "Spot not found on this board.");
        }

        if (role != BoardRole.Admin && spot.CreatedBy != telegramId)
        {
            return Error.Forbidden("spots.forbidden", "Only the spot creator or a board admin can upload photos.");
        }

        if (spot.PhotoKeys.Length >= MaxPhotosPerSpot)
        {
            return Error.Conflict("spots.max_photos", $"A spot can have at most {MaxPhotosPerSpot} photos.");
        }

        var processed = imageProcessor.Process(imageBytes);

        await using var fullStream = new MemoryStream(processed.FullBytes, writable: false);
        await using var thumbStream = new MemoryStream(processed.ThumbBytes, writable: false);

        await mediaStorage.UploadAsync(processed.FullKey, fullStream, "image/webp", ct);
        await mediaStorage.UploadAsync(processed.ThumbKey, thumbStream, "image/webp", ct);

        if (!spot.PhotoKeys.Contains(processed.FullKey, StringComparer.Ordinal))
        {
            spot.PhotoKeys = [.. spot.PhotoKeys, processed.FullKey];
        }

        spot.UpdatedAt = timeProvider.GetUtcNow();
        await outbox.DbContext.SaveChangesAsync(ct);

        return new PhotoUploadDto(
            processed.FullKey,
            mediaStorage.GetPublicUrl(processed.FullKey),
            mediaStorage.GetPublicUrl(processed.ThumbKey),
            processed.Width,
            processed.Height);
    }

    public async Task<Result<SpotDto>> ModerateAsync(
        Guid boardId,
        Guid spotId,
        long telegramId,
        bool approve,
        CancellationToken ct)
    {
        var board = await boardReadService.GetBoardContextAsync(boardId, ct);
        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        if (!board.Members.TryGetValue(telegramId, out var role))
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        if (role != BoardRole.Admin)
        {
            return Error.Forbidden("boards.admin_required", "Only board admins can moderate spots.");
        }

        var now = timeProvider.GetUtcNow();
        if (!board.IsActive(now))
        {
            return Error.Conflict("boards.inactive", "Archived or expired boards cannot be modified.");
        }

        var spot = await outbox.DbContext.Spots.SingleOrDefaultAsync(
            s => s.Id == spotId && s.BoardId == boardId,
            ct);

        if (spot is null)
        {
            return Error.NotFound("spots.not_found", "Spot not found on this board.");
        }

        spot.Status = approve ? SpotStatus.Approved : SpotStatus.Rejected;
        spot.ApprovedBy = approve ? telegramId : null;
        spot.UpdatedAt = now;

        await outbox.DbContext.SaveChangesAsync(ct);
        return ToDto(spot);
    }

    public async Task<Result<SpotDto>> RetryEnrichmentAsync(
        Guid boardId,
        Guid spotId,
        long telegramId,
        CancellationToken ct)
    {
        var board = await boardReadService.GetBoardContextAsync(boardId, ct);
        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        if (!board.Members.TryGetValue(telegramId, out var role))
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        var now = timeProvider.GetUtcNow();
        if (!board.IsActive(now))
        {
            return Error.Conflict("boards.inactive", "Archived or expired boards cannot be modified.");
        }

        var spot = await outbox.DbContext.Spots.SingleOrDefaultAsync(
            s => s.Id == spotId && s.BoardId == boardId,
            ct);

        if (spot is null)
        {
            return Error.NotFound("spots.not_found", "Spot not found on this board.");
        }

        if (role != BoardRole.Admin && spot.CreatedBy != telegramId)
        {
            return Error.Forbidden("spots.forbidden", "Only the spot creator or a board admin can retry enrichment.");
        }

        if (string.IsNullOrWhiteSpace(spot.EnrichmentError))
        {
            return Error.Conflict("spots.not_failed", "Only spots with an enrichment error can be retried.");
        }

        spot.EnrichmentError = null;
        spot.Status = SpotStatus.PendingEnrichment;
        spot.UpdatedAt = now;

        await outbox.PublishAsync(new SpotEnrichmentRequested(
            spot.Id,
            boardId,
            board.Category,
            spot.Title,
            spot.BriefDescription,
            spot.SourceUrl,
            spot.LocationLabel));

        await outbox.SaveChangesAndFlushMessagesAsync(ct);
        return ToDto(spot);
    }

    private PagedSpotsDto BuildPage(List<Spot> rows, int pageSize)
    {
        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows.Take(pageSize).ToList() : rows;
        var nextCursor = hasMore && page.Count > 0
            ? EncodeCursor(page[^1].CreatedAt, page[^1].Id)
            : null;

        return new PagedSpotsDto(page.Select(ToDto).ToList(), nextCursor);
    }

    private SpotDto ToDto(Spot spot) =>
        new(
            spot.Id,
            spot.BoardId,
            spot.Title,
            spot.LocationLabel,
            spot.Category,
            spot.PriceTier,
            spot.BriefDescription,
            spot.DetailedDescription,
            spot.Tags,
            spot.SourceUrl,
            spot.Latitude,
            spot.Longitude,
            spot.SearchName,
            spot.PhotoKeys.Select(mediaStorage.GetPublicUrl).ToArray(),
            spot.PhotoKeys.Select(k => mediaStorage.GetPublicUrl(mediaStorage.GetThumbKey(k))).ToArray(),
            spot.Metadata,
            spot.Status,
            spot.EnrichmentError,
            spot.CreatedBy,
            spot.CreatedAt,
            spot.UpdatedAt,
            spot.Version);

    private static string[] NormalizeTags(string[]? tags) =>
        tags is null
            ? []
            : tags
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim().ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .Take(8)
                .ToArray();

    private static string EncodeCursor(DateTimeOffset createdAt, Guid id)
    {
        var payload = $"{createdAt.UtcTicks}:{id:N}";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(payload))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static bool TryDecodeCursor(string cursor, out DateTimeOffset createdAt, out Guid id)
    {
        createdAt = default;
        id = default;

        try
        {
            var padded = cursor.Replace('-', '+').Replace('_', '/');
            padded = (padded.Length % 4) switch
            {
                2 => padded + "==",
                3 => padded + "=",
                _ => padded
            };

            var text = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            var parts = text.Split(':');
            if (parts.Length != 2 ||
                !long.TryParse(parts[0], out var ticks) ||
                !Guid.TryParseExact(parts[1], "N", out id))
            {
                return false;
            }

            createdAt = new DateTimeOffset(ticks, TimeSpan.Zero);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
