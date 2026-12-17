namespace SpotMatch.Media;

/// <summary>
/// Configuration options for media storage and NetVips image compression.
/// </summary>
public sealed class MediaOptions
{
    public const string SectionName = "Media";

    public string Provider { get; set; } = "S3";
    public string PublicBaseUrl { get; set; } = "/api/media";
    public string LocalRootPath { get; set; } = "App_Data/media";
    public long MaxUploadBytes { get; set; } = 10_485_760;
    public int FullMaxDimension { get; set; } = 1200;
    public int ThumbWidth { get; set; } = 400;
    public int WebpQuality { get; set; } = 84;
    public int WebpEffort { get; set; } = 6;
    public S3MediaOptions S3 { get; set; } = new();
}

/// <summary>
/// S3-compatible object storage connection options (MinIO, Cloudflare R2, AWS S3).
/// </summary>
public sealed class S3MediaOptions
{
    public string ServiceUrl { get; set; } = "http://localhost:9000";
    public string BucketName { get; set; } = "spotmatch-media";
    public string AccessKey { get; set; } = "minioadmin";
    public string SecretKey { get; set; } = "minioadmin";
    public string Region { get; set; } = "us-east-1";
    public bool ForcePathStyle { get; set; } = true;
}
