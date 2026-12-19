using System.ComponentModel.DataAnnotations;

namespace SpotMatch.Api.Modules.Spots;

/// <summary>
/// Payload for creating or suggesting a new place on a board.
/// </summary>
public sealed record CreateSpotRequest(
    [property: Required, StringLength(200, MinimumLength = 1)] string Title,
    [property: Required, StringLength(500, MinimumLength = 1)] string BriefDescription,
    [property: StringLength(200)] string? LocationLabel,
    [property: StringLength(64)] string? Category,
    [property: Range(1, 4)] short? PriceTier,
    [property: StringLength(2048)] string? SourceUrl,
    [property: Range(-90, 90)] double? Latitude,
    [property: Range(-180, 180)] double? Longitude,
    string[]? Tags,
    [property: StringLength(2000)] string? DetailedDescription = null,
    [property: StringLength(200)] string? SearchName = null,
    string[]? PhotoUrls = null,
    bool SkipAiEnrichment = false);

/// <summary>
/// Payload for generating an editable AI draft of a place before saving.
/// </summary>
public sealed record GenerateSpotDraftRequest(
    [property: StringLength(200)] string? Title,
    [property: StringLength(500)] string? BriefDescription,
    [property: StringLength(2048)] string? SourceUrl,
    [property: StringLength(200)] string? LocationLabel);

/// <summary>
/// AI-generated editable spot draft with compressed local media URLs.
/// </summary>
public sealed record SpotAiDraftDto(
    string Title,
    string BriefDescription,
    string? DetailedDescription,
    string? LocationLabel,
    string? Category,
    short? PriceTier,
    string[] Tags,
    string? SearchName,
    double? Latitude,
    double? Longitude,
    string[] PhotoUrls,
    string[] ThumbUrls);

/// <summary>
/// Payload for checking potential duplicates of a candidate place on a board.
/// </summary>
public sealed record CheckDuplicatesRequest(
    string Title,
    string? LocationLabel = null,
    string? SourceUrl = null,
    double? Latitude = null,
    double? Longitude = null,
    Guid? ExcludeSpotId = null,
    bool UseAi = false);

/// <summary>
/// Existing board place flagged as a possible duplicate of a candidate place.
/// </summary>
public sealed record DuplicateCandidateDto(
    Guid SpotId,
    string Title,
    string? LocationLabel,
    string? Category,
    string BriefDescription,
    string[] ThumbUrls,
    string[] PhotoUrls,
    SpotStatus Status,
    string Reason,
    double? DistanceMeters,
    double Similarity);

/// <summary>
/// Aggregated categories and popular tags currently used on a board.
/// </summary>
public sealed record BoardSpotFacetsDto(
    string[] Categories,
    string[] Tags);

/// <summary>
/// Payload for editing an existing spot with optimistic concurrency version.
/// </summary>
public sealed record UpdateSpotRequest(
    [property: Required, StringLength(200, MinimumLength = 1)] string Title,
    [property: Required, StringLength(500, MinimumLength = 1)] string BriefDescription,
    [property: StringLength(2000)] string? DetailedDescription,
    [property: StringLength(200)] string? LocationLabel,
    [property: StringLength(64)] string? Category,
    [property: Range(1, 4)] short? PriceTier,
    string[]? Tags,
    [property: StringLength(2048)] string? SourceUrl,
    [property: Range(-90, 90)] double? Latitude,
    [property: Range(-180, 180)] double? Longitude,
    [property: StringLength(200)] string? SearchName,
    uint Version,
    string[]? RemovePhotoUrls = null);

/// <summary>
/// Payload for importing a remote image URL into local compressed WebP storage.
/// </summary>
public sealed record ImportPhotoFromUrlRequest(
    [property: Required, StringLength(2048)] string Url);

/// <summary>
/// Payload for approving or rejecting a spot in moderation, optionally applying inline edits.
/// </summary>
public sealed record ModerateSpotRequest(bool Approve, UpdateSpotRequest? Edits = null);

/// <summary>
/// Public spot representation returned by deck, listing, and detail endpoints.
/// </summary>
public sealed record SpotDto(
    Guid Id,
    Guid BoardId,
    string Title,
    string? LocationLabel,
    string? Category,
    short? PriceTier,
    string BriefDescription,
    string? DetailedDescription,
    string[] Tags,
    string? SourceUrl,
    double? Latitude,
    double? Longitude,
    string? SearchName,
    string[] PhotoUrls,
    string[] ThumbUrls,
    string Metadata,
    SpotStatus Status,
    string? EnrichmentError,
    long? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint Version);

/// <summary>
/// Cursor-paginated list of spots or swipe deck cards.
/// </summary>
public sealed record PagedSpotsDto(
    IReadOnlyList<SpotDto> Items,
    string? NextCursor);

/// <summary>
/// Response returned after uploading and compressing a spot image.
/// </summary>
public sealed record PhotoUploadDto(
    string Key,
    string PhotoUrl,
    string ThumbUrl,
    int Width,
    int Height);
