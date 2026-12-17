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
/// Detects potential duplicate places using geo proximity and normalized title similarity.
/// </summary>
public static class DuplicateSpotDetector
{
    private const double DuplicateDistanceThresholdMeters = 100.0;
    private const double TitleJaccardThreshold = 0.75;
    private const double TitleLevenshteinThreshold = 0.85;

    public static Guid? FindPossibleDuplicate(
        SpotDuplicateCandidate target,
        IEnumerable<SpotDuplicateCandidate> existingSpots)
    {
        var normalizedTargetTitle = NormalizeTitle(target.Title);
        var targetTokens = Tokenize(normalizedTargetTitle);

        foreach (var candidate in existingSpots)
        {
            if (candidate.SpotId == target.SpotId)
            {
                continue;
            }

            if (target.Latitude is not null &&
                target.Longitude is not null &&
                candidate.Latitude is not null &&
                candidate.Longitude is not null)
            {
                var distance = CalculateDistanceMeters(
                    target.Latitude.Value,
                    target.Longitude.Value,
                    candidate.Latitude.Value,
                    candidate.Longitude.Value);

                if (distance < DuplicateDistanceThresholdMeters)
                {
                    return candidate.SpotId;
                }
            }

            var normalizedCandidateTitle = NormalizeTitle(candidate.Title);
            if (normalizedTargetTitle.Length == 0 || normalizedCandidateTitle.Length == 0)
            {
                continue;
            }

            if (string.Equals(normalizedTargetTitle, normalizedCandidateTitle, StringComparison.Ordinal))
            {
                return candidate.SpotId;
            }

            var candidateTokens = Tokenize(normalizedCandidateTitle);
            if (targetTokens.Count >= 2 &&
                candidateTokens.Count >= 2 &&
                CalculateJaccard(targetTokens, candidateTokens) >= TitleJaccardThreshold)
            {
                return candidate.SpotId;
            }

            if (CalculateNormalizedLevenshtein(normalizedTargetTitle, normalizedCandidateTitle) >= TitleLevenshteinThreshold)
            {
                return candidate.SpotId;
            }
        }

        return null;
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
