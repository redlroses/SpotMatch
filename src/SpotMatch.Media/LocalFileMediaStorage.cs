using Microsoft.Extensions.Options;

namespace SpotMatch.Media;

/// <summary>
/// Local filesystem fallback implementation of IMediaStorage.
/// </summary>
public sealed class LocalFileMediaStorage(IOptions<MediaOptions> options) : IMediaStorage
{
    private readonly MediaOptions _options = options.Value;
    private readonly string _root = Path.GetFullPath(options.Value.LocalRootPath);

    public async Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        var path = ResolveSafePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        if (content.CanSeek)
        {
            content.Position = 0;
        }

        await using var file = File.Create(path);
        await content.CopyToAsync(file, ct);
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        var path = ResolveSafePath(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct)
    {
        var path = ResolveSafePath(key);
        if (!File.Exists(path))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = File.OpenRead(path);
        return Task.FromResult<Stream?>(stream);
    }

    public string GetPublicUrl(string key) =>
        $"{_options.PublicBaseUrl.TrimEnd('/')}/{key.TrimStart('/')}";

    public string GetThumbKey(string fullKey)
    {
        var dot = fullKey.LastIndexOf('.');
        return dot > 0
            ? $"{fullKey[..dot]}_thumb{fullKey[dot..]}"
            : $"{fullKey}_thumb";
    }

    private string ResolveSafePath(string key)
    {
        var normalized = key.Replace('\\', '/').TrimStart('/');
        var combined = Path.GetFullPath(Path.Combine(_root, normalized));
        if (!combined.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Invalid media key path traversal.");
        }

        return combined;
    }
}
