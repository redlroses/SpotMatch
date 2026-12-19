using Microsoft.EntityFrameworkCore;
using SpotMatch.Contracts.Events;
using SpotMatch.Media;

namespace SpotMatch.Api.Modules.Spots;

/// <summary>
/// Handles asynchronous deletion cleanup for spots and their compressed media objects.
/// </summary>
public sealed class SpotCleanupHandler
{
    public async Task HandleAsync(
        SpotDeleted message,
        SpotsDbContext db,
        IMediaStorage mediaStorage,
        ILogger<SpotCleanupHandler> logger,
        CancellationToken ct)
    {
        await DeleteUnreferencedKeysAsync(message.PhotoKeys, db, mediaStorage, logger, ct);
    }

    public async Task HandleAsync(
        BoardDeleted message,
        SpotsDbContext db,
        IMediaStorage mediaStorage,
        ILogger<SpotCleanupHandler> logger,
        CancellationToken ct)
    {
        var spotPhotoLists = await db.Spots
            .AsNoTracking()
            .Where(s => s.BoardId == message.BoardId)
            .Select(s => s.PhotoKeys)
            .ToListAsync(ct);

        await db.Spots
            .Where(s => s.BoardId == message.BoardId)
            .ExecuteDeleteAsync(ct);

        var distinctKeys = spotPhotoLists
            .SelectMany(keys => keys)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        await DeleteUnreferencedKeysAsync(distinctKeys, db, mediaStorage, logger, ct);

        if (!string.IsNullOrWhiteSpace(message.IconKey))
        {
            await TryDeletePairAsync(message.IconKey, mediaStorage, logger, ct);
        }
    }

    private static async Task DeleteUnreferencedKeysAsync(
        IReadOnlyCollection<string> keys,
        SpotsDbContext db,
        IMediaStorage mediaStorage,
        ILogger<SpotCleanupHandler> logger,
        CancellationToken ct)
    {
        foreach (var key in keys.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal))
        {
            var stillReferenced = await db.Spots
                .AsNoTracking()
                .AnyAsync(s => s.PhotoKeys.Contains(key), ct);

            if (stillReferenced)
            {
                continue;
            }

            await TryDeletePairAsync(key, mediaStorage, logger, ct);
        }
    }

    private static async Task TryDeletePairAsync(
        string key,
        IMediaStorage mediaStorage,
        ILogger<SpotCleanupHandler> logger,
        CancellationToken ct)
    {
        try
        {
            await mediaStorage.DeleteAsync(key, ct);
            await mediaStorage.DeleteAsync(mediaStorage.GetThumbKey(key), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to delete media object {Key} during cleanup.", key);
        }
    }
}
