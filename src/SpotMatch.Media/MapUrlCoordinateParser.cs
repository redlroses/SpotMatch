using System.Globalization;
using System.Text.RegularExpressions;

namespace SpotMatch.Media;

/// <summary>
/// Extracts validated WGS84 coordinates from Google Maps, Yandex Maps, 2GIS, OpenStreetMap, and Apple Maps URLs.
/// </summary>
public static partial class MapUrlCoordinateParser
{
    public static bool TryParse(string? rawUrl, out double latitude, out double longitude)
    {
        latitude = 0;
        longitude = 0;

        if (string.IsNullOrWhiteSpace(rawUrl) ||
            !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        var host = uri.DnsSafeHost.ToLowerInvariant();
        var fullText = Uri.UnescapeDataString(uri.PathAndQuery + uri.Fragment);

        var pinMatch = GooglePinRegex().Match(fullText);
        if (pinMatch.Success &&
            TryParsePair(pinMatch.Groups["lat"].Value, pinMatch.Groups["lon"].Value, out latitude, out longitude))
        {
            return true;
        }

        var atMatch = AtCoordsRegex().Match(fullText);
        if (atMatch.Success &&
            TryParsePair(atMatch.Groups["lat"].Value, atMatch.Groups["lon"].Value, out latitude, out longitude))
        {
            return true;
        }

        if (host.Contains("yandex.", StringComparison.Ordinal))
        {
            var yandexMatch = YandexLonLatRegex().Match(fullText);
            if (yandexMatch.Success &&
                TryParsePair(yandexMatch.Groups["lat"].Value, yandexMatch.Groups["lon"].Value, out latitude, out longitude))
            {
                return true;
            }
        }

        if (host.Contains("2gis.", StringComparison.Ordinal))
        {
            var twoGisQueryMatch = TwoGisQueryRegex().Match(fullText);
            if (twoGisQueryMatch.Success &&
                TryParsePair(twoGisQueryMatch.Groups["lat"].Value, twoGisQueryMatch.Groups["lon"].Value, out latitude, out longitude))
            {
                return true;
            }

            var twoGisPathMatch = TwoGisPathRegex().Match(fullText);
            if (twoGisPathMatch.Success &&
                TryParsePair(twoGisPathMatch.Groups["lat"].Value, twoGisPathMatch.Groups["lon"].Value, out latitude, out longitude))
            {
                return true;
            }
        }

        if (host.Contains("openstreetmap.org", StringComparison.Ordinal))
        {
            var mlatMatch = OsmMlatRegex().Match(fullText);
            var mlonMatch = OsmMlonRegex().Match(fullText);
            if (mlatMatch.Success && mlonMatch.Success &&
                TryParsePair(mlatMatch.Groups["lat"].Value, mlonMatch.Groups["lon"].Value, out latitude, out longitude))
            {
                return true;
            }

            var hashMatch = OsmHashRegex().Match(fullText);
            if (hashMatch.Success &&
                TryParsePair(hashMatch.Groups["lat"].Value, hashMatch.Groups["lon"].Value, out latitude, out longitude))
            {
                return true;
            }
        }

        if (!host.Contains("yandex.", StringComparison.Ordinal) &&
            !host.Contains("2gis.", StringComparison.Ordinal))
        {
            var genericMatch = GenericLatLonQueryRegex().Match(fullText);
            if (genericMatch.Success &&
                TryParsePair(genericMatch.Groups["lat"].Value, genericMatch.Groups["lon"].Value, out latitude, out longitude))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParsePair(string rawLat, string rawLon, out double latitude, out double longitude)
    {
        latitude = 0;
        longitude = 0;

        if (!double.TryParse(rawLat, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(rawLon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
        {
            return false;
        }

        if (!double.IsFinite(lat) ||
            !double.IsFinite(lon) ||
            lat is < -90.0 or > 90.0 ||
            lon is < -180.0 or > 180.0)
        {
            return false;
        }

        if (Math.Abs(lat) < 0.0001 && Math.Abs(lon) < 0.0001)
        {
            return false;
        }

        latitude = lat;
        longitude = lon;
        return true;
    }

    [GeneratedRegex(@"!3d(?<lat>-?\d+\.\d+)!4d(?<lon>-?\d+\.\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex GooglePinRegex();

    [GeneratedRegex(@"@(?<lat>-?\d+\.\d+),(?<lon>-?\d+\.\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex AtCoordsRegex();

    [GeneratedRegex(@"(?:ll|pt|whatshere\[point\])=(?<lon>-?\d+\.\d+),(?<lat>-?\d+\.\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex YandexLonLatRegex();

    [GeneratedRegex(@"[?&]m=(?<lon>-?\d+\.\d+),(?<lat>-?\d+\.\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TwoGisQueryRegex();

    [GeneratedRegex(@"/(?<lon>-?\d+\.\d+),(?<lat>-?\d+\.\d+)(?:[/?#]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex TwoGisPathRegex();

    [GeneratedRegex(@"[?&]mlat=(?<lat>-?\d+\.\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OsmMlatRegex();

    [GeneratedRegex(@"[?&]mlon=(?<lon>-?\d+\.\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OsmMlonRegex();

    [GeneratedRegex(@"#map=\d+/(?<lat>-?\d+\.\d+)/(?<lon>-?\d+\.\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OsmHashRegex();

    [GeneratedRegex(@"[?&](?:q|query|ll|coordinate)=(?<lat>-?\d+\.\d+),(?<lon>-?\d+\.\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GenericLatLonQueryRegex();
}
