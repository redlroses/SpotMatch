using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Spots;

/// <summary>
/// Registers the Spots module DbContext and services.
/// </summary>
public static class SpotsModule
{
    public static IServiceCollection AddSpotsModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("spotmatch")
            ?? "Host=localhost;Database=spotmatch;Username=postgres;Password=postgres";

        services.AddDbContext<SpotsDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "spots"))
                .UseSnakeCaseNamingConvention());

        services.AddScoped<SpotService>();
        services.AddScoped<ISpotReadService, SpotReadService>();

        return services;
    }
}
