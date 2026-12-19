using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;
using SpotMatch.Api.Modules.Boards;
using SpotMatch.Contracts.Events;
using SpotMatch.Media;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace SpotMatch.Api.Modules.Spots;

public sealed class SpotService(
    IDbContextOutbox<SpotsDbContext> outbox,
    IBoardReadService boardReadService,
    IVotingReadService votingReadService,
    IUserReadService userReadService,
    IMediaStorage mediaStorage,
    ImageProcessor imageProcessor,
    IHttpClientFactory httpClientFactory,
    IMessageBus messageBus,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<SpotService> logger)
{
    private const int MaxPhotosPerSpot = 10;
    private const int MaxPhotoImportBytes = 10_485_760;

    public async Task<Result<SpotDto>> CreateAsync(
        Guid boardId,
        long telegramId,
        CreateSpotRequest request,
        string? acceptLanguage,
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

        if (!TryValidateSourceUrl(request.SourceUrl, out var sourceUrl, out var sourceUrlError))
        {
            return sourceUrlError!;
        }

        var latitude = request.Latitude;
        var longitude = request.Longitude;
        if (latitude is null &&
            longitude is null &&
            sourceUrl is not null &&
            MapUrlCoordinateParser.TryParse(sourceUrl, out var parsedLat, out var parsedLon))
        {
            latitude = parsedLat;
            longitude = parsedLon;
        }

        var detailedDescription = string.IsNullOrWhiteSpace(request.DetailedDescription)
            ? null
            : request.DetailedDescription.Trim();
        if (detailedDescription?.Length > 2000)
        {
            return Error.Validation("spots.invalid_detailed_description", "Detailed description must not exceed 2000 characters.");
        }

        var searchName = string.IsNullOrWhiteSpace(request.SearchName)
            ? null
            : request.SearchName.Trim();
        if (searchName?.Length > 200)
        {
            return Error.Validation("spots.invalid_search_name", "Search name must not exceed 200 characters.");
        }

        var photoKeys = new List<string>();
        if (request.PhotoUrls is { Length: > 0 })
        {
            foreach (var rawUrl in request.PhotoUrls)
            {
                if (MediaKeyHelper.TryExtractKey(mediaStorage, rawUrl, out var key) &&
                    !photoKeys.Contains(key, StringComparer.Ordinal))
                {
                    photoKeys.Add(key);
                    if (photoKeys.Count >= MaxPhotosPerSpot)
                    {
                        break;
                    }
                }
            }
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
            DetailedDescription = detailedDescription,
            Tags = normalizedTags,
            SourceUrl = sourceUrl,
            Latitude = latitude,
            Longitude = longitude,
            SearchName = searchName,
            PhotoKeys = [.. photoKeys],
            Status = request.SkipAiEnrichment
                ? (board.RequireApproval ? SpotStatus.PendingApproval : SpotStatus.Approved)
                : SpotStatus.PendingEnrichment,
            CreatedBy = telegramId,
            CreatedAt = now,
            UpdatedAt = now
        };

        if (request.SkipAiEnrichment)
        {
            var existingCandidates = await outbox.DbContext.Spots
                .AsNoTracking()
                .Where(s => s.BoardId == boardId &&
                            (s.Status == SpotStatus.Approved || s.Status == SpotStatus.PendingApproval))
                .Select(s => new SpotDuplicateCandidate(s.Id, s.Title, s.Latitude, s.Longitude))
                .ToListAsync(ct);

            var dup = DuplicateSpotDetector.FindMatches(
                new SpotDuplicateCandidate(spot.Id, spot.Title, spot.Latitude, spot.Longitude),
                existingCandidates,
                100.0).FirstOrDefault();

            if (dup is not null)
            {
                var meta = new JsonObject
                {
                    ["possibleDuplicateOfSpotId"] = dup.SpotId.ToString(),
                    ["possibleDuplicateOfTitle"] = dup.Title
                };
                spot.Metadata = meta.ToJsonString();
            }
        }

        outbox.DbContext.Spots.Add(spot);

        if (request.SkipAiEnrichment)
        {
            if (spot.Status == SpotStatus.PendingApproval)
            {
                await outbox.PublishAsync(new SpotPendingApproval(
                    spot.BoardId,
                    spot.Id,
                    spot.Title,
                    spot.CreatedBy));
            }
        }
        else
        {
            var languageCode = await ResolveLanguageCodeAsync(telegramId, acceptLanguage, ct);
            await outbox.PublishAsync(new SpotEnrichmentRequested(
                spot.Id,
                boardId,
                board.Category,
                spot.Title,
                spot.BriefDescription,
                spot.SourceUrl,
                spot.LocationLabel,
                PreserveStatus: false,
                ExistingLatitude: spot.Latitude,
                ExistingLongitude: spot.Longitude,
                LanguageCode: languageCode));
        }

        await outbox.PublishAsync(new SpotUpdated(boardId, spot.Id, spot.Status.ToString(), "created"));

        await outbox.SaveChangesAndFlushMessagesAsync(ct);

        return ToDto(spot);
    }

    public async Task<Result<SpotDto>> UpdateAsync(
        Guid boardId,
        Guid spotId,
        long telegramId,
        UpdateSpotRequest request,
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

        var isCreatorBeforeApproval = spot.CreatedBy == telegramId && spot.Status != SpotStatus.Approved;
        if (role != BoardRole.Admin && !isCreatorBeforeApproval)
        {
            return Error.Forbidden("spots.forbidden", "Only admins or the creator before approval can edit this spot.");
        }

        outbox.DbContext.Entry(spot).Property(x => x.Version).OriginalValue = request.Version;

        var editError = ValidateAndApplyEdits(spot, request, out var removedKeys);
        if (editError is not null)
        {
            return editError;
        }

        spot.UpdatedAt = now;
        await outbox.PublishAsync(new SpotUpdated(boardId, spot.Id, spot.Status.ToString(), "updated"));
        await outbox.SaveChangesAndFlushMessagesAsync(ct);

        await TryDeleteUnreferencedMediaKeysAsync(removedKeys, ct);
        return ToDto(spot);
    }

    public async Task<Result<bool>> DeleteAsync(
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

        if (role != BoardRole.Admin)
        {
            return Error.Forbidden("boards.admin_required", "Only board admins can delete spots.");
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

        var photoKeys = spot.PhotoKeys.ToArray();
        outbox.DbContext.Spots.Remove(spot);
        await outbox.PublishAsync(new SpotDeleted(boardId, spotId, photoKeys));
        await outbox.SaveChangesAndFlushMessagesAsync(ct);

        return true;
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

    public async Task<Result<PhotoUploadDto>> ImportPhotoFromUrlAsync(
        Guid boardId,
        Guid spotId,
        long telegramId,
        string rawUrl,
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

        var spot = await outbox.DbContext.Spots
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == spotId && s.BoardId == boardId, ct);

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

        if (!await SsrfUrlValidator.IsSafeExternalHttpsUrlAsync(rawUrl, ct))
        {
            return Error.Validation("media.unsafe_url", "URL must be a safe public HTTPS image URL.");
        }

        byte[] imageBytes;
        try
        {
            var client = httpClientFactory.CreateClient("spot-photo-import");
            using var request = new HttpRequestMessage(HttpMethod.Get, rawUrl.Trim());
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

            if (!response.IsSuccessStatusCode)
            {
                return Error.Validation("media.fetch_failed", "Failed to download image from the provided URL.");
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is null || !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return Error.Validation("media.not_image", "The provided URL did not return an image.");
            }

            if (response.Content.Headers.ContentLength is long contentLength && contentLength > MaxPhotoImportBytes)
            {
                return Error.Validation("media.invalid_size", "Image size must not exceed 10 MB.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            await using var memory = new MemoryStream();
            var buffer = new byte[16 * 1024];
            var totalRead = 0;

            while (true)
            {
                var bytesRead = await stream.ReadAsync(buffer, ct);
                if (bytesRead == 0)
                {
                    break;
                }

                totalRead += bytesRead;
                if (totalRead > MaxPhotoImportBytes)
                {
                    return Error.Validation("media.invalid_size", "Image size must not exceed 10 MB.");
                }

                memory.Write(buffer, 0, bytesRead);
            }

            imageBytes = memory.ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to import photo from URL for spot {SpotId}", spotId);
            return Error.Validation("media.fetch_failed", "Failed to download image from the provided URL.");
        }

        return await UploadPhotoAsync(boardId, spotId, telegramId, imageBytes, ct);
    }

    public async Task<Result<SpotDto>> ModerateAsync(
        Guid boardId,
        Guid spotId,
        long telegramId,
        ModerateSpotRequest request,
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

        List<string> removedKeys = [];
        if (request.Edits is not null)
        {
            outbox.DbContext.Entry(spot).Property(x => x.Version).OriginalValue = request.Edits.Version;
            var editError = ValidateAndApplyEdits(spot, request.Edits, out removedKeys);
            if (editError is not null)
            {
                return editError;
            }
        }

        spot.Status = request.Approve ? SpotStatus.Approved : SpotStatus.Rejected;
        spot.ApprovedBy = request.Approve ? telegramId : null;
        spot.UpdatedAt = now;

        await outbox.PublishAsync(new SpotUpdated(boardId, spot.Id, spot.Status.ToString(), "moderated"));
        await outbox.SaveChangesAndFlushMessagesAsync(ct);
        await TryDeleteUnreferencedMediaKeysAsync(removedKeys, ct);
        return ToDto(spot);
    }

    public async Task<Result<SpotDto>> RetryEnrichmentAsync(
        Guid boardId,
        Guid spotId,
        long telegramId,
        string? acceptLanguage,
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

        var languageCode = await ResolveLanguageCodeAsync(telegramId, acceptLanguage, ct);
        await outbox.PublishAsync(new SpotEnrichmentRequested(
            spot.Id,
            boardId,
            board.Category,
            spot.Title,
            spot.BriefDescription,
            spot.SourceUrl,
            spot.LocationLabel,
            PreserveStatus: false,
            ExistingLatitude: spot.Latitude,
            ExistingLongitude: spot.Longitude,
            LanguageCode: languageCode));

        await outbox.SaveChangesAndFlushMessagesAsync(ct);
        return ToDto(spot);
    }

    public async Task<Result<SpotDto>> ReEnrichAsync(
        Guid boardId,
        Guid spotId,
        long telegramId,
        string? acceptLanguage,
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
            return Error.Forbidden("boards.admin_required", "Only board admins can re-enrich spots.");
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

        var preserveStatus = spot.Status != SpotStatus.PendingEnrichment;
        spot.EnrichmentError = null;
        spot.UpdatedAt = now;

        var languageCode = await ResolveLanguageCodeAsync(telegramId, acceptLanguage, ct);
        await outbox.PublishAsync(new SpotEnrichmentRequested(
            spot.Id,
            boardId,
            board.Category,
            spot.Title,
            spot.BriefDescription,
            spot.SourceUrl,
            spot.LocationLabel,
            PreserveStatus: preserveStatus,
            ExistingLatitude: spot.Latitude,
            ExistingLongitude: spot.Longitude,
            LanguageCode: languageCode));

        await outbox.SaveChangesAndFlushMessagesAsync(ct);
        return ToDto(spot);
    }

    public async Task<Result<SpotAiDraftDto>> GenerateAiDraftAsync(
        Guid boardId,
        long telegramId,
        GenerateSpotDraftRequest request,
        string? acceptLanguage,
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

        if (!board.IsActive(timeProvider.GetUtcNow()))
        {
            return Error.Conflict("boards.inactive", "Archived or expired boards cannot be modified.");
        }

        if (string.IsNullOrWhiteSpace(request.Title) &&
            string.IsNullOrWhiteSpace(request.BriefDescription) &&
            string.IsNullOrWhiteSpace(request.SourceUrl))
        {
            return Error.Validation("spots.empty_draft_input", "Provide a title, description, or link to generate a draft.");
        }

        if (!TryValidateSourceUrl(request.SourceUrl, out var sourceUrl, out var sourceUrlError))
        {
            return sourceUrlError!;
        }

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("rabbitmq")))
        {
            return Error.Conflict("spots.ai_unavailable", "AI enrichment worker is not configured.");
        }

        var languageCode = await ResolveLanguageCodeAsync(telegramId, acceptLanguage, ct);
        SpotAiDraftResult reply;
        try
        {
            reply = await messageBus.InvokeAsync<SpotAiDraftResult>(
                new SpotAiDraftRequested(
                    board.Category,
                    request.Title?.Trim(),
                    request.BriefDescription?.Trim(),
                    sourceUrl,
                    request.LocationLabel?.Trim(),
                    languageCode),
                ct,
                TimeSpan.FromSeconds(110));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TimeoutException)
        {
            return Error.Conflict("spots.ai_timeout", "AI draft generation timed out. Please try again.");
        }

        if (!string.IsNullOrWhiteSpace(reply.Error))
        {
            return Error.Conflict("spots.ai_failed", reply.Error);
        }

        return new SpotAiDraftDto(
            reply.Title,
            reply.BriefDescription,
            reply.DetailedDescription,
            reply.LocationLabel,
            reply.Category,
            reply.PriceTier,
            reply.Tags,
            reply.SearchName,
            reply.Latitude,
            reply.Longitude,
            reply.PhotoKeys.Select(mediaStorage.GetPublicUrl).ToArray(),
            reply.PhotoKeys.Select(k => mediaStorage.GetPublicUrl(mediaStorage.GetThumbKey(k))).ToArray());
    }

    public async Task<Result<IReadOnlyList<DuplicateCandidateDto>>> CheckDuplicatesAsync(
        Guid boardId,
        long telegramId,
        CheckDuplicatesRequest request,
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

        var trimmedTitle = request.Title?.Trim() ?? string.Empty;
        var lat = request.Latitude;
        var lon = request.Longitude;

        if (lat is null && lon is null &&
            !string.IsNullOrWhiteSpace(request.SourceUrl) &&
            MapUrlCoordinateParser.TryParse(request.SourceUrl, out var parsedLat, out var parsedLon))
        {
            lat = parsedLat;
            lon = parsedLon;
        }

        if (trimmedTitle.Length == 0 && lat is null)
        {
            return Array.Empty<DuplicateCandidateDto>();
        }

        var existingSpots = await outbox.DbContext.Spots
            .AsNoTracking()
            .Where(s => s.BoardId == boardId &&
                        s.Status != SpotStatus.Rejected &&
                        (request.ExcludeSpotId == null || s.Id != request.ExcludeSpotId.Value))
            .OrderByDescending(s => s.CreatedAt)
            .Take(200)
            .ToListAsync(ct);

        if (existingSpots.Count == 0)
        {
            return Array.Empty<DuplicateCandidateDto>();
        }

        var spotById = existingSpots.ToDictionary(s => s.Id);
        var target = new SpotDuplicateCandidate(request.ExcludeSpotId ?? Guid.Empty, trimmedTitle, lat, lon);
        var deterministicMatches = DuplicateSpotDetector.FindMatches(
            target,
            existingSpots.Select(s => new SpotDuplicateCandidate(s.Id, s.Title, s.Latitude, s.Longitude)),
            150.0);

        var results = new List<DuplicateCandidateDto>();
        var seenIds = new HashSet<Guid>();

        foreach (var match in deterministicMatches.Take(5))
        {
            if (!spotById.TryGetValue(match.SpotId, out var spot) || !seenIds.Add(spot.Id))
            {
                continue;
            }

            results.Add(ToDuplicateCandidateDto(spot, match.Reason, match.DistanceMeters, match.Similarity));
        }

        if (request.UseAi &&
            !string.IsNullOrWhiteSpace(trimmedTitle) &&
            !string.IsNullOrWhiteSpace(configuration.GetConnectionString("rabbitmq")))
        {
            try
            {
                var aiReply = await messageBus.InvokeAsync<SpotDuplicateCheckResult>(
                    new SpotDuplicateCheckRequested(
                        board.Category,
                        trimmedTitle,
                        request.LocationLabel?.Trim(),
                        existingSpots
                            .Take(50)
                            .Select(s => new ExistingSpotSummary(s.Id, s.Title, s.LocationLabel))
                            .ToArray()),
                    ct,
                    TimeSpan.FromSeconds(60));

                foreach (var spotId in aiReply.DuplicateSpotIds)
                {
                    if (spotById.TryGetValue(spotId, out var spot) && seenIds.Add(spot.Id))
                    {
                        results.Add(ToDuplicateCandidateDto(spot, "ai_semantic", null, 0.9));
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Semantic AI duplicate check failed on board {BoardId}.", boardId);
            }
        }

        return results;
    }

    public async Task<Result<BoardSpotFacetsDto>> GetBoardFacetsAsync(
        Guid boardId,
        long telegramId,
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

        var rows = await outbox.DbContext.Spots
            .AsNoTracking()
            .Where(s => s.BoardId == boardId && s.Status != SpotStatus.Rejected)
            .Select(s => new { s.Category, s.Tags })
            .ToListAsync(ct);

        var categories = rows
            .Select(r => r.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .Take(15)
            .ToArray();

        var tags = rows
            .SelectMany(r => r.Tags)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .GroupBy(t => t.Trim().ToLowerInvariant(), StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key)
            .Take(15)
            .ToArray();

        return new BoardSpotFacetsDto(categories, tags);
    }

    private DuplicateCandidateDto ToDuplicateCandidateDto(
        Spot spot,
        string reason,
        double? distanceMeters,
        double similarity) =>
        new(
            spot.Id,
            spot.Title,
            spot.LocationLabel,
            spot.Category,
            spot.BriefDescription,
            spot.PhotoKeys.Select(k => mediaStorage.GetPublicUrl(mediaStorage.GetThumbKey(k))).ToArray(),
            spot.PhotoKeys.Select(mediaStorage.GetPublicUrl).ToArray(),
            spot.Status,
            reason,
            distanceMeters,
            similarity);

    private Error? ValidateAndApplyEdits(Spot spot, UpdateSpotRequest request, out List<string> removedKeys)
    {
        removedKeys = [];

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

        var detailedDescription = string.IsNullOrWhiteSpace(request.DetailedDescription)
            ? null
            : request.DetailedDescription.Trim();
        if (detailedDescription?.Length > 2000)
        {
            return Error.Validation("spots.invalid_detailed_description", "Detailed description must not exceed 2000 characters.");
        }

        var locationLabel = string.IsNullOrWhiteSpace(request.LocationLabel) ? null : request.LocationLabel.Trim();
        if (locationLabel?.Length > 200)
        {
            return Error.Validation("spots.invalid_location", "Location label must not exceed 200 characters.");
        }

        var category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        if (category?.Length > 64)
        {
            return Error.Validation("spots.invalid_category", "Category must not exceed 64 characters.");
        }

        var searchName = string.IsNullOrWhiteSpace(request.SearchName) ? null : request.SearchName.Trim();
        if (searchName?.Length > 200)
        {
            return Error.Validation("spots.invalid_search_name", "Search name must not exceed 200 characters.");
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

        if (!TryValidateSourceUrl(request.SourceUrl, out var sourceUrl, out var sourceUrlError))
        {
            return sourceUrlError;
        }

        spot.Title = title;
        spot.BriefDescription = briefDescription;
        spot.DetailedDescription = detailedDescription;
        spot.LocationLabel = locationLabel;
        spot.Category = category;
        spot.PriceTier = request.PriceTier;
        spot.Tags = NormalizeTags(request.Tags);
        spot.SourceUrl = sourceUrl;
        spot.Latitude = request.Latitude;
        spot.Longitude = request.Longitude;
        spot.SearchName = searchName;

        if (request.RemovePhotoUrls is { Length: > 0 })
        {
            var keysToRemove = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in request.RemovePhotoUrls)
            {
                if (MediaKeyHelper.TryExtractKey(mediaStorage, raw, out var key))
                {
                    keysToRemove.Add(key);
                }
            }

            if (keysToRemove.Count > 0)
            {
                removedKeys = spot.PhotoKeys.Where(keysToRemove.Contains).ToList();
                spot.PhotoKeys = spot.PhotoKeys.Where(k => !keysToRemove.Contains(k)).ToArray();
            }
        }

        return null;
    }

    private async Task TryDeleteUnreferencedMediaKeysAsync(IReadOnlyCollection<string> keys, CancellationToken ct)
    {
        if (keys.Count == 0)
        {
            return;
        }

        foreach (var key in keys.Distinct(StringComparer.Ordinal))
        {
            var stillReferenced = await outbox.DbContext.Spots
                .AsNoTracking()
                .AnyAsync(s => s.PhotoKeys.Contains(key), ct);

            if (stillReferenced)
            {
                continue;
            }

            try
            {
                await mediaStorage.DeleteAsync(key, ct);
                await mediaStorage.DeleteAsync(mediaStorage.GetThumbKey(key), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to delete removed spot photo {Key}", key);
            }
        }
    }

    private static bool TryValidateSourceUrl(string? rawSourceUrl, out string? normalized, out Error? error)
    {
        normalized = null;
        error = null;

        if (string.IsNullOrWhiteSpace(rawSourceUrl))
        {
            return true;
        }

        var candidateUrl = rawSourceUrl.Trim();
        if (candidateUrl.Length > 2048 ||
            !Uri.TryCreate(candidateUrl, UriKind.Absolute, out var parsedSourceUri) ||
            (parsedSourceUri.Scheme != Uri.UriSchemeHttp && parsedSourceUri.Scheme != Uri.UriSchemeHttps))
        {
            error = Error.Validation("spots.invalid_source_url", "Source URL must be an absolute HTTP or HTTPS URL.");
            return false;
        }

        normalized = candidateUrl;
        return true;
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

    private async Task<string> ResolveLanguageCodeAsync(
        long telegramId,
        string? acceptLanguage,
        CancellationToken ct)
    {
        var users = await userReadService.GetUsersByIdsAsync([telegramId], ct);
        var userLanguageCode = users.TryGetValue(telegramId, out var user) ? user.LanguageCode : null;
        return PreferredLanguageResolver.Resolve(userLanguageCode, acceptLanguage);
    }
}
