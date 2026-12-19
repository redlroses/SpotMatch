using System.Security.Claims;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Spots;

/// <summary>
/// HTTP endpoints for board places, swipe deck pagination, moderation, and photo uploads.
/// </summary>
public static class SpotsEndpoints
{
    public static IEndpointRouteBuilder MapSpotsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/boards/{boardId:guid}/spots")
            .WithTags("Spots")
            .RequireAuthorization();

        group.MapGet("/deck", GetDeckAsync)
            .WithName("GetSwipeDeck")
            .WithSummary("Returns approved unvoted spots for the current user using keyset pagination")
            .Produces<PagedSpotsDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/", GetSpotsAsync)
            .WithName("GetBoardSpots")
            .WithSummary("Lists spots on a board with optional filters and keyset pagination")
            .Produces<PagedSpotsDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/facets", GetBoardFacetsAsync)
            .WithName("GetBoardSpotFacets")
            .WithSummary("Returns distinct categories and popular tags used on a board")
            .Produces<BoardSpotFacetsDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/ai-draft", GenerateAiDraftAsync)
            .RequireRateLimiting("create-spot")
            .WithName("GenerateSpotAiDraft")
            .WithSummary("Generates an editable AI spot draft and fetches WebP photos before saving")
            .Produces<SpotAiDraftDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/check-duplicates", CheckDuplicatesAsync)
            .WithName("CheckSpotDuplicates")
            .WithSummary("Detects potential duplicate places using geo proximity, transliteration, and optional AI check")
            .Produces<IReadOnlyList<DuplicateCandidateDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", CreateSpotAsync)
            .RequireRateLimiting("create-spot")
            .WithName("CreateSpot")
            .WithSummary("Suggests a new place and enqueues AI enrichment via Transactional Outbox")
            .Produces<SpotDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPatch("/{spotId:guid}", UpdateSpotAsync)
            .WithName("UpdateSpot")
            .WithSummary("Updates spot details with optimistic concurrency check and optional photo removals")
            .Produces<SpotDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{spotId:guid}", DeleteSpotAsync)
            .WithName("DeleteSpot")
            .WithSummary("Deletes a spot and asynchronously cleans up votes, matches, and media (admin only)")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{spotId:guid}/photos", UploadPhotoAsync)
            .DisableAntiforgery()
            .WithName("UploadSpotPhoto")
            .WithSummary("Compresses an uploaded photo to WebP and stores it in IMediaStorage")
            .Produces<PhotoUploadDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{spotId:guid}/photos/from-url", ImportPhotoFromUrlAsync)
            .WithName("ImportSpotPhotoFromUrl")
            .WithSummary("Safely downloads a remote HTTPS image, compresses it to WebP, and stores it in IMediaStorage")
            .Produces<PhotoUploadDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{spotId:guid}/moderate", ModerateSpotAsync)
            .WithName("ModerateSpot")
            .WithSummary("Approves or rejects a spot (board admin only)")
            .Produces<SpotDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{spotId:guid}/retry-enrichment", RetryEnrichmentAsync)
            .WithName("RetrySpotEnrichment")
            .WithSummary("Retries failed AI enrichment for a spot")
            .Produces<SpotDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{spotId:guid}/re-enrich", ReEnrichAsync)
            .WithName("ReEnrichSpot")
            .WithSummary("Re-runs AI and external place enrichment while preserving the spot's current status (admin only)")
            .Produces<SpotDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<IResult> GetDeckAsync(
        Guid boardId,
        string? cursor,
        int? limit,
        ClaimsPrincipal principal,
        SpotService service,
        CancellationToken ct) =>
        (await service.GetDeckAsync(boardId, principal.GetTelegramId(), cursor, limit ?? 20, ct))
            .ToHttpResult();

    private static async Task<IResult> GetSpotsAsync(
        Guid boardId,
        SpotStatus? status,
        string? category,
        string? tag,
        string? q,
        string? cursor,
        int? limit,
        ClaimsPrincipal principal,
        SpotService service,
        CancellationToken ct) =>
        (await service.GetSpotsAsync(
            boardId,
            principal.GetTelegramId(),
            status,
            category,
            tag,
            q,
            cursor,
            limit ?? 20,
            ct)).ToHttpResult();

