using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SpotMatch.Api.Common;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace SpotMatch.Api.Modules.Telegram;

/// <summary>
/// Webhook endpoint validating Telegram secret headers and handling bot commands.
/// </summary>
public static class TelegramWebhookEndpoint
{
    public const string SecretTokenHeader = "X-Telegram-Bot-Api-Secret-Token";

    public static IEndpointRouteBuilder MapTelegramEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/telegram/webhook", HandleWebhookAsync)
            .AllowAnonymous()
            .WithTags("Telegram")
            .WithName("TelegramWebhook")
            .WithSummary("Receives Telegram bot updates validated via X-Telegram-Bot-Api-Secret-Token")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized);

        return app;
    }

    private static async Task<IResult> HandleWebhookAsync(
        HttpContext httpContext,
        IOptions<TelegramAuthOptions> options,
        ITelegramBotClient botClient,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var telegramOptions = options.Value;
        var providedSecret = httpContext.Request.Headers[SecretTokenHeader].FirstOrDefault();

        if (!IsValidSecretToken(telegramOptions.WebhookSecretToken, providedSecret))
        {
            return TypedResults.Unauthorized();
        }

        Update? update;
        try
        {
            update = await JsonSerializer.DeserializeAsync<Update>(
                httpContext.Request.Body,
                JsonBotAPI.Options,
                ct);
        }
        catch (JsonException)
        {
            return TypedResults.Ok();
        }

        if (update?.Message is { Text: { Length: > 0 } text, Chat.Id: var chatId } &&
            IsStartCommand(text) &&
            telegramOptions.NotificationsEnabled &&
            !string.IsNullOrWhiteSpace(telegramOptions.BotToken))
        {
            ReplyMarkup? markup = TelegramNotificationService.TryGetValidHttpsUri(telegramOptions.WebAppUrl, out var webAppUri)
                ? new InlineKeyboardMarkup(InlineKeyboardButton.WithWebApp("Открыть SpotMatch", new WebAppInfo(webAppUri.ToString())))
                : null;

            const string welcomeText =
                "<b>Добро пожаловать в SpotMatch!</b>\n" +
                "Создавайте доски с друзьями, добавляйте локации и свайпайте места вместе.";

            try
            {
                await botClient.SendMessage(
                    chatId: chatId,
                    text: welcomeText,
                    parseMode: ParseMode.Html,
                    replyMarkup: markup,
                    cancellationToken: ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                loggerFactory.CreateLogger("TelegramWebhook")
                    .LogWarning(ex, "Failed to send /start welcome message to chat {ChatId}.", chatId);
            }
        }

        return TypedResults.Ok();
    }

    public static bool IsValidSecretToken(string? expectedSecret, string? providedSecret)
    {
        if (string.IsNullOrWhiteSpace(expectedSecret) || string.IsNullOrWhiteSpace(providedSecret))
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expectedSecret.Trim());
        var actualBytes = Encoding.UTF8.GetBytes(providedSecret.Trim());

        return expectedBytes.Length == actualBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private static bool IsStartCommand(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Equals("/start", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("/start ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("/start@", StringComparison.OrdinalIgnoreCase);
    }
}
