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
/// Broadcasts newly created matches to connected SignalR clients for the target board.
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
}
