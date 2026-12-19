using Microsoft.AspNetCore.SignalR;
using SpotMatch.Api.Common;
using SpotMatch.Contracts.Events;
using SpotMatch.Media;

namespace SpotMatch.Api.Modules.Voting;

/// <summary>
/// Real-time match payload pushed over SignalR to members subscribed to a board group.
/// </summary>
public sealed record MatchCreatedPushDto(
    Guid BoardId,
    Guid SpotId,
    string SpotTitle,
    int MatchedVotesCount,
    DateTimeOffset MatchedAt,
    double? Latitude,
    double? Longitude,
    string? SearchName,
    string[] PhotoUrls,
    string[] ThumbUrls);

/// <summary>
/// Real-time notification payload pushed when a match drops below the board threshold.
/// </summary>
public sealed record MatchRevokedPushDto(Guid BoardId, Guid SpotId);

/// <summary>
/// Real-time notification payload pushed when a spot is created, updated, enriched, moderated, or deleted.
/// </summary>
public sealed record SpotUpdatedPushDto(Guid BoardId, Guid SpotId, string Status, string Reason);

/// <summary>
/// Broadcasts match and spot lifecycle events to connected SignalR clients for the target board.
/// </summary>
public sealed class MatchCreatedSignalRHandler
{
    public async Task HandleAsync(
        MatchCreated message,
        IHubContext<MatchHub> hubContext,
        ISpotReadService spotReadService,
        IMediaStorage mediaStorage,
        CancellationToken ct)
    {
        var spot = await spotReadService.GetSpotForVotingAsync(message.BoardId, message.SpotId, ct);
        var photoKeys = spot?.PhotoKeys ?? [];

        var payload = new MatchCreatedPushDto(
            message.BoardId,
            message.SpotId,
            message.SpotTitle,
            message.MatchedVotesCount,
            message.MatchedAt,
            spot?.Latitude,
            spot?.Longitude,
            spot?.SearchName,
            photoKeys.Select(mediaStorage.GetPublicUrl).ToArray(),
            photoKeys.Select(k => mediaStorage.GetPublicUrl(mediaStorage.GetThumbKey(k))).ToArray());

        await hubContext.Clients
            .Group(MatchHub.BoardGroup(message.BoardId))
            .SendAsync(MatchHub.MatchCreatedEvent, payload, ct);
    }

    public Task HandleAsync(
        MatchRevoked message,
        IHubContext<MatchHub> hubContext,
        CancellationToken ct) =>
        hubContext.Clients
            .Group(MatchHub.BoardGroup(message.BoardId))
            .SendAsync(MatchHub.MatchRevokedEvent, new MatchRevokedPushDto(message.BoardId, message.SpotId), ct);

    public Task HandleAsync(
        SpotUpdated message,
        IHubContext<MatchHub> hubContext,
        CancellationToken ct) =>
        hubContext.Clients
            .Group(MatchHub.BoardGroup(message.BoardId))
            .SendAsync(
                MatchHub.SpotUpdatedEvent,
                new SpotUpdatedPushDto(message.BoardId, message.SpotId, message.Status, message.Reason),
                ct);

    public Task HandleAsync(
        SpotDeleted message,
        IHubContext<MatchHub> hubContext,
        CancellationToken ct) =>
        hubContext.Clients
            .Group(MatchHub.BoardGroup(message.BoardId))
            .SendAsync(
                MatchHub.SpotUpdatedEvent,
                new SpotUpdatedPushDto(message.BoardId, message.SpotId, "Deleted", "deleted"),
                ct);
}
