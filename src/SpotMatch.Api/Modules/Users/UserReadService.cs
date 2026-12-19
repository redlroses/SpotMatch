using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Users;

public sealed class UserReadService(UsersDbContext db) : IUserReadService
{
    public async Task<IReadOnlyDictionary<long, UserSummary>> GetUsersByIdsAsync(
        IReadOnlyCollection<long> telegramIds,
        CancellationToken ct)
    {
        if (telegramIds.Count == 0)
        {
            return new Dictionary<long, UserSummary>();
        }

        return await db.Users
            .AsNoTracking()
            .Where(u => telegramIds.Contains(u.TelegramId))
            .Select(u => new UserSummary(
                u.TelegramId,
                u.Username,
                u.FirstName,
                u.LastName,
                u.PhotoUrl,
                u.LanguageCode))
            .ToDictionaryAsync(u => u.TelegramId, ct);
    }
}
