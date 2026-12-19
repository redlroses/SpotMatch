using Microsoft.Extensions.Options;
using NetVips;
using SpotMatch.Media;

namespace SpotMatch.UnitTests;

public sealed class ImageProcessorTests
{
    private readonly ImageProcessor _processor = new(Options.Create(new MediaOptions()));

    [Fact]
    public void Process_ShouldResizeStripMetadataAndEncodeValidWebp()
    {
        using var source = Image.Black(2000, 1000);
        var pngBytes = source.PngsaveBuffer();

        var processed = _processor.Process(pngBytes);

        Assert.Equal(1200, processed.Width);
        Assert.Equal(600, processed.Height);
        Assert.StartsWith("media/", processed.FullKey);
        Assert.EndsWith(".webp", processed.FullKey);
        Assert.EndsWith("_thumb.webp", processed.ThumbKey);
        Assert.True(ImageProcessor.HasSupportedMagicBytes(processed.FullBytes));
        Assert.True(ImageProcessor.HasSupportedMagicBytes(processed.ThumbBytes));

        using var thumbImg = Image.NewFromBuffer(processed.ThumbBytes);
        Assert.Equal(400, thumbImg.Width);
        Assert.Equal(200, thumbImg.Height);
    }

    [Fact]
    public void Process_ShouldThrowInvalidImageException_WhenMagicBytesAreUnsupported()
    {
        var junk = "not an image payload at all"u8.ToArray();

        Assert.Throws<InvalidImageException>(() => _processor.Process(junk));
    }

    [Fact]
    public void Process_ShouldThrowInvalidImageException_WhenPayloadIsEmpty()
    {
        Assert.Throws<InvalidImageException>(() => _processor.Process([]));
    }

    [Fact]
    public void TryExtractKey_ShouldAcceptInternalKeysAndPublicUrls_AndRejectTraversalOrForeignUrls()
    {
        var storage = new LocalFileMediaStorage(Options.Create(new MediaOptions
        {
            PublicBaseUrl = "/api/media",
            LocalRootPath = Path.GetTempPath()
        }));

        Assert.True(MediaKeyHelper.TryExtractKey(storage, "media/ab/abcdef.webp", out var key1));
        Assert.Equal("media/ab/abcdef.webp", key1);

        Assert.True(MediaKeyHelper.TryExtractKey(storage, "/api/media/media/ab/abcdef.webp", out var key2));
        Assert.Equal("media/ab/abcdef.webp", key2);

        Assert.False(MediaKeyHelper.TryExtractKey(storage, "/api/media/media/../secret.webp", out _));
        Assert.False(MediaKeyHelper.TryExtractKey(storage, "https://cdn.example.com/photo.jpg", out _));
        Assert.False(MediaKeyHelper.TryExtractKey(storage, null, out _));
    }
}
