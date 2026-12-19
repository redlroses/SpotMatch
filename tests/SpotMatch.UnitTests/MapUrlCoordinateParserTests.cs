using SpotMatch.Media;

namespace SpotMatch.UnitTests;

public sealed class MapUrlCoordinateParserTests
{
    [Theory]
    [InlineData("https://www.google.com/maps/place/Kurasu/@34.9858,135.7588,17z/data=!3m1!4b1!4m6!3m5!1s0x0!8m2!3d34.98512!4d135.75641", 34.98512, 135.75641)]
    [InlineData("https://www.google.com/maps/@35.6598,139.7006,15z", 35.6598, 139.7006)]
    [InlineData("https://www.google.com/maps/search/?api=1&query=35.0116,135.7681", 35.0116, 135.7681)]
    [InlineData("https://yandex.ru/maps/?ll=37.6173%2C55.7558&z=15", 55.7558, 37.6173)]
    [InlineData("https://yandex.com/maps/213/moscow/?pt=37.6184,55.7512&z=16", 55.7512, 37.6184)]
    [InlineData("https://2gis.ru/moscow?m=37.6156,55.7522/16", 55.7522, 37.6156)]
    [InlineData("https://2gis.ru/ekaterinburg/geo/12345/60.6122,56.8389", 56.8389, 60.6122)]
    [InlineData("https://www.openstreetmap.org/?mlat=48.8584&mlon=2.2945#map=17/48.8584/2.2945", 48.8584, 2.2945)]
    [InlineData("https://www.openstreetmap.org/#map=16/51.5007/-0.1246", 51.5007, -0.1246)]
    [InlineData("https://maps.apple.com/?ll=40.7580,-73.9855", 40.7580, -73.9855)]
    public void TryParse_ShouldExtractCoordinatesAcrossMapProviders(
        string url,
        double expectedLat,
        double expectedLon)
    {
        var ok = MapUrlCoordinateParser.TryParse(url, out var lat, out var lon);

        Assert.True(ok);
        Assert.Equal(expectedLat, lat, precision: 5);
        Assert.Equal(expectedLon, lon, precision: 5);
    }

    [Theory]
    [InlineData("https://www.google.com/maps/search/?api=1&query=0.0,0.0")]
    [InlineData("https://example.com/place/no-coords")]
    [InlineData("ftp://maps.google.com/@35.0,135.0")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParse_ShouldRejectNullIslandAndInvalidUrls(string? url)
    {
        Assert.False(MapUrlCoordinateParser.TryParse(url, out _, out _));
    }
}
