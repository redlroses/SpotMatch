using Microsoft.EntityFrameworkCore;
using Npgsql;
using SpotMatch.Api.Modules.Boards;
using SpotMatch.Api.Modules.Spots;
using SpotMatch.Api.Modules.Users;
using SpotMatch.Api.Modules.Voting;

namespace SpotMatch.Api.Common;

/// <summary>
/// Coordinates EF Core schema migrations across modules under a PostgreSQL advisory lock.
/// </summary>
public static class DatabaseMigrator
{
    private const long MigrationAdvisoryLockId = 774_201_947;

    public static async Task MigrateWithAdvisoryLockAsync(IServiceProvider services, CancellationToken ct)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var connectionString = configuration.GetConnectionString("spotmatch")
            ?? "Host=localhost;Database=spotmatch;Username=postgres;Password=postgres";

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);

        await using (var lockCommand = connection.CreateCommand())
        {
            lockCommand.CommandText = $"SELECT pg_advisory_lock({MigrationAdvisoryLockId});";
            await lockCommand.ExecuteNonQueryAsync(ct);
        }

        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<UsersDbContext>().Database.MigrateAsync(ct);
            await scope.ServiceProvider.GetRequiredService<BoardsDbContext>().Database.MigrateAsync(ct);
            await scope.ServiceProvider.GetRequiredService<SpotsDbContext>().Database.MigrateAsync(ct);
            await scope.ServiceProvider.GetRequiredService<VotingDbContext>().Database.MigrateAsync(ct);
        }
        finally
        {
            await using var unlockCommand = connection.CreateCommand();
            unlockCommand.CommandText = $"SELECT pg_advisory_unlock({MigrationAdvisoryLockId});";
            await unlockCommand.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }
}
