using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SpotMatch.Api.Modules.Users;
using SpotMatch.Contracts.Events;
using Testcontainers.Minio;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;
using Wolverine;

namespace SpotMatch.IntegrationTests;

public sealed class TestEventCollector
{
    public ConcurrentBag<SpotEnrichmentRequested> EnrichmentRequests { get; } = [];
    public ConcurrentBag<MatchCreated> MatchesCreated { get; } = [];
    public ConcurrentBag<MatchRevoked> MatchesRevoked { get; } = [];
    public ConcurrentBag<SpotDeleted> SpotsDeleted { get; } = [];
    public ConcurrentBag<BoardDeleted> BoardsDeleted { get; } = [];
    public ConcurrentBag<BoardMemberRemoved> BoardMembersRemoved { get; } = [];

    public static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan? timeout = null)
    {
        var deadline = DateTimeOffset.UtcNow.Add(timeout ?? TimeSpan.FromSeconds(5));
        while (!predicate() && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        Assert.True(predicate(), "Timed out waiting for Wolverine event.");
    }

    public static async Task WaitUntilAsync(Func<Task<bool>> predicate, TimeSpan? timeout = null)
    {
        var deadline = DateTimeOffset.UtcNow.Add(timeout ?? TimeSpan.FromSeconds(5));
        while (!await predicate() && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        Assert.True(await predicate(), "Timed out waiting for asynchronous state.");
    }
}

public static class IntegrationTestEventHandler
{
    public static void Handle(SpotEnrichmentRequested message, TestEventCollector collector) =>
        collector.EnrichmentRequests.Add(message);

    public static void Handle(MatchCreated message, TestEventCollector collector) =>
        collector.MatchesCreated.Add(message);

    public static void Handle(MatchRevoked message, TestEventCollector collector) =>
        collector.MatchesRevoked.Add(message);

    public static void Handle(SpotDeleted message, TestEventCollector collector) =>
        collector.SpotsDeleted.Add(message);

    public static void Handle(BoardDeleted message, TestEventCollector collector) =>
        collector.BoardsDeleted.Add(message);

    public static void Handle(BoardMemberRemoved message, TestEventCollector collector) =>
        collector.BoardMembersRemoved.Add(message);
}

public sealed class TestWolverineExtension : IWolverineExtension
{
    public void Configure(WolverineOptions options) =>
        options.Discovery.IncludeAssembly(typeof(IntegrationTestFixture).Assembly);
}

public sealed class IntegrationTestFixture : IAsyncLifetime
{
    public const string TestBotToken = "123456:integration-test-bot-token";
    public const string TestWebhookSecret = "integration-webhook-secret-token";
    public const string TestSigningKey = "integration-test-signing-key-minimum-32-bytes";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("spotmatch")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder("redis:7-alpine")
        .Build();

    private readonly MinioContainer _minio = new MinioBuilder("pgsty/minio:latest")
        .WithUsername("minioadmin")
        .WithPassword("minioadmin")
        .Build();

    private readonly RabbitMqContainer _rabbitmq = new RabbitMqBuilder("rabbitmq:4.0-alpine")
        .WithUsername("guest")
        .WithPassword("guest")
        .Build();

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public string PostgresConnectionString => _postgres.GetConnectionString();
    public string RedisConnectionString => _redis.GetConnectionString();
    public string RabbitMqConnectionString => _rabbitmq.GetConnectionString();
    public string MinioEndpoint => _minio.GetConnectionString();
    public string MinioAccessKey => _minio.GetAccessKey();
    public string MinioSecretKey => _minio.GetSecretKey();
    public TestEventCollector Events { get; } = new();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(
            _postgres.StartAsync(),
            _redis.StartAsync(),
            _minio.StartAsync(),
            _rabbitmq.StartAsync());

        Factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureLogging(logging => logging.ClearProviders());
                builder.UseSetting("ConnectionStrings:spotmatch", _postgres.GetConnectionString());
                builder.UseSetting("ConnectionStrings:redis", _redis.GetConnectionString());
                builder.UseSetting("Media:Provider", "S3");
                builder.UseSetting("Media:PublicBaseUrl", "/api/media");
                builder.UseSetting("Media:S3:ServiceUrl", _minio.GetConnectionString());
                builder.UseSetting("Media:S3:AccessKey", _minio.GetAccessKey());
                builder.UseSetting("Media:S3:SecretKey", _minio.GetSecretKey());
                builder.UseSetting("Media:S3:BucketName", "spotmatch-test-media");
                builder.UseSetting("Jwt:SigningKey", TestSigningKey);
                builder.UseSetting("Telegram:BotToken", TestBotToken);
                builder.UseSetting("Telegram:WebhookSecretToken", TestWebhookSecret);
                builder.UseSetting("Telegram:NotificationsEnabled", "false");
                builder.UseSetting("Telegram:AutoConfigureBot", "false");

                builder.ConfigureServices(services =>
                {
                    services.AddSingleton(Events);
                    services.AddWolverineExtension<TestWolverineExtension>();
                });
            });

        using var _ = Factory.CreateClient();
    }

    public async Task<HttpClient> CreateAuthenticatedClientAsync(long telegramId, string firstName, string? username = null)
    {
        var client = Factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/auth/dev",
            new DevAuthRequest(telegramId, firstName, username));

        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        await Task.WhenAll(
            _postgres.DisposeAsync().AsTask(),
            _redis.DisposeAsync().AsTask(),
            _minio.DisposeAsync().AsTask(),
            _rabbitmq.DisposeAsync().AsTask());
    }
}

[CollectionDefinition("Integration")]
public sealed class IntegrationCollection : ICollectionFixture<IntegrationTestFixture>;
