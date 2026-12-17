using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace SpotMatch.Enrichment.Worker;

internal sealed class MockChatClient : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var userPrompt = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        var title = ExtractTag(userPrompt, "title") ?? "SpotMatch Place";
        var category = ExtractTag(userPrompt, "board_category") ?? "places";
        var location = ExtractTag(userPrompt, "location_label");

        var searchName = string.IsNullOrWhiteSpace(location)
            ? title
            : $"{title}, {location}";

        var payload = new EnrichedSpotResult(
            $"{title} curated for your {category} board.",
            [category.ToLowerInvariant(), "spotmatch", "curated"],
            2,
            searchName,
            null,
            null,
            null,
            new Dictionary<string, string> { ["provider"] = "mock" });

        var json = JsonSerializer.Serialize(payload);
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
        {
            ModelId = "mock"
        };

        return Task.FromResult(response);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private static string? ExtractTag(string prompt, string tag)
    {
        var match = Regex.Match(prompt, $"<{tag}>(.*?)</{tag}>", RegexOptions.Singleline);
        if (!match.Success)
        {
            return null;
        }

        return System.Net.WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
    }
}
