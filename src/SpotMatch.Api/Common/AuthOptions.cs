namespace SpotMatch.Api.Common;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "SpotMatch";
    public string Audience { get; set; } = "SpotMatch.Clients";
    public string SigningKey { get; set; } = string.Empty;
    public int WebAppLifetimeMinutes { get; set; } = 60;
    public int WebLoginLifetimeMinutes { get; set; } = 1440;
}

public sealed class TelegramAuthOptions
{
    public const string SectionName = "Telegram";

    public string BotToken { get; set; } = string.Empty;
    public string WebhookSecretToken { get; set; } = string.Empty;
    public string WebAppUrl { get; set; } = string.Empty;
    public bool NotificationsEnabled { get; set; } = true;
    public bool AutoConfigureBot { get; set; } = false;
}
