using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using NetVips;

namespace SpotMatch.Media;

/// <summary>
/// Validates, sanitizes, resizes, and compresses images into WebP full and thumbnail variants.
/// </summary>
public sealed class ImageProcessor(IOptions<MediaOptions> options)
{
    private const int MaxDimension = 10_000;
    private const long MaxPixels = 50_000_000;

    private readonly MediaOptions _options = options.Value;

    public ProcessedImage Process(ReadOnlySpan<byte> input)
    {
        if (input.IsEmpty || input.Length > _options.MaxUploadBytes)
        {
            throw new InvalidImageException("Image size must be between 1 byte and 10 MB.");
        }

        if (!HasSupportedMagicBytes(input))
        {
            throw new InvalidImageException("Unsupported image format. Allowed: JPEG, PNG, WebP, AVIF.");
        }

        var buffer = input.ToArray();
        using var header = Image.NewFromBuffer(buffer, access: Enums.Access.Sequential);

        if (header.Width <= 0 ||
            header.Height <= 0 ||
            header.Width > MaxDimension ||
            header.Height > MaxDimension ||
            (long)header.Width * header.Height > MaxPixels)
        {
            throw new InvalidImageException("Image dimensions exceed safety limits.");
        }

        using var full = Image.ThumbnailBuffer(
            buffer,
            _options.FullMaxDimension,
            height: _options.FullMaxDimension,
            size: Enums.Size.Down);

        var fullWebp = full.WebpsaveBuffer(
            q: _options.WebpQuality,
            effort: _options.WebpEffort,
            keep: Enums.ForeignKeep.None);

        using var thumb = Image.ThumbnailBuffer(
            fullWebp,
            _options.ThumbWidth,
            height: _options.ThumbWidth,
            size: Enums.Size.Down);

        var thumbWebp = thumb.WebpsaveBuffer(
            q: _options.WebpQuality,
            effort: _options.WebpEffort,
            keep: Enums.ForeignKeep.None);

        var hash = Convert.ToHexStringLower(SHA256.HashData(fullWebp));
        var fullKey = $"media/{hash[..2]}/{hash}.webp";
        var thumbKey = $"media/{hash[..2]}/{hash}_thumb.webp";

        return new ProcessedImage(fullKey, thumbKey, fullWebp, thumbWebp, full.Width, full.Height);
    }

    public static bool HasSupportedMagicBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            return false;
        }

        var isJpeg = data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;
        var isPng = data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47;
        var isWebp = data[0] == 0x52 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x46 &&
                     data[8] == 0x57 && data[9] == 0x45 && data[10] == 0x42 && data[11] == 0x50;
        var isIsoBmff = data[4] == 0x66 && data[5] == 0x74 && data[6] == 0x79 && data[7] == 0x70;

        return isJpeg || isPng || isWebp || isIsoBmff;
    }
}

public sealed record ProcessedImage(
    string FullKey,
    string ThumbKey,
    byte[] FullBytes,
    byte[] ThumbBytes,
    int Width,
    int Height);

public sealed class InvalidImageException(string message) : Exception(message);
