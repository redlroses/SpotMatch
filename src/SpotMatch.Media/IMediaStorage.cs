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
