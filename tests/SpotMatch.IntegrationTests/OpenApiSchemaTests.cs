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
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/icon", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/members/{telegramId}", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/spots/deck", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/spots/facets", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/spots/ai-draft", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/spots/check-duplicates", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/spots/{spotId}", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/spots/{spotId}/photos/from-url", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/spots/{spotId}/re-enrich", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/votes", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/votes/my", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/votes/{spotId}", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/matches", out _));
        Assert.True(paths.TryGetProperty("/api/boards/{boardId}/consensus", out _));
        Assert.True(paths.TryGetProperty("/api/telegram/webhook", out _));

        var myVotesSchemaRef = paths
            .GetProperty("/api/boards/{boardId}/votes/my")
            .GetProperty("get")
            .GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema")
            .GetProperty("items")
            .GetProperty("$ref")
            .GetString();

        Assert.Equal("#/components/schemas/MyVotedSpotDto", myVotesSchemaRef);

        var matchVotersRef = doc.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("MatchDto")
            .GetProperty("properties")
            .GetProperty("voters")
            .GetProperty("items")
            .GetProperty("$ref")
            .GetString();

        Assert.Equal("#/components/schemas/VoterDto", matchVotersRef);

        var exportPath = Environment.GetEnvironmentVariable("SPOTMATCH_EXPORT_OPENAPI_PATH");
        if (!string.IsNullOrWhiteSpace(exportPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(exportPath)!);
            await File.WriteAllTextAsync(exportPath, json);
        }
    }
}
