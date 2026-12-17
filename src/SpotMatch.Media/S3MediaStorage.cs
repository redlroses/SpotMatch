using System.Net;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Util;
using Microsoft.Extensions.Options;

namespace SpotMatch.Media;

/// <summary>
/// S3-compatible media storage implementation supporting MinIO, Cloudflare R2, and AWS S3.
/// </summary>
public sealed class S3MediaStorage : IMediaStorage, IDisposable
{
    private readonly MediaOptions _options;
    private readonly AmazonS3Client _client;
    private readonly SemaphoreSlim _bucketLock = new(1, 1);
    private volatile bool _bucketVerified;

    public S3MediaStorage(IOptions<MediaOptions> options)
    {
        _options = options.Value;
        var s3 = _options.S3;

        var config = new AmazonS3Config
        {
            ServiceURL = s3.ServiceUrl,
            ForcePathStyle = s3.ForcePathStyle,
            AuthenticationRegion = s3.Region
        };

        var credentials = new BasicAWSCredentials(s3.AccessKey, s3.SecretKey);
        _client = new AmazonS3Client(credentials, config);
    }

    public async Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        await EnsureBucketExistsAsync(ct);

        if (content.CanSeek)
        {
            content.Position = 0;
        }

        var request = new PutObjectRequest
        {
            BucketName = _options.S3.BucketName,
            Key = key,
            InputStream = content,
            ContentType = contentType,
            AutoCloseStream = false,
            Headers =
            {
                CacheControl = "public, max-age=31536000, immutable"
            }
        };

        await _client.PutObjectAsync(request, ct);
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        await EnsureBucketExistsAsync(ct);
        await _client.DeleteObjectAsync(_options.S3.BucketName, key, ct);
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken ct)
    {
        await EnsureBucketExistsAsync(ct);

        try
        {
            var response = await _client.GetObjectAsync(_options.S3.BucketName, key, ct);
            var buffer = new MemoryStream();
            await response.ResponseStream.CopyToAsync(buffer, ct);
            response.Dispose();
            buffer.Position = 0;
            return buffer;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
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

    private async Task EnsureBucketExistsAsync(CancellationToken ct)
    {
        if (_bucketVerified)
        {
            return;
        }

        await _bucketLock.WaitAsync(ct);
        try
        {
            if (_bucketVerified)
            {
                return;
            }

            if (!await AmazonS3Util.DoesS3BucketExistV2Async(_client, _options.S3.BucketName))
            {
                await _client.PutBucketAsync(new PutBucketRequest
                {
                    BucketName = _options.S3.BucketName
                }, ct);
            }

            _bucketVerified = true;
        }
        finally
        {
            _bucketLock.Release();
        }
    }

    public void Dispose()
    {
        _client.Dispose();
        _bucketLock.Dispose();
    }
}
