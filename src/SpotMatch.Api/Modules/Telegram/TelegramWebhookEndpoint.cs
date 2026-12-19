using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SpotMatch.Api.Common;
using SpotMatch.Api.Modules.Users;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace SpotMatch.Api.Modules.Telegram;

/// <summary>
/// Webhook endpoint validating Telegram secret headers and handling bot commands and callbacks.
/// </summary>
public static class TelegramWebhookEndpoint
{
    public const string SecretTokenHeader = "X-Telegram-Bot-Api-Secret-Token";
    public const string HelpCallbackData = "help_info";

    private const string HelpText =
        "<b>Как работает SpotMatch</b>\n\n" +
        "1. Создайте доску для еды, свиданий, путешествия или любых мест.\n" +
        "2. Поделитесь ссылкой-приглашением с друзьями или партнёром.\n" +
        "3. Предлагайте места — AI дополнит описание, теги и координаты.\n" +
        "4. Свайпайте карточки (Да / Может быть / Нет) в режиме Double-Blind.\n" +
        "5. Когда правило мэтча выполнено, вы получите мгновенное уведомление!";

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
        UserService userService,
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

        var logger = loggerFactory.CreateLogger("TelegramWebhook");
        var canSend = telegramOptions.NotificationsEnabled && !string.IsNullOrWhiteSpace(telegramOptions.BotToken);

        if (update?.CallbackQuery is { Data: HelpCallbackData } callback)
        {
            await UpsertTelegramUserAsync(callback.From, userService, logger, ct);
            if (canSend)
            {
                await TryAnswerCallbackAsync(botClient, callback.Id, logger, ct);
                if (callback.Message?.Chat.Id is long callbackChatId)
                {
                    var markup = BuildOpenAppMarkup(telegramOptions.WebAppUrl, null, "Открыть SpotMatch");
                    await TrySendHtmlAsync(botClient, callbackChatId, HelpText, markup, logger, ct);
                }
            }

            return TypedResults.Ok();
        }

        if (update?.Message is { Text: { Length: > 0 } text, Chat.Id: var chatId } message)
        {
            if (IsStartCommand(text))
            {
                await UpsertTelegramUserAsync(message.From, userService, logger, ct);
                if (canSend)
                {
                    var hasJoinCode = TryExtractJoinCode(text, out var joinCode);
                    var buttonLabel = hasJoinCode ? "Присоединиться к доске" : "Открыть SpotMatch";
                    var rows = new List<InlineKeyboardButton[]>();

                    if (TelegramNotificationService.TryGetValidHttpsUri(telegramOptions.WebAppUrl, out var baseUri))
                    {
                        var targetUri = BuildWebAppUri(baseUri, hasJoinCode ? joinCode : null);
                        rows.Add([InlineKeyboardButton.WithWebApp(buttonLabel, new WebAppInfo(targetUri.ToString()))]);
                    }

                    rows.Add([InlineKeyboardButton.WithCallbackData("Как пользоваться", HelpCallbackData)]);

                    var welcomeText = hasJoinCode
                        ? $"<b>Приглашение в доску SpotMatch</b>\nНажмите кнопку ниже, чтобы присоединиться по коду <code>{joinCode}</code>."
                        : "<b>Добро пожаловать в SpotMatch!</b>\nСоздавайте доски с друзьями, добавляйте локации и свайпайте места вместе.";

                    await TrySendHtmlAsync(botClient, chatId, welcomeText, new InlineKeyboardMarkup(rows), logger, ct);
                }
            }
            else if (IsHelpCommand(text))
            {
                await UpsertTelegramUserAsync(message.From, userService, logger, ct);
                if (canSend)
                {
                    var markup = BuildOpenAppMarkup(telegramOptions.WebAppUrl, null, "Открыть SpotMatch");
                    await TrySendHtmlAsync(botClient, chatId, HelpText, markup, logger, ct);
                }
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

    public static bool TryExtractJoinCode(string text, out string code)
    {
        code = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        var payload = parts[1].Trim();
        if (!payload.StartsWith("join_", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rawCode = payload["join_".Length..];
        if (rawCode.Length is < 4 or > 16 || !rawCode.All(char.IsAsciiLetterOrDigit))
        {
            return false;
        }

        code = rawCode.ToUpperInvariant();
        return true;
    }

    public static Uri BuildWebAppUri(Uri baseUri, string? joinCode)
    {
        if (string.IsNullOrWhiteSpace(joinCode))
        {
            return baseUri;
        }

        var builder = new UriBuilder(baseUri);
        var encoded = $"join={Uri.EscapeDataString(joinCode.Trim().ToUpperInvariant())}";
        builder.Query = string.IsNullOrWhiteSpace(builder.Query)
            ? encoded
            : $"{builder.Query.TrimStart('?')}&{encoded}";
        return builder.Uri;
    }

    private static ReplyMarkup? BuildOpenAppMarkup(string? webAppUrl, string? joinCode, string label) =>
        TelegramNotificationService.TryGetValidHttpsUri(webAppUrl, out var baseUri)
            ? new InlineKeyboardMarkup(
                InlineKeyboardButton.WithWebApp(label, new WebAppInfo(BuildWebAppUri(baseUri, joinCode).ToString())))
            : null;

    private static async Task UpsertTelegramUserAsync(
        global::Telegram.Bot.Types.User? from,
        UserService userService,
        ILogger logger,
        CancellationToken ct)
    {
        if (from is not { Id: > 0, FirstName.Length: > 0 })
        {
            return;
        }

        try
        {
            await userService.UpsertAsync(
                new ValidatedTelegramUser(
                    from.Id,
                    from.Username,
                    from.FirstName,
                    from.LastName,
                    null,
                    from.LanguageCode),
                ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to upsert Telegram user {TelegramId} from webhook.", from.Id);
        }
    }

    private static async Task TryAnswerCallbackAsync(
        ITelegramBotClient botClient,
        string callbackQueryId,
        ILogger logger,
        CancellationToken ct)
    {
        try
        {
            await botClient.AnswerCallbackQuery(callbackQueryId, cancellationToken: ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to answer callback query {CallbackId}.", callbackQueryId);
        }
    }

    private static async Task TrySendHtmlAsync(
        ITelegramBotClient botClient,
        long chatId,
        string htmlText,
        ReplyMarkup? markup,
        ILogger logger,
        CancellationToken ct)
    {
        try
        {
            await botClient.SendMessage(
                chatId: chatId,
                text: htmlText,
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
            logger.LogWarning(ex, "Failed to send Telegram webhook reply to chat {ChatId}.", chatId);
        }
    }

    private static bool IsStartCommand(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Equals("/start", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("/start ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("/start@", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHelpCommand(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Equals("/help", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("/help ", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("/help@", StringComparison.OrdinalIgnoreCase);
    }
}
