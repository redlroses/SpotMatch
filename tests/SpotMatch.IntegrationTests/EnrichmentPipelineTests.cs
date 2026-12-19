using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SpotMatch.Api.Modules.Boards;
using SpotMatch.Api.Modules.Spots;
using SpotMatch.Api.Modules.Users;
using SpotMatch.Contracts.Events;
using SpotMatch.Enrichment.Worker;
using Wolverine;

namespace SpotMatch.IntegrationTests;

public sealed class StubChatClient : IChatClient
{
    public ConcurrentDictionary<string, Func<int, ChatResponse>> Behaviors { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, int> AttemptsByTitle { get; } = new(StringComparer.Ordinal);

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var prompt = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        var title = ExtractTitle(prompt);
        var attempt = AttemptsByTitle.AddOrUpdate(title, 1, (_, prev) => prev + 1);

        if (Behaviors.TryGetValue(title, out var behavior))
        {
            return Task.FromResult(behavior(attempt));
        }

        var defaultPayload = new EnrichedSpotResult(
            $"Enriched summary for {title}",
            ["curated", "verified"],
            2,
            title,
            35.6812,
            139.7671,
            null,
            new Dictionary<string, string> { ["source"] = "stub" });

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(defaultPayload))));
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

    private static string ExtractTitle(string prompt)
    {
        var match = Regex.Match(prompt, "<title>(.*?)</title>", RegexOptions.Singleline);
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value).Trim() : "Unknown";
    }
}

[Collection("Integration")]
public sealed class EnrichmentPipelineTests(IntegrationTestFixture fixture) : IAsyncLifetime
{
    private readonly StubChatClient _stubChatClient = new();
    private WebApplicationFactory<Program> _apiFactory = null!;
    private IHost _workerHost = null!;

