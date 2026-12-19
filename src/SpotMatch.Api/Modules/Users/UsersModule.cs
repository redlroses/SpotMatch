using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Users;

/// <summary>
/// Registers the Users module DbContext and services.
/// </summary>
public static class UsersModule
{
    public static IServiceCollection AddUsersModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("spotmatch")
            ?? "Host=localhost;Database=spotmatch;Username=postgres;Password=postgres";

        services.AddDbContext<UsersDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "users"))
                .UseSnakeCaseNamingConvention());

        services.AddScoped<UserService>();
        services.AddScoped<IUserReadService, UserReadService>();
        services.AddSingleton<JwtTokenService>();

        return services;
    }
}
