using System.Security.Cryptography;
using System.Text;
using SpotMatch.Api.Modules.Users;

namespace SpotMatch.UnitTests;

public sealed class TelegramAuthValidatorTests
{
    private const string BotToken = "123456:ABC-DEF1234ghIkl-zyx57W2v1u123ew11";

    [Fact]
    public void ValidateWebAppInitData_ShouldReturnUser_WhenSignatureAndTimestampAreValid()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var initData = BuildValidInitData(
            BotToken,
            authDate: now.AddMinutes(-5).ToUnixTimeSeconds(),
            userJson: """{"id":4242,"first_name":"Alice","last_name":"Smith","username":"alice","language_code":"en"}""");

        var result = TelegramAuthValidator.ValidateWebAppInitData(initData, BotToken, now);

        Assert.NotNull(result);
        Assert.Equal(4242, result.TelegramId);
        Assert.Equal("Alice", result.FirstName);
        Assert.Equal("Smith", result.LastName);
        Assert.Equal("alice", result.Username);
        Assert.Equal("en", result.LanguageCode);
    }

    [Fact]
    public void ValidateWebAppInitData_ShouldReturnNull_WhenHashIsTampered()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var initData = BuildValidInitData(
            BotToken,
            authDate: now.ToUnixTimeSeconds(),
            userJson: """{"id":4242,"first_name":"Alice"}""");

        var tampered = initData[..^1] + (initData[^1] == 'a' ? 'b' : 'a');

        var result = TelegramAuthValidator.ValidateWebAppInitData(tampered, BotToken, now);

        Assert.Null(result);
    }

    [Fact]
    public void ValidateWebAppInitData_ShouldReturnNull_WhenAuthDateIsExpired()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var initData = BuildValidInitData(
            BotToken,
            authDate: now.AddHours(-25).ToUnixTimeSeconds(),
            userJson: """{"id":4242,"first_name":"Alice"}""");

        var result = TelegramAuthValidator.ValidateWebAppInitData(initData, BotToken, now);

        Assert.Null(result);
    }

    [Fact]
    public void ValidateWebAppInitData_ShouldReturnNull_WhenAuthDateIsTooFarInFuture()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var initData = BuildValidInitData(
            BotToken,
            authDate: now.AddMinutes(10).ToUnixTimeSeconds(),
            userJson: """{"id":4242,"first_name":"Alice"}""");

        var result = TelegramAuthValidator.ValidateWebAppInitData(initData, BotToken, now);

        Assert.Null(result);
    }

    [Fact]
    public void ValidateWebLogin_ShouldReturnUser_WhenSignatureIsValid()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var authDate = now.AddMinutes(-2).ToUnixTimeSeconds();
        var dataCheckString = $"auth_date={authDate}\nfirst_name=Bob\nid=777\nusername=bob_dev";
        var secretKey = SHA256.HashData(Encoding.UTF8.GetBytes(BotToken));
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(secretKey, Encoding.UTF8.GetBytes(dataCheckString)));

        var request = new TelegramWebLoginRequest(777, "Bob", null, "bob_dev", null, authDate, hash);

        var result = TelegramAuthValidator.ValidateWebLogin(request, BotToken, now);

        Assert.NotNull(result);
        Assert.Equal(777, result.TelegramId);
        Assert.Equal("Bob", result.FirstName);
        Assert.Equal("bob_dev", result.Username);
    }

    [Fact]
    public void ValidateWebLogin_ShouldReturnNull_WhenHashIsInvalid()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var request = new TelegramWebLoginRequest(777, "Bob", null, "bob_dev", null, now.ToUnixTimeSeconds(), new string('0', 64));

        var result = TelegramAuthValidator.ValidateWebLogin(request, BotToken, now);

        Assert.Null(result);
    }

    private static string BuildValidInitData(string botToken, long authDate, string userJson)
    {
        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["auth_date"] = authDate.ToString(),
            ["query_id"] = "AAHdF6IQAAAAAN0XohDhrOrc",
            ["user"] = userJson
        };

        var dataCheckString = string.Join('\n', fields.Select(kv => $"{kv.Key}={kv.Value}"));
        var secretKey = HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(botToken));
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(secretKey, Encoding.UTF8.GetBytes(dataCheckString)));

        var query = string.Join('&', fields.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));
        return $"{query}&hash={hash}";
    }
}
