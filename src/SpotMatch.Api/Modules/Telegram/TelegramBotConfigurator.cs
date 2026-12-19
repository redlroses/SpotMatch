using Microsoft.Extensions.Options;
using SpotMatch.Api.Common;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace SpotMatch.Api.Modules.Telegram;

/// <summary>
/// Configures Telegram bot commands, descriptions, and Mini App menu button on startup.
/// </summary>
public sealed class TelegramBotConfigurator(
    ITelegramBotClient botClient,
    IOptions<TelegramAuthOptions> options,
    ILogger<TelegramBotConfigurator> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var telegramOptions = options.Value;
        if (!telegramOptions.AutoConfigureBot ||
            string.IsNullOrWhiteSpace(telegramOptions.BotToken) ||
            botClient.BotId == 0)
        {
            return;
        }

        try
        {
            await botClient.SetMyCommands(
                [
                    new BotCommand("start", "Открыть SpotMatch"),
                    new BotCommand("help", "Как пользоваться")
                ],
                cancellationToken: stoppingToken);

            await botClient.SetMyShortDescription(
                "Совместный выбор мест с друзьями в формате свайпов",
                cancellationToken: stoppingToken);

            await botClient.SetMyDescription(
                "SpotMatch помогает компаниям и парам выбирать рестораны, бары, путешествия и активности вместе — свайпайте карточки и находите совпадения!",
                cancellationToken: stoppingToken);

            if (TelegramNotificationService.TryGetValidHttpsUri(telegramOptions.WebAppUrl, out var webAppUri))
            {
                await botClient.SetChatMenuButton(
                    menuButton: new MenuButtonWebApp
                    {
                        Text = "SpotMatch",
                        WebApp = new WebAppInfo(webAppUri.ToString())
                    },
                    cancellationToken: stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to auto-configure Telegram bot metadata on startup.");
        }
    }
}
