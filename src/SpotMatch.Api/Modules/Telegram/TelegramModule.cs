using Microsoft.Extensions.Options;
using SpotMatch.Api.Common;
using Telegram.Bot;
using Telegram.Bot.Args;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests.Abstractions;
using Telegram.Bot.Types;

namespace SpotMatch.Api.Modules.Telegram;

/// <summary>
/// Registers Telegram bot client and notification services into DI.
/// </summary>
public static class TelegramModule
{
    public static IServiceCollection AddTelegramModule(this IServiceCollection services)
    {
        services.AddHttpClient("telegram-bot");
        services.AddSingleton<ITelegramBotClient>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<TelegramAuthOptions>>().Value;
            if (!IsValidBotTokenFormat(options.BotToken))
            {
                return new NoOpTelegramBotClient();
            }

            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("telegram-bot");
            return new TelegramBotClient(options.BotToken.Trim(), httpClient);
        });

        services.AddScoped<TelegramNotificationService>();
        services.AddHostedService<TelegramBotConfigurator>();
        return services;
    }

    private static bool IsValidBotTokenFormat(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var parts = token.Trim().Split(':', 2);
        return parts.Length == 2 &&
               long.TryParse(parts[0], out var botId) &&
               botId > 0 &&
               !string.IsNullOrWhiteSpace(parts[1]);
    }

    private sealed class NoOpTelegramBotClient : ITelegramBotClient
    {
        public bool LocalBotServer => false;
        public long BotId => 0;
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(100);
        public IExceptionParser ExceptionsParser { get; set; } = new DefaultExceptionParser();

        public event AsyncEventHandler<ApiRequestEventArgs>? OnMakingApiRequest
        {
            add { }
            remove { }
        }

        public event AsyncEventHandler<ApiResponseEventArgs>? OnApiResponseReceived
        {
            add { }
            remove { }
        }

        public Task<TResponse> SendRequest<TResponse>(
            IRequest<TResponse> request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(default(TResponse)!);

        public Task<bool> TestApi(CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task DownloadFile(
            string filePath,
            Stream destination,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task DownloadFile(
            TGFile file,
            Stream destination,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
