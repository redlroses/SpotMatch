using System.ComponentModel.DataAnnotations;

namespace SpotMatch.Api.Modules.Users;

/// <summary>
/// Telegram Mini App initData authentication payload.
/// </summary>
public sealed record TelegramWebAppAuthRequest([property: Required] string InitData);

/// <summary>
/// Telegram Web Login Widget authentication payload.
/// </summary>
public sealed record TelegramWebLoginRequest(
    long Id,
    [property: Required] string FirstName,
    string? LastName,
    string? Username,
    string? PhotoUrl,
    long AuthDate,
    [property: Required] string Hash);

/// <summary>
/// Development-only authentication payload for local testing.
/// </summary>
public sealed record DevAuthRequest(
    long TelegramId,
    [property: Required] string FirstName,
    string? Username);

/// <summary>
/// Public user profile returned by authentication and profile endpoints.
/// </summary>
public sealed record UserProfileDto(
    long TelegramId,
    string? Username,
    string FirstName,
    string? LastName,
    string? PhotoUrl,
    string? LanguageCode);

/// <summary>
/// Authentication response containing a short-lived JWT and user profile.
/// </summary>
public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    UserProfileDto User);
