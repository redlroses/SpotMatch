using System.Globalization;

namespace SpotMatch.Api.Common;

/// <summary>
/// Resolves preferred ISO language code from Telegram profile, Accept-Language header, or English fallback.
/// </summary>
public static class PreferredLanguageResolver
{
    public const string DefaultLanguage = "en";

    public static string Resolve(string? userLanguageCode, string? acceptLanguageHeader) =>
        NormalizeTag(userLanguageCode) ?? ParseAcceptLanguage(acceptLanguageHeader) ?? DefaultLanguage;

    public static string? NormalizeTag(string? rawTag)
    {
        if (string.IsNullOrWhiteSpace(rawTag))
        {
            return null;
        }

        var trimmed = rawTag.Trim();
        var separatorIndex = trimmed.IndexOfAny(['-', '_']);
        var primary = separatorIndex > 0 ? trimmed[..separatorIndex] : trimmed;

        if (primary.Length is < 2 or > 3 || !primary.All(char.IsAsciiLetter))
        {
            return null;
        }

        return primary.ToLowerInvariant();
    }

    private static string? ParseAcceptLanguage(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return null;
        }

        var candidates = new List<(string Code, double Quality, int Index)>();
        var parts = header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        for (var i = 0; i < parts.Length; i++)
        {
            var segments = parts[i].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (segments.Length == 0 || segments[0] == "*")
            {
                continue;
            }

            var code = NormalizeTag(segments[0]);
            if (code is null)
            {
                continue;
            }

            var quality = 1.0;
            for (var s = 1; s < segments.Length; s++)
            {
                var param = segments[s];
                if (!param.StartsWith("q=", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (double.TryParse(param[2..], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedQ))
                {
                    quality = parsedQ;
                }
                else
                {
                    quality = 0.0;
                }
            }

            if (quality > 0.0)
            {
                candidates.Add((code, quality, i));
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        return candidates
            .OrderByDescending(c => c.Quality)
            .ThenBy(c => c.Index)
            .First()
            .Code;
    }
}
