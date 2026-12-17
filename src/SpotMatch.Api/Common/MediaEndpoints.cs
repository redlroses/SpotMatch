using SpotMatch.Media;

namespace SpotMatch.Api.Common;

/// <summary>
/// Serves compressed WebP media objects from IMediaStorage with immutable cache headers.
/// </summary>
public static class MediaEndpoints
{
    public static IEndpointRouteBuilder MapMediaEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/media/{**key}", GetMediaAsync)
            .AllowAnonymous()
            .WithTags("Media")
            .WithName("GetMedia")
            .WithSummary("Serves compressed WebP images by storage key")
            .Produces(StatusCodes.Status200OK, contentType: "image/webp")
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> GetMediaAsync(
        string key,
        IMediaStorage storage,
        HttpContext context,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key) ||
            key.Contains("..", StringComparison.Ordinal) ||
            !key.StartsWith("media/", StringComparison.Ordinal))
        {
            return Error.Validation("media.invalid_key", "Invalid media key.").ToProblemResult();
        }

        var stream = await storage.OpenReadAsync(key, ct);
        if (stream is null)
        {
            return TypedResults.NotFound();
        }

        context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return TypedResults.Stream(stream, "image/webp");
    }
}
