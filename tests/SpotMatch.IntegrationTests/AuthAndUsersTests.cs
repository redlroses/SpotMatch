using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using SpotMatch.Api.Modules.Users;

namespace SpotMatch.IntegrationTests;

[Collection("Integration")]
public sealed class AuthAndUsersTests(IntegrationTestFixture fixture)
{
    [Fact]
    public async Task GetCurrentUser_ShouldReturn401_WhenUnauthenticated()
    {
        var client = fixture.Factory.CreateClient();

        var response = await client.GetAsync("/api/users/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AuthenticateWebApp_ShouldReturn401_WhenInitDataIsInvalid()
    {
        var client = fixture.Factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/auth/telegram-webapp",
            new TelegramWebAppAuthRequest("auth_date=1700000000&hash=deadbeef"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AuthenticateWebApp_ShouldHandleConcurrentFirstLoginsWithoutUniqueViolation()
    {
        const long telegramId = 900_001;
        var initData = BuildInitData(telegramId, "ConcurrentUser");
        var client = fixture.Factory.CreateClient();

        var tasks = Enumerable.Range(0, 6)
            .Select(_ => client.PostAsJsonAsync("/api/auth/telegram-webapp", new TelegramWebAppAuthRequest(initData)))
            .ToArray();

        var responses = await Task.WhenAll(tasks);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        var auth = await responses[0].Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        Assert.Equal(telegramId, auth.User.TelegramId);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var meResponse = await client.GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
    }

    private static string BuildInitData(long telegramId, string firstName)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var userJson = $$"""{"id":{{telegramId}},"first_name":"{{firstName}}","username":"u{{telegramId}}","language_code":"ru"}""";

        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["auth_date"] = now.ToString(),
            ["query_id"] = "AAHdF6IQAAAAAN0XohDhrOrc",
            ["user"] = userJson
        };

        var dataCheckString = string.Join('\n', fields.Select(kv => $"{kv.Key}={kv.Value}"));
        var secretKey = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes("WebAppData"),
            Encoding.UTF8.GetBytes(IntegrationTestFixture.TestBotToken));
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(secretKey, Encoding.UTF8.GetBytes(dataCheckString)));

        var query = string.Join('&', fields.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));
        return $"{query}&hash={hash}";
    }
}
