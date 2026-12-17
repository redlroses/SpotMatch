using SpotMatch.Contracts.Events;

namespace SpotMatch.Api.Modules.Telegram;

/// <summary>
/// Wolverine event handler forwarding match and moderation events to Telegram subscribers.
/// </summary>
public sealed class TelegramNotificationHandlers
{
    public Task HandleAsync(
        MatchCreated message,
        TelegramNotificationService service,
        CancellationToken ct) =>
        service.NotifyMatchCreatedAsync(message, ct);

    public Task HandleAsync(
        SpotPendingApproval message,
        TelegramNotificationService service,
        CancellationToken ct) =>
        service.NotifySpotPendingApprovalAsync(message, ct);
}
