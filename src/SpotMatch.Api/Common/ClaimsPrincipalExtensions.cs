using System.Security.Claims;

namespace SpotMatch.Api.Common;

public static class ClaimsPrincipalExtensions
{
    public static long GetTelegramId(this ClaimsPrincipal principal)
    {
        var raw = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("sub");

        return long.TryParse(raw, out var id)
            ? id
            : throw new UnauthorizedAccessException("Missing valid Telegram ID claim.");
    }
}