    public async Task InitializeAsync()
    {
        _apiFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureLogging(logging => logging.ClearProviders());
                builder.UseSetting("ConnectionStrings:spotmatch", fixture.PostgresConnectionString);
                builder.UseSetting("ConnectionStrings:redis", fixture.RedisConnectionString);
                builder.UseSetting("ConnectionStrings:rabbitmq", fixture.RabbitMqConnectionString);
                builder.UseSetting("Media:Provider", "S3");
                builder.UseSetting("Media:PublicBaseUrl", "/api/media");
                builder.UseSetting("Media:S3:ServiceUrl", fixture.MinioEndpoint);
                builder.UseSetting("Media:S3:AccessKey", fixture.MinioAccessKey);
                builder.UseSetting("Media:S3:SecretKey", fixture.MinioSecretKey);
                builder.UseSetting("Media:S3:BucketName", "spotmatch-test-media");
                builder.UseSetting("Jwt:SigningKey", IntegrationTestFixture.TestSigningKey);
                builder.UseSetting("Telegram:BotToken", IntegrationTestFixture.TestBotToken);
            });

        using var _ = _apiFactory.CreateClient();

        var workerBuilder = Host.CreateApplicationBuilder();
        workerBuilder.Logging.ClearProviders();
        workerBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:rabbitmq"] = fixture.RabbitMqConnectionString,
            ["Media:Provider"] = "S3",
            ["Media:PublicBaseUrl"] = "/api/media",
            ["Media:S3:ServiceUrl"] = fixture.MinioEndpoint,
            ["Media:S3:AccessKey"] = fixture.MinioAccessKey,
            ["Media:S3:SecretKey"] = fixture.MinioSecretKey,
            ["Media:S3:BucketName"] = "spotmatch-test-media",
            ["AI:Provider"] = "Mock",
            ["AI:WarmupOnStartup"] = "false",
            ["AI:MaxParallelMessages"] = "2",
            ["AI:RetryDelaySeconds:0"] = "1",
            ["AI:RetryDelaySeconds:1"] = "1",
            ["AI:RetryDelaySeconds:2"] = "0",
            ["Places:Enabled"] = "false"
        });

        EnrichmentWorkerHost.Configure(workerBuilder, services =>
        {
            services.RemoveAll<IChatClient>();
            services.AddSingleton<IChatClient>(_stubChatClient);
        });

        _workerHost = workerBuilder.Build();
        await _workerHost.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_workerHost is not null)
        {
            await _workerHost.StopAsync();
            _workerHost.Dispose();
        }

        if (_apiFactory is not null)
        {
            foreach (var hostedService in _apiFactory.Services.GetServices<IHostedService>().Reverse())
            {
                await hostedService.StopAsync(CancellationToken.None);
            }

            await _apiFactory.DisposeAsync();
        }
    }

    [Fact]
    public async Task CreateSpot_ShouldEnrichViaRabbitMqAndTransitionToApproved()
    {
        var admin = await CreateAuthenticatedClientAsync(400_001, "PipelineAdmin");
        var board = await CreateBoardAsync(admin, "RabbitMQ Food", requireApproval: false);

        const string title = "Afuri Ramen Ebisu";
        _stubChatClient.Behaviors[title] = _ =>
        {
            var result = new EnrichedSpotResult(
                "Yuzu shio ramen favorite in Tokyo.",
                ["  #Ramen  ", "YUZU", "tokyo"],
                2,
                "AFURI Ebisu, Tokyo",
                35.6471,
                139.7101,
                null,
                new Dictionary<string, string> { ["cuisine"] = "ramen" });

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(result)));
        };

        var createResponse = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(title, "Famous yuzu ramen", "Ebisu", "Food", null, null, null, null, null));

        Assert.Equal(HttpStatusCode.Accepted, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<SpotDto>();
        Assert.Equal(SpotStatus.PendingEnrichment, created!.Status);

        var enriched = await WaitForSpotStateAsync(
            admin,
            board.Id,
            created.Id,
            s => s.Status == SpotStatus.Approved);

        Assert.Equal("Yuzu shio ramen favorite in Tokyo.", enriched.DetailedDescription);
        Assert.Equal("AFURI Ebisu, Tokyo", enriched.SearchName);
        Assert.Equal((short)2, enriched.PriceTier);
        Assert.Equal(35.6471, enriched.Latitude);
        Assert.Equal(139.7101, enriched.Longitude);
        Assert.Contains("ramen", enriched.Tags);
        Assert.Contains("yuzu", enriched.Tags);
        using var metadataDoc = JsonDocument.Parse(enriched.Metadata);
        Assert.Equal("ramen", metadataDoc.RootElement.GetProperty("cuisine").GetString());
        Assert.Null(enriched.EnrichmentError);
    }

    [Fact]
    public async Task CreateSpot_WithRequireApprovalAndNearbyDuplicate_ShouldSetPendingApprovalAndFlagDuplicate()
    {
        var admin = await CreateAuthenticatedClientAsync(400_002, "ModerationAdmin");
        var board = await CreateBoardAsync(admin, "Moderated Board", requireApproval: true);

        const string firstTitle = "Blue Bottle Kiyosumi";
        _stubChatClient.Behaviors[firstTitle] = _ =>
        {
            var result = new EnrichedSpotResult("First cafe", ["coffee"], 2, firstTitle, 35.6805, 139.8005, null, null);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(result)));
        };

        var firstResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(firstTitle, "Roastery", "Tokyo", "Cafe", null, null, null, null, null));
        var firstSpot = await firstResp.Content.ReadFromJsonAsync<SpotDto>();

        await WaitForSpotStateAsync(admin, board.Id, firstSpot!.Id, s => s.Status == SpotStatus.PendingApproval);
        await admin.PostAsJsonAsync($"/api/boards/{board.Id}/spots/{firstSpot.Id}/moderate", new ModerateSpotRequest(true));

        const string duplicateTitle = "Cafe Near Blue Bottle";
        _stubChatClient.Behaviors[duplicateTitle] = _ =>
        {
            var result = new EnrichedSpotResult("Second cafe nearby", ["coffee"], 2, duplicateTitle, 35.6806, 139.8006, null, null);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(result)));
        };

        var secondResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(duplicateTitle, "Another cafe", "Tokyo", "Cafe", null, null, null, null, null));
        var secondSpot = await secondResp.Content.ReadFromJsonAsync<SpotDto>();

        var enrichedSecond = await WaitForSpotStateAsync(
            admin,
            board.Id,
            secondSpot!.Id,
            s => s.Status == SpotStatus.PendingApproval);

        using var metadataDoc = JsonDocument.Parse(enrichedSecond.Metadata);
        Assert.Equal(
            firstSpot.Id.ToString(),
            metadataDoc.RootElement.GetProperty("possibleDuplicateOfSpotId").GetString());
    }

    [Fact]
    public async Task PermanentLlmFailure_ShouldPublishEnrichmentFailedAndAllowRetry()
    {
        var admin = await CreateAuthenticatedClientAsync(400_003, "RetryAdmin");
        var board = await CreateBoardAsync(admin, "Retry Board", requireApproval: false);

        const string title = "Poison Json Cafe";
        _stubChatClient.Behaviors[title] = _ =>
            new ChatResponse(new ChatMessage(ChatRole.Assistant, "INVALID_NON_JSON_OUTPUT"));

        var createResponse = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(title, "Needs retry", "Osaka", "Food", null, null, null, null, null));
        var created = await createResponse.Content.ReadFromJsonAsync<SpotDto>();

        var failed = await WaitForSpotStateAsync(
            admin,
            board.Id,
            created!.Id,
            s => !string.IsNullOrWhiteSpace(s.EnrichmentError));

        Assert.Equal(SpotStatus.PendingEnrichment, failed.Status);
        Assert.Equal(1, _stubChatClient.AttemptsByTitle[title]);

        _stubChatClient.Behaviors[title] = _ =>
        {
            var recovered = new EnrichedSpotResult("Recovered spot info", ["osaka"], 1, title, 34.6937, 135.5023, null, null);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(recovered)));
        };

        var retryResponse = await admin.PostAsync($"/api/boards/{board.Id}/spots/{created.Id}/retry-enrichment", null);
        Assert.Equal(HttpStatusCode.Accepted, retryResponse.StatusCode);

        var recoveredSpot = await WaitForSpotStateAsync(
            admin,
            board.Id,
            created.Id,
            s => s.Status == SpotStatus.Approved);

        Assert.Null(recoveredSpot.EnrichmentError);
        Assert.Equal("Recovered spot info", recoveredSpot.DetailedDescription);
    }

    [Fact]
    public async Task TransientLlmFailure_ShouldRetryAndSucceedOnSecondAttempt()
    {
        var admin = await CreateAuthenticatedClientAsync(400_004, "TransientAdmin");
        var board = await CreateBoardAsync(admin, "Transient Retry Board", requireApproval: false);

        const string title = "Flaky Endpoint Shrine";
        _stubChatClient.Behaviors[title] = attempt =>
        {
            if (attempt == 1)
            {
                throw new HttpRequestException("Simulated temporary 503 outage");
            }

            var recovered = new EnrichedSpotResult("Retried and enriched!", ["shrine"], 1, title, 35.0, 135.7, null, null);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(recovered)));
        };

        var createResponse = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(title, "Historic shrine", "Kyoto", "Travel", null, null, null, null, null));
        var created = await createResponse.Content.ReadFromJsonAsync<SpotDto>();

        var enriched = await WaitForSpotStateAsync(
            admin,
            board.Id,
            created!.Id,
            s => s.Status == SpotStatus.Approved,
            TimeSpan.FromSeconds(15));

        Assert.True(_stubChatClient.AttemptsByTitle[title] >= 2);
        Assert.Equal("Retried and enriched!", enriched.DetailedDescription);
        Assert.Null(enriched.EnrichmentError);
    }

    [Fact]
    public async Task TransientLlmFailure_WhenRetriesExhausted_ShouldPublishEnrichmentFailed()
    {
        var admin = await CreateAuthenticatedClientAsync(400_007, "ExhaustedAdmin");
        var board = await CreateBoardAsync(admin, "Exhausted Retry Board", requireApproval: false);

        const string title = "Permanently Unavailable Shrine";
        _stubChatClient.Behaviors[title] = _ => throw new HttpRequestException("Persistent 503 outage");

        var createResponse = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(title, "Test persistent 503", "Kyoto", "Travel", null, null, null, null, null));
        var created = await createResponse.Content.ReadFromJsonAsync<SpotDto>();

        var failed = await WaitForSpotStateAsync(
            admin,
            board.Id,
            created!.Id,
            s => !string.IsNullOrWhiteSpace(s.EnrichmentError),
            TimeSpan.FromSeconds(15));

        Assert.Equal(SpotStatus.PendingEnrichment, failed.Status);
        Assert.Equal(3, _stubChatClient.AttemptsByTitle[title]);
        Assert.Contains("503", failed.EnrichmentError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DuplicateOrLateSpotEnriched_ShouldBeIgnoredIdempotently()
    {
        var admin = await CreateAuthenticatedClientAsync(400_005, "IdempotentAdmin");
        var board = await CreateBoardAsync(admin, "Idempotent Board", requireApproval: false);

        const string title = "Idempotent Izakaya";
        _stubChatClient.Behaviors[title] = _ =>
        {
            var initial = new EnrichedSpotResult("Initial description", ["izakaya"], 2, title, 35.69, 139.70, null, null);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(initial)));
        };

        var createResponse = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(title, "Cozy izakaya", "Shinjuku", "Food", null, null, null, null, null));
        var created = await createResponse.Content.ReadFromJsonAsync<SpotDto>();

        var approved = await WaitForSpotStateAsync(
            admin,
            board.Id,
            created!.Id,
            s => s.Status == SpotStatus.Approved);

        using (var scope = _apiFactory.Services.CreateScope())
        {
            var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            await bus.InvokeAsync(new SpotEnriched(
                created.Id,
                "SHOULD NEVER OVERWRITE",
                ["hacked"],
                4,
                "OVERWRITE",
                10.0,
                10.0,
                [],
                "{}"));
        }

        var page = await admin.GetFromJsonAsync<PagedSpotsDto>($"/api/boards/{board.Id}/spots?limit=10");
        var current = Assert.Single(page!.Items, s => s.Id == created.Id);
        Assert.Equal(approved.DetailedDescription, current.DetailedDescription);
        Assert.Equal(SpotStatus.Approved, current.Status);
        Assert.DoesNotContain("hacked", current.Tags);
    }

    [Fact]
    public async Task CreateSpot_WithJavascriptSourceUrl_ShouldReturn400()
    {
        var admin = await CreateAuthenticatedClientAsync(400_006, "ValidationAdmin");
        var board = await CreateBoardAsync(admin, "Validation Board", requireApproval: false);

        var response = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest("Bad URL Spot", "Test", null, "Food", null, "javascript:alert(1)", null, null, null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ReEnrichApprovedSpot_ShouldPreserveApprovedStatusAndUpdateEnrichedFields()
    {
        var admin = await CreateAuthenticatedClientAsync(400_008, "ReEnrichAdmin");
        var board = await CreateBoardAsync(admin, "ReEnrich Board", requireApproval: false);

        const string title = "ReEnrich Ramen";
        _stubChatClient.Behaviors[title] = attempt =>
        {
            var desc = attempt == 1 ? "First enrichment summary" : "Updated second enrichment summary";
            var tags = attempt == 1 ? new[] { "ramen" } : new[] { "ramen", "upgraded" };
            var payload = new EnrichedSpotResult(desc, tags, 2, title, 35.65, 139.70, null, null);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(payload)));
        };

        var createResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(title, "Great noodles", "Tokyo", "Food", null, null, null, null, null));
        var created = (await createResp.Content.ReadFromJsonAsync<SpotDto>())!;

        var approved = await WaitForSpotStateAsync(admin, board.Id, created.Id, s => s.Status == SpotStatus.Approved);
        Assert.Equal("First enrichment summary", approved.DetailedDescription);

        var reEnrichResp = await admin.PostAsync($"/api/boards/{board.Id}/spots/{created.Id}/re-enrich", null);
        Assert.Equal(HttpStatusCode.Accepted, reEnrichResp.StatusCode);

        var updated = await WaitForSpotStateAsync(
            admin,
            board.Id,
            created.Id,
            s => s.DetailedDescription == "Updated second enrichment summary");

        Assert.Equal(SpotStatus.Approved, updated.Status);
        Assert.Contains("upgraded", updated.Tags);
    }

    [Fact]
    public async Task CreateSpot_WithMapSourceUrl_ShouldAutoPopulateCoordinates()
    {
        var admin = await CreateAuthenticatedClientAsync(400_009, "MapCoordsAdmin");
        var board = await CreateBoardAsync(admin, "Map Coords Board", requireApproval: false);

        const string mapUrl = "https://yandex.ru/maps/?ll=37.6173%2C55.7558&z=15";
        var createResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest("Red Square Cafe", "Historic view", "Moscow", "Cafe", null, mapUrl, null, null, null));
        Assert.Equal(HttpStatusCode.Accepted, createResp.StatusCode);

        var created = (await createResp.Content.ReadFromJsonAsync<SpotDto>())!;
        Assert.NotNull(created.Latitude);
        Assert.NotNull(created.Longitude);
        Assert.Equal(55.7558, created.Latitude!.Value, precision: 4);
        Assert.Equal(37.6173, created.Longitude!.Value, precision: 4);
    }

    [Fact]
    public async Task GenerateAiDraft_ShouldReturnDraftViaRabbitMqRpcAndAllowDirectSaveWithoutDoubleLlmRun()
    {
        var admin = await CreateAuthenticatedClientAsync(400_010, "DraftAdmin");
        var board = await CreateBoardAsync(admin, "AI Draft Board", requireApproval: false);

        const string title = "Weekenders Coffee Roasters";
        _stubChatClient.Behaviors[title] = _ =>
        {
            var draft = new DraftSpotAiOutput(
                title,
                "Hidden courtyard specialty coffee.",
                "Minimalist roastery tucked behind a parking lot in Kyoto.",
                "Nakagyo, Kyoto",
                "Cafe",
                2,
                ["coffee", "kyoto", "courtyard"],
                "Weekenders Coffee Tominokoji",
                35.0079,
                135.7642,
                null,
                new Dictionary<string, string> { ["vibe"] = "calm" });

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(draft)));
        };

        var draftResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots/ai-draft",
            new GenerateSpotDraftRequest(title, null, null, "Kyoto"));
        Assert.Equal(HttpStatusCode.OK, draftResp.StatusCode);
        var draftDto = (await draftResp.Content.ReadFromJsonAsync<SpotAiDraftDto>())!;
        Assert.Equal(title, draftDto.Title);
        Assert.Equal("Nakagyo, Kyoto", draftDto.LocationLabel);
        Assert.Equal((short)2, draftDto.PriceTier);
        Assert.Equal(35.0079, draftDto.Latitude);
        Assert.Equal(1, _stubChatClient.AttemptsByTitle[title]);

        var saveResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(
                draftDto.Title,
                draftDto.BriefDescription,
                draftDto.LocationLabel,
                draftDto.Category,
                draftDto.PriceTier,
                null,
                draftDto.Latitude,
                draftDto.Longitude,
                draftDto.Tags,
                DetailedDescription: draftDto.DetailedDescription,
                SearchName: draftDto.SearchName,
                PhotoUrls: draftDto.PhotoUrls,
                SkipAiEnrichment: true));
        Assert.Equal(HttpStatusCode.Accepted, saveResp.StatusCode);
        var saved = (await saveResp.Content.ReadFromJsonAsync<SpotDto>())!;
        Assert.Equal(SpotStatus.Approved, saved.Status);

        await Task.Delay(300);
        Assert.Equal(1, _stubChatClient.AttemptsByTitle[title]);
    }

    [Fact]
    public async Task CheckDuplicates_WithUseAi_ShouldMergeSemanticDuplicatesFromWorker()
    {
        var admin = await CreateAuthenticatedClientAsync(400_011, "AiDupAdmin");
        var board = await CreateBoardAsync(admin, "AI Dup Board", requireApproval: false);

        var existingResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest(
                "Golden Pavilion",
                "Famous zen temple",
                "Kyoto",
                "Temple",
                1,
                null,
                null,
                null,
                ["temple"],
                SkipAiEnrichment: true));
        var existing = (await existingResp.Content.ReadFromJsonAsync<SpotDto>())!;

        const string queryTitle = "Kinkaku-ji Temple";
        _stubChatClient.Behaviors[queryTitle] = _ =>
        {
            var payload = new SemanticDuplicateAiOutput([existing.Id.ToString(), Guid.NewGuid().ToString()]);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(payload)));
        };

        var checkResp = await admin.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots/check-duplicates",
            new CheckDuplicatesRequest(queryTitle, "Kyoto", UseAi: true));
        Assert.Equal(HttpStatusCode.OK, checkResp.StatusCode);
        var candidates = (await checkResp.Content.ReadFromJsonAsync<IReadOnlyList<DuplicateCandidateDto>>())!;
        var match = Assert.Single(candidates);
        Assert.Equal(existing.Id, match.SpotId);
        Assert.Equal("ai_semantic", match.Reason);
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(long telegramId, string firstName)
    {
        var client = _apiFactory.CreateClient();
        var authResp = await client.PostAsJsonAsync(
            "/api/auth/dev",
            new DevAuthRequest(telegramId, firstName, firstName.ToLowerInvariant()));
        authResp.EnsureSuccessStatusCode();
        var auth = await authResp.Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    private static async Task<BoardDetailDto> CreateBoardAsync(HttpClient client, string name, bool requireApproval)
    {
        var response = await client.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest(name, null, "Food", MatchRule.Majority, null, null, requireApproval));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<BoardDetailDto>())!;
    }

    private async Task<SpotDto> WaitForSpotStateAsync(
        HttpClient client,
        Guid boardId,
        Guid spotId,
        Func<SpotDto, bool> predicate,
        TimeSpan? timeout = null)
    {
        var deadline = DateTimeOffset.UtcNow.Add(timeout ?? TimeSpan.FromSeconds(10));
        SpotDto? latest = null;

        while (DateTimeOffset.UtcNow < deadline)
        {
            var page = await client.GetFromJsonAsync<PagedSpotsDto>($"/api/boards/{boardId}/spots?limit=20");
            latest = page?.Items.FirstOrDefault(s => s.Id == spotId);
            if (latest is not null && predicate(latest))
            {
                return latest;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"Timed out waiting for spot {spotId} state transition. Last status: {latest?.Status}, error: {latest?.EnrichmentError}, attempts: {_stubChatClient.AttemptsByTitle.GetValueOrDefault(latest?.Title ?? string.Empty)}");
        return latest!;
    }
}
