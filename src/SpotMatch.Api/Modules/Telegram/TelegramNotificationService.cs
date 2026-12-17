using System.Globalization;
using System.Net;
using Microsoft.Extensions.Options;
using SpotMatch.Api.Common;
using SpotMatch.Api.Modules.Boards;
using SpotMatch.Contracts.Events;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace SpotMatch.Api.Modules.Telegram;

/// <summary>
/// Sends isolated Telegram bot notifications for board matches and moderation requests.
/// </summary>
public sealed class TelegramNotificationService(
    ITelegramBotClient botClient,
    IBoardReadService boardReadService,
    ISpotReadService spotReadService,
    IOptions<TelegramAuthOptions> options,
    TimeProvider timeProvider,
    ILogger<TelegramNotificationService> logger)
{
    private readonly TelegramAuthOptions _options = options.Value;

    public async Task NotifyMatchCreatedAsync(MatchCreated match, CancellationToken ct)
    {
        if (!_options.NotificationsEnabled || string.IsNullOrWhiteSpace(_options.BotToken))
        {
            return;
        }

        var board = await boardReadService.GetBoardContextAsync(match.BoardId, ct);
        if (board is null || board.Members.Count == 0)
        {
            return;
        }

        var spot = await spotReadService.GetSpotForVotingAsync(match.BoardId, match.SpotId, ct);
        var mapUrl = BuildMapUrl(match.SpotTitle, spot?.Latitude, spot?.Longitude, spot?.SearchName);

        var rows = new List<InlineKeyboardButton[]>
        {
            new[] { InlineKeyboardButton.WithUrl("Открыть на карте", mapUrl) }
        };

        if (TryGetValidHttpsUri(_options.WebAppUrl, out var webAppUri))
        {
            rows.Add([InlineKeyboardButton.WithWebApp("Открыть SpotMatch", new WebAppInfo(webAppUri.ToString()))]);
        }

        var text = $"🔥 <b>It's a Match!</b>\n" +
                   $"Доска: <b>{WebUtility.HtmlEncode(board.Name)}</b>\n" +
                   $"Место: <b>{WebUtility.HtmlEncode(match.SpotTitle)}</b>\n" +
                   $"Голосов «Да»: <b>{match.MatchedVotesCount}</b>";

        await BroadcastAsync(board.Members.Keys, text, new InlineKeyboardMarkup(rows), ct);
    }

    public async Task NotifySpotPendingApprovalAsync(SpotPendingApproval pending, CancellationToken ct)
    {
        if (!_options.NotificationsEnabled || string.IsNullOrWhiteSpace(_options.BotToken))
        {
            return;
        }

        var board = await boardReadService.GetBoardContextAsync(pending.BoardId, ct);
        if (board is null)
        {
            return;
        }

        var adminIds = board.Members
            .Where(m => m.Value == BoardRole.Admin)
            .Select(m => m.Key)
            .ToArray();

        if (adminIds.Length == 0)
        {
            return;
        }

        ReplyMarkup? markup = TryGetValidHttpsUri(_options.WebAppUrl, out var webAppUri)
            ? new InlineKeyboardMarkup(InlineKeyboardButton.WithWebApp("Открыть модерацию", new WebAppInfo(webAppUri.ToString())))
            : null;

        var text = $"📝 <b>Новое место на модерации</b>\n" +
                   $"Доска: <b>{WebUtility.HtmlEncode(board.Name)}</b>\n" +
                   $"Место: <b>{WebUtility.HtmlEncode(pending.SpotTitle)}</b>";

        await BroadcastAsync(adminIds, text, markup, ct);
    }

    public async Task BroadcastAsync(
        IEnumerable<long> recipientIds,
        string htmlText,
        ReplyMarkup? replyMarkup,
        CancellationToken ct)
    {
        foreach (var recipientId in recipientIds)
        {
            await SendSingleWithRetryAsync(recipientId, htmlText, replyMarkup, ct);
        }
    }

    public static string BuildMapUrl(string title, double? latitude, double? longitude, string? searchName)
    {
        if (latitude is double lat && longitude is double lon)
        {
            return $"https://www.google.com/maps/search/?api=1&query={lat.ToString(CultureInfo.InvariantCulture)},{lon.ToString(CultureInfo.InvariantCulture)}";
        }

        var queryText = !string.IsNullOrWhiteSpace(searchName) ? searchName.Trim() : title.Trim();
        return $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(queryText)}";
    }

    public static bool TryGetValidHttpsUri(string? rawUrl, out Uri uri)
    {
        if (!string.IsNullOrWhiteSpace(rawUrl) &&
            Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var parsed) &&
            string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    private async Task SendSingleWithRetryAsync(
        long recipientId,
        string htmlText,
        ReplyMarkup? replyMarkup,
        CancellationToken ct)
    {
        try
        {
            await botClient.SendMessage(
                chatId: recipientId,
                text: htmlText,
                parseMode: ParseMode.Html,
                replyMarkup: replyMarkup,
                cancellationToken: ct);
        }
        catch (ApiRequestException ex) when (ex.ErrorCode == 403)
        {
            logger.LogInformation("Skipped Telegram notification for user {TelegramId} (bot blocked).", recipientId);
        }
        catch (ApiRequestException ex) when (ex.ErrorCode == 429)
        {
            var retryAfter = Math.Clamp(ex.Parameters?.RetryAfter ?? 1, 1, 30);
            logger.LogWarning("Telegram rate limit (429) for user {TelegramId}. Retrying after {Seconds}s.", recipientId, retryAfter);
            await Task.Delay(TimeSpan.FromSeconds(retryAfter), timeProvider, ct);

            try
            {
                await botClient.SendMessage(
                    chatId: recipientId,
                    text: htmlText,
                    parseMode: ParseMode.Html,
                    replyMarkup: replyMarkup,
                    cancellationToken: ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception retryEx)
            {
                logger.LogWarning(retryEx, "Failed Telegram notification retry for user {TelegramId}.", recipientId);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to deliver Telegram notification to user {TelegramId}.", recipientId);
        }
    }
}
