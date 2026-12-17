using Microsoft.EntityFrameworkCore;

namespace SpotMatch.Api.Modules.Users;

public sealed class UserService(UsersDbContext db, TimeProvider timeProvider)
{
    public async Task<UserProfileDto> UpsertAsync(ValidatedTelegramUser user, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO users.users (telegram_id, username, first_name, last_name, photo_url, language_code, created_at, updated_at)
            VALUES ({user.TelegramId}, {user.Username}, {user.FirstName}, {user.LastName}, {user.PhotoUrl}, {user.LanguageCode}, {now}, {now})
            ON CONFLICT (telegram_id) DO UPDATE SET
                username = EXCLUDED.username,
                first_name = EXCLUDED.first_name,
                last_name = EXCLUDED.last_name,
                photo_url = EXCLUDED.photo_url,
                language_code = COALESCE(EXCLUDED.language_code, users.users.language_code),
                updated_at = EXCLUDED.updated_at;
            """,
            ct);

        return await db.Users
            .AsNoTracking()
            .Where(x => x.TelegramId == user.TelegramId)
            .Select(x => new UserProfileDto(
                x.TelegramId,
                x.Username,
                x.FirstName,
                x.LastName,
                x.PhotoUrl,
                x.LanguageCode))
            .SingleAsync(ct);
    }

    public async Task<UserProfileDto?> GetByIdAsync(long telegramId, CancellationToken ct) =>
        await db.Users
            .AsNoTracking()
            .Where(x => x.TelegramId == telegramId)
            .Select(x => new UserProfileDto(
                x.TelegramId,
                x.Username,
                x.FirstName,
                x.LastName,
                x.PhotoUrl,
                x.LanguageCode))
            .SingleOrDefaultAsync(ct);
}