    private static async Task<IResult> CreateSpotAsync(
        Guid boardId,
        CreateSpotRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SpotService service,
        CancellationToken ct)
    {
        var acceptLanguage = httpContext.Request.Headers.AcceptLanguage.ToString();
        var result = await service.CreateAsync(boardId, principal.GetTelegramId(), request, acceptLanguage, ct);
        return result.ToHttpResult(spot => TypedResults.Accepted($"/api/boards/{boardId}/spots/{spot.Id}", spot));
    }

    private static async Task<IResult> UploadPhotoAsync(
        Guid boardId,
        Guid spotId,
        IFormFile file,
        ClaimsPrincipal principal,
        SpotService service,
        CancellationToken ct)
    {
        if (file.Length == 0 || file.Length > 10_485_760)
        {
            return Error.Validation("media.invalid_size", "File size must be between 1 byte and 10 MB.")
                .ToProblemResult();
        }

        await using var ms = new MemoryStream((int)file.Length);
        await file.CopyToAsync(ms, ct);

        return (await service.UploadPhotoAsync(
            boardId,
            spotId,
            principal.GetTelegramId(),
            ms.ToArray(),
            ct)).ToHttpResult();
    }

    private static async Task<IResult> UpdateSpotAsync(
        Guid boardId,
        Guid spotId,
        UpdateSpotRequest request,
        ClaimsPrincipal principal,
        SpotService service,
        CancellationToken ct) =>
        (await service.UpdateAsync(boardId, spotId, principal.GetTelegramId(), request, ct))
            .ToHttpResult();

    private static async Task<IResult> DeleteSpotAsync(
        Guid boardId,
        Guid spotId,
        ClaimsPrincipal principal,
        SpotService service,
        CancellationToken ct) =>
        (await service.DeleteAsync(boardId, spotId, principal.GetTelegramId(), ct))
            .ToHttpResult(_ => TypedResults.NoContent());

    private static async Task<IResult> ImportPhotoFromUrlAsync(
        Guid boardId,
        Guid spotId,
        ImportPhotoFromUrlRequest request,
        ClaimsPrincipal principal,
        SpotService service,
        CancellationToken ct) =>
        (await service.ImportPhotoFromUrlAsync(boardId, spotId, principal.GetTelegramId(), request.Url, ct))
            .ToHttpResult();

    private static async Task<IResult> ModerateSpotAsync(
        Guid boardId,
        Guid spotId,
        ModerateSpotRequest request,
        ClaimsPrincipal principal,
        SpotService service,
        CancellationToken ct) =>
        (await service.ModerateAsync(boardId, spotId, principal.GetTelegramId(), request, ct))
            .ToHttpResult();

    private static async Task<IResult> RetryEnrichmentAsync(
        Guid boardId,
        Guid spotId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SpotService service,
        CancellationToken ct)
    {
        var acceptLanguage = httpContext.Request.Headers.AcceptLanguage.ToString();
        var result = await service.RetryEnrichmentAsync(boardId, spotId, principal.GetTelegramId(), acceptLanguage, ct);
        return result.ToHttpResult(spot => TypedResults.Accepted($"/api/boards/{boardId}/spots/{spot.Id}", spot));
    }

    private static async Task<IResult> ReEnrichAsync(
        Guid boardId,
        Guid spotId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SpotService service,
        CancellationToken ct)
    {
        var acceptLanguage = httpContext.Request.Headers.AcceptLanguage.ToString();
        var result = await service.ReEnrichAsync(boardId, spotId, principal.GetTelegramId(), acceptLanguage, ct);
        return result.ToHttpResult(spot => TypedResults.Accepted($"/api/boards/{boardId}/spots/{spot.Id}", spot));
    }

    private static async Task<IResult> GetBoardFacetsAsync(
        Guid boardId,
        ClaimsPrincipal principal,
        SpotService service,
        CancellationToken ct) =>
        (await service.GetBoardFacetsAsync(boardId, principal.GetTelegramId(), ct))
            .ToHttpResult();

    private static async Task<IResult> GenerateAiDraftAsync(
        Guid boardId,
        GenerateSpotDraftRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SpotService service,
        CancellationToken ct) =>
        (await service.GenerateAiDraftAsync(
            boardId,
            principal.GetTelegramId(),
            request,
            httpContext.Request.Headers.AcceptLanguage.ToString(),
            ct)).ToHttpResult();

    private static async Task<IResult> CheckDuplicatesAsync(
        Guid boardId,
        CheckDuplicatesRequest request,
        ClaimsPrincipal principal,
        SpotService service,
        CancellationToken ct) =>
        (await service.CheckDuplicatesAsync(boardId, principal.GetTelegramId(), request, ct))
            .ToHttpResult();
}
