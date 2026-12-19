namespace SpotMatch.Media;

/// <summary>
/// Provider-agnostic media storage contract for compressed place images.
/// </summary>
public interface IMediaStorage
{
    Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct);
    string GetPublicUrl(string key);
    string GetThumbKey(string fullKey);
}

/// <summary>
/// Extracts validated storage keys from internal media keys or public media URLs.
/// </summary>
public static class MediaKeyHelper
{
    public static bool TryExtractKey(IMediaStorage storage, string? publicUrlOrKey, out string key)
    {
        key = string.Empty;
        if (string.IsNullOrWhiteSpace(publicUrlOrKey))
        {
            return false;
        }

        var trimmed = publicUrlOrKey.Trim();
        if (trimmed.StartsWith("media/", StringComparison.Ordinal) &&
            !trimmed.Contains("..", StringComparison.Ordinal))
        {
            key = trimmed;
            return true;
        }

        var prefix = storage.GetPublicUrl("media/");
        if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var candidate = $"media/{trimmed[prefix.Length..]}";
        if (candidate.Length <= "media/".Length || candidate.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        key = candidate;
        return true;
    }
}
