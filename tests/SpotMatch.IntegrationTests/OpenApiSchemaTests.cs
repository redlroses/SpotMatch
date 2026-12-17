using System.Net;
using System.Text.Json;

namespace SpotMatch.IntegrationTests;

[Collection("Integration")]
public sealed class OpenApiSchemaTests(IntegrationTestFixture fixture)
{
    [Fact]
    public async Task OpenApiV1_ShouldExposeExpectedEndpointsAndOptionallyExport()
    {
        var client = fixture.Factory.CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        var paths = doc.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/auth/telegram-webapp", out _));
        Assert.True(paths.TryGetProperty("/api/boards", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/spots/deck", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/votes", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/matches", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/consensus", out _));
        Assert.True(paths.TryGetProperty("/api/telegram/webhook", out _));

        var exportPath = Environment.GetEnvironmentVariable("SPOTMATCH_EXPORT_OPENAPI_PATH");
        if (!string.IsNullOrWhiteSpace(exportPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(exportPath)!);
            await File.WriteAllTextAsync(exportPath, json);
        }
    }
}
