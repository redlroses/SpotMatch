using SpotMatch.Media;

namespace SpotMatch.UnitTests;

public sealed class SsrfUrlValidatorTests
{
    [Theory]
    [InlineData("http://example.com/photo.jpg")]
    [InlineData("https://localhost/admin")]
    [InlineData("https://127.0.0.1/secret")]
    [InlineData("https://10.0.0.1/internal")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://192.168.1.10/router")]
    [InlineData("https://172.16.0.5/private")]
    [InlineData("not-a-url")]
    [InlineData("")]
    public async Task IsSafeExternalHttpsUrlAsync_ShouldRejectUnsafeUrls(string url)
    {
        var safe = await SsrfUrlValidator.IsSafeExternalHttpsUrlAsync(url, CancellationToken.None);
        Assert.False(safe);
    }

    [Fact]
    public async Task IsSafeExternalHttpsUrlAsync_ShouldAllowPublicHttpsIp()
    {
        var safe = await SsrfUrlValidator.IsSafeExternalHttpsUrlAsync("https://8.8.8.8/image.webp", CancellationToken.None);
        Assert.True(safe);
    }
}
