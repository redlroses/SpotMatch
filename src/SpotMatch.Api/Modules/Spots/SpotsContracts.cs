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
    string[]? Tags);

/// <summary>
/// Payload for approving or rejecting a spot in moderation.
/// </summary>
public sealed record ModerateSpotRequest(bool Approve);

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
