using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace SpotMatch.Media;

/// <summary>
/// Dependency injection registration for SpotMatch media storage and NetVips compression.
/// </summary>
public static class MediaServiceCollectionExtensions
{
    public static IServiceCollection AddSpotMatchMedia(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MediaOptions>(configuration.GetSection(MediaOptions.SectionName));
        services.AddSingleton<ImageProcessor>();

        var provider = configuration[$"{MediaOptions.SectionName}:Provider"] ?? "S3";
        if (string.Equals(provider, "Local", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IMediaStorage, LocalFileMediaStorage>();
        }
        else
        {
            services.AddSingleton<IMediaStorage, S3MediaStorage>();
        }

        return services;
    }
}
