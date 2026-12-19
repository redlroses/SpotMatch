using System.ComponentModel.DataAnnotations;

namespace SpotMatch.Api.Modules.Boards;

/// <summary>
/// Payload for creating a new collaborative board.
/// </summary>
public sealed record CreateBoardRequest(
    [property: Required, StringLength(120, MinimumLength = 1)] string Name,
    [property: StringLength(500)] string? Description,
    [property: StringLength(64)] string? Category,
    MatchRule MatchRule = MatchRule.Unanimous,
    int? MinMatchCount = null,
    DateTimeOffset? ExpiresAt = null,
    bool RequireApproval = false,
    string? IconUrl = null);

/// <summary>
/// Payload for updating board settings with optimistic concurrency version.
/// </summary>
public sealed record UpdateBoardRequest(
    [property: Required, StringLength(120, MinimumLength = 1)] string Name,
    [property: StringLength(500)] string? Description,
    [property: StringLength(64)] string? Category,
    MatchRule MatchRule,
    int? MinMatchCount,
    DateTimeOffset? ExpiresAt,
    bool RequireApproval,
    string? IconUrl,
    bool IsArchived,
    uint Version);

/// <summary>
/// Payload for joining a board via invite code.
/// </summary>
public sealed record JoinBoardRequest(
    [property: Required, StringLength(16, MinimumLength = 4)] string InviteCode);

/// <summary>
/// Payload for changing a board member's role.
/// </summary>
public sealed record UpdateMemberRoleRequest(BoardRole Role);

/// <summary>
/// Summary view of a board for list endpoints.
/// </summary>
public sealed record BoardSummaryDto(
    Guid Id,
    string Name,
    string Category,
    MatchRule MatchRule,
    DateTimeOffset? ExpiresAt,
    bool IsArchived,
    BoardRole Role,
    int MemberCount,
    string? IconUrl);

/// <summary>
/// Detailed view of a board including members and concurrency version.
/// </summary>
public sealed record BoardDetailDto(
    Guid Id,
    string Name,
    string? Description,
    string Category,
    MatchRule MatchRule,
    int? MinMatchCount,
    DateTimeOffset? ExpiresAt,
    string InviteCode,
    bool RequireApproval,
    string? IconUrl,
    bool IsArchived,
    long? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint Version,
    IReadOnlyList<BoardMemberDto> Members);

/// <summary>
/// Member entry inside a board detail response.
/// </summary>
public sealed record BoardMemberDto(
    long TelegramId,
    BoardRole Role,
    DateTimeOffset JoinedAt,
    string FirstName = "",
    string? Username = null,
    string? PhotoUrl = null);

/// <summary>
/// Response containing a newly rotated invite code.
/// </summary>
public sealed record RotateInviteCodeResponse(string InviteCode, uint Version);

/// <summary>
/// Response returned after uploading and compressing a board icon image.
/// </summary>
public sealed record BoardIconUploadDto(string IconUrl, uint Version);
