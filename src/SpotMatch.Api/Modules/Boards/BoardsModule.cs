using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Boards;

/// <summary>
/// Registers the Boards module DbContext and services.
/// </summary>
public static class BoardsModule
{
    public static IServiceCollection AddBoardsModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("spotmatch")
            ?? "Host=localhost;Database=spotmatch;Username=postgres;Password=postgres";

        services.AddDbContext<BoardsDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "boards"))
                .UseSnakeCaseNamingConvention());

        services.AddScoped<BoardService>();
        services.AddScoped<IBoardReadService, BoardReadService>();

        return services;
    }
}
