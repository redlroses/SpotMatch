using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Users;

/// <summary>
/// HTTP endpoints for Telegram authentication and user profile retrieval.
/// </summary>
public static class UsersEndpoints
{
    public static IEndpointRouteBuilder MapUsersEndpoints(this IEndpointRouteBuilder app, bool isDevelopment)
    {
        var authGroup = app.MapGroup("/api/auth").WithTags("Auth");

        authGroup.MapPost("/telegram-webapp", AuthenticateWebAppAsync)
            .WithName("AuthenticateTelegramWebApp")
            .WithSummary("Authenticates a Telegram Mini App user via initData HMAC-SHA256")
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        authGroup.MapPost("/telegram-login", AuthenticateWebLoginAsync)
            .WithName("AuthenticateTelegramWebLogin")
            .WithSummary("Authenticates a browser user via Telegram Login Widget")
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        if (isDevelopment)
        {
            authGroup.MapPost("/dev", AuthenticateDevAsync)
                .WithName("AuthenticateDev")
                .WithSummary("Development-only authentication bypass")
                .Produces<AuthResponse>();
        }

        var usersGroup = app.MapGroup("/api/users").WithTags("Users").RequireAuthorization();

        usersGroup.MapGet("/me", GetCurrentUserAsync)
            .WithName("GetCurrentUser")
            .WithSummary("Returns the authenticated user's profile")
            .Produces<UserProfileDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> AuthenticateWebAppAsync(
        TelegramWebAppAuthRequest request,
        UserService userService,
        JwtTokenService jwtService,
        IOptions<TelegramAuthOptions> telegramOptions,
        IOptions<JwtOptions> jwtOptions,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        var validated = TelegramAuthValidator.ValidateWebAppInitData(
            request.InitData,
            telegramOptions.Value.BotToken,
            timeProvider.GetUtcNow());

        if (validated is null)
        {
            return Error.Unauthorized("auth.invalid_init_data", "Invalid or expired Telegram initData.")
                .ToProblemResult();
        }

        var profile = await userService.UpsertAsync(validated, ct);
        var (token, expiresAt) = jwtService.CreateToken(
            profile,
            TimeSpan.FromMinutes(jwtOptions.Value.WebAppLifetimeMinutes));

        return TypedResults.Ok(new AuthResponse(token, expiresAt, profile));
    }

    private static async Task<IResult> AuthenticateWebLoginAsync(
        TelegramWebLoginRequest request,
        UserService userService,
        JwtTokenService jwtService,
        IOptions<TelegramAuthOptions> telegramOptions,
        IOptions<JwtOptions> jwtOptions,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        var validated = TelegramAuthValidator.ValidateWebLogin(
            request,
            telegramOptions.Value.BotToken,
            timeProvider.GetUtcNow());

        if (validated is null)
        {
            return Error.Unauthorized("auth.invalid_web_login", "Invalid or expired Telegram login payload.")
                .ToProblemResult();
        }

        var profile = await userService.UpsertAsync(validated, ct);
        var (token, expiresAt) = jwtService.CreateToken(
            profile,
            TimeSpan.FromMinutes(jwtOptions.Value.WebLoginLifetimeMinutes));

        return TypedResults.Ok(new AuthResponse(token, expiresAt, profile));
    }

    private static async Task<Ok<AuthResponse>> AuthenticateDevAsync(
        DevAuthRequest request,
        UserService userService,
        JwtTokenService jwtService,
        IOptions<JwtOptions> jwtOptions,
        CancellationToken ct)
    {
        var profile = await userService.UpsertAsync(
            new ValidatedTelegramUser(
                request.TelegramId,
                request.Username,
                request.FirstName,
                null,
                null,
                "en"),
            ct);

        var (token, expiresAt) = jwtService.CreateToken(
            profile,
            TimeSpan.FromMinutes(jwtOptions.Value.WebLoginLifetimeMinutes));

        return TypedResults.Ok(new AuthResponse(token, expiresAt, profile));
    }

    private static async Task<IResult> GetCurrentUserAsync(
        ClaimsPrincipal principal,
        UserService userService,
        CancellationToken ct)
    {
        var telegramId = principal.GetTelegramId();
        var profile = await userService.GetByIdAsync(telegramId, ct);

        return profile is not null
            ? TypedResults.Ok(profile)
            : Error.NotFound("users.not_found", "User profile not found.").ToProblemResult();
    }
}
