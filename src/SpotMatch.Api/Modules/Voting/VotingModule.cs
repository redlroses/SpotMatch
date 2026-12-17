using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Voting;

/// <summary>
/// Registers the Voting module DbContext and services.
/// </summary>
public static class VotingModule
{
    public static IServiceCollection AddVotingModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("spotmatch")
            ?? "Host=localhost;Database=spotmatch;Username=postgres;Password=postgres";

        services.AddDbContext<VotingDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "voting"))
                .UseSnakeCaseNamingConvention());

        services.AddScoped<VotingService>();
        services.AddScoped<IVotingReadService, VotingReadService>();

        return services;
    }
}
