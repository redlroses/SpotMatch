using System.Text;

namespace SpotMatch.Api.Modules.Spots;

/// <summary>
/// Minimal projection used to detect duplicate places within the same board.
/// </summary>
public sealed record SpotDuplicateCandidate(
    Guid SpotId,
    string Title,
    double? Latitude,
    double? Longitude);

/// <summary>
/// Describes a detected potential duplicate place along with distance or title similarity details.
/// </summary>
public sealed record DuplicateMatch(
    Guid SpotId,
    string Title,
    string Reason,
    double? DistanceMeters,
    double Similarity);

/// <summary>
/// Detects potential duplicate places using geo proximity, Cyrillic transliteration, and title similarity.
/// </summary>
public static class DuplicateSpotDetector
{
    private const double DefaultDuplicateDistanceMeters = 150.0;
    private const double LegacyDuplicateDistanceMeters = 100.0;
    private const double TitleJaccardThreshold = 0.70;
    private const double TitleLevenshteinThreshold = 0.80;

    private static readonly Dictionary<char, string> CyrillicMap = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d",
        ['е'] = "e", ['ё'] = "yo", ['ж'] = "zh", ['з'] = "z", ['и'] = "i",
        ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n",
        ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t",
        ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch",
        ['ш'] = "sh", ['щ'] = "shch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "",
        ['э'] = "e", ['ю'] = "yu", ['я'] = "ya", ['є'] = "ye", ['і'] = "i",
        ['ї'] = "yi", ['ґ'] = "g"
    };

    public static Guid? FindPossibleDuplicate(
        SpotDuplicateCandidate target,
        IEnumerable<SpotDuplicateCandidate> existingSpots) =>
        FindMatches(target, existingSpots, LegacyDuplicateDistanceMeters).FirstOrDefault()?.SpotId;

    public static IReadOnlyList<DuplicateMatch> FindMatches(
        SpotDuplicateCandidate target,
        IEnumerable<SpotDuplicateCandidate> existingSpots,
        double geoThresholdMeters = DefaultDuplicateDistanceMeters)
    {
        var normalizedTarget = NormalizeTitle(target.Title);
        var translitTarget = NormalizeTitle(TransliterateCyrillic(target.Title));
        var matches = new List<DuplicateMatch>();

        foreach (var candidate in existingSpots)
        {
            if (candidate.SpotId == target.SpotId)
            {
                continue;
            }

            double? distance = null;
            if (target.Latitude is not null &&
                target.Longitude is not null &&
                candidate.Latitude is not null &&
                candidate.Longitude is not null)
            {
                distance = CalculateDistanceMeters(
                    target.Latitude.Value,
                    target.Longitude.Value,
                    candidate.Latitude.Value,
                    candidate.Longitude.Value);
            }

            var normalizedCandidate = NormalizeTitle(candidate.Title);
            var translitCandidate = NormalizeTitle(TransliterateCyrillic(candidate.Title));

            var similarity = Math.Max(
                ComputeBestSimilarity(normalizedTarget, normalizedCandidate),
                ComputeBestSimilarity(translitTarget, translitCandidate));

            if (distance is not null && distance < geoThresholdMeters)
            {
                matches.Add(new DuplicateMatch(
                    candidate.SpotId,
                    candidate.Title,
                    "nearby_coordinates",
                    Math.Round(distance.Value, 1),
                    Math.Round(similarity, 3)));
                continue;
            }

            if (similarity >= TitleLevenshteinThreshold ||
                IsTokenMatch(normalizedTarget, normalizedCandidate) ||
                IsTokenMatch(translitTarget, translitCandidate) ||
                IsSubstringMatch(normalizedTarget, normalizedCandidate) ||
                IsSubstringMatch(translitTarget, translitCandidate))
            {
                matches.Add(new DuplicateMatch(
                    candidate.SpotId,
                    candidate.Title,
                    "similar_title",
                    distance is not null ? Math.Round(distance.Value, 1) : null,
                    Math.Round(Math.Max(similarity, 0.8), 3)));
            }
        }

        return matches
            .OrderBy(m => m.Reason == "nearby_coordinates" ? 0 : 1)
            .ThenBy(m => m.DistanceMeters ?? double.MaxValue)
            .ThenByDescending(m => m.Similarity)
            .ToList();
    }

    public static string TransliterateCyrillic(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length + 8);
        foreach (var ch in input.ToLowerInvariant())
        {
            if (CyrillicMap.TryGetValue(ch, out var mapped))
            {
                sb.Append(mapped);
            }
            else
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    public static double CalculateDistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double earthRadiusMeters = 6_371_000.0;
        var lat1Rad = DegreesToRadians(lat1);
        var lat2Rad = DegreesToRadians(lat2);
        var deltaLatRad = DegreesToRadians(lat2 - lat1);
        var deltaLonRad = DegreesToRadians(lon2 - lon1);

        var a = Math.Sin(deltaLatRad / 2) * Math.Sin(deltaLatRad / 2) +
                Math.Cos(lat1Rad) * Math.Cos(lat2Rad) *
                Math.Sin(deltaLonRad / 2) * Math.Sin(deltaLonRad / 2);

        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return earthRadiusMeters * c;
    }

    private static double ComputeBestSimilarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0)
        {
            return 0.0;
        }

        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return 1.0;
        }

        return CalculateNormalizedLevenshtein(a, b);
    }

    private static bool IsTokenMatch(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0)
        {
            return false;
        }

        var tokensA = Tokenize(a);
        var tokensB = Tokenize(b);
        return tokensA.Count >= 2 &&
               tokensB.Count >= 2 &&
               CalculateJaccard(tokensA, tokensB) >= TitleJaccardThreshold;
    }

    private static bool IsSubstringMatch(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0)
        {
            return false;
        }

        var shorter = a.Length <= b.Length ? a : b;
        var longer = a.Length <= b.Length ? b : a;
        return shorter.Length >= 5 &&
               (double)shorter.Length / longer.Length >= 0.55 &&
               longer.Contains(shorter, StringComparison.Ordinal);
    }

    private static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180.0);

    private static string NormalizeTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(title.Length);
        var previousWasSpace = true;

        foreach (var ch in title.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
                previousWasSpace = false;
            }
            else if (!previousWasSpace)
            {
                sb.Append(' ');
                previousWasSpace = true;
            }
        }

        return sb.ToString().Trim();
    }

    private static HashSet<string> Tokenize(string normalized) =>
        normalized.Length == 0
            ? []
            : normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    private static double CalculateJaccard(HashSet<string> left, HashSet<string> right)
    {
        var intersection = 0;
        foreach (var token in left)
        {
            if (right.Contains(token))
            {
                intersection++;
            }
        }

        var union = left.Count + right.Count - intersection;
        return union == 0 ? 0.0 : (double)intersection / union;
    }

    private static double CalculateNormalizedLevenshtein(string a, string b)
    {
        var maxLength = Math.Max(a.Length, b.Length);
        if (maxLength == 0)
        {
            return 1.0;
        }

        var distance = ComputeLevenshteinDistance(a, b);
        return 1.0 - (double)distance / maxLength;
    }

    private static int ComputeLevenshteinDistance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];

        for (var j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(
                    Math.Min(curr[j - 1] + 1, prev[j] + 1),
                    prev[j - 1] + cost);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[b.Length];
    }
}
