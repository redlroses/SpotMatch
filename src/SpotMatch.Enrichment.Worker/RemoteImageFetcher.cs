using Microsoft.Extensions.Options;
using SpotMatch.Media;

namespace SpotMatch.Enrichment.Worker;

/// <summary>
/// Downloads remote candidate images safely with SSRF checks and compresses them into WebP media storage.
/// </summary>
public sealed class RemoteImageFetcher(
    IHttpClientFactory httpClientFactory,
    ImageProcessor imageProcessor,
    IMediaStorage mediaStorage,
    IOptions<MediaOptions> mediaOptions,
    ILogger<RemoteImageFetcher> logger)
{
    public const string HttpClientName = "remote-image-fetcher";

    public async Task<string?> TryFetchAndStoreAsync(string? rawUrl, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        if (!await SsrfUrlValidator.IsSafeExternalHttpsUrlAsync(rawUrl, ct))
        {
            logger.LogWarning("Rejected candidate image URL by SSRF validator: {Url}", rawUrl);
            return null;
        }

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, rawUrl.Trim());
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Remote image fetch returned status {StatusCode} for {Url}", response.StatusCode, rawUrl);
                return null;
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is null || !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogDebug("Skipped non-image content type {MediaType} for {Url}", mediaType, rawUrl);
                return null;
            }

            var maxBytes = mediaOptions.Value.MaxUploadBytes;
            if (response.Content.Headers.ContentLength is long contentLength && contentLength > maxBytes)
            {
                logger.LogWarning("Rejected remote image exceeding max size ({ContentLength} bytes) for {Url}", contentLength, rawUrl);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            await using var memory = new MemoryStream();
            var buffer = new byte[16 * 1024];
            var totalRead = 0;

            while (true)
            {
                var bytesRead = await stream.ReadAsync(buffer, ct);
                if (bytesRead == 0)
                {
                    break;
                }

                totalRead += bytesRead;
                if (totalRead > maxBytes)
                {
                    logger.LogWarning("Aborted remote image download exceeding {MaxBytes} bytes for {Url}", maxBytes, rawUrl);
                    return null;
                }

                memory.Write(buffer, 0, bytesRead);
            }

            var processed = imageProcessor.Process(memory.ToArray());

            await using var fullStream = new MemoryStream(processed.FullBytes, writable: false);
            await using var thumbStream = new MemoryStream(processed.ThumbBytes, writable: false);

            await mediaStorage.UploadAsync(processed.FullKey, fullStream, "image/webp", ct);
            await mediaStorage.UploadAsync(processed.ThumbKey, thumbStream, "image/webp", ct);

            return processed.FullKey;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (InvalidImageException ex)
        {
            logger.LogWarning(ex, "Remote file failed image validation for {Url}", rawUrl);
            return null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to fetch remote image {Url}", rawUrl);
            return null;
        }
    }
}
