using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using OpenAI;
using SpotMatch.Contracts.Events;
using SpotMatch.Enrichment.Worker.Places;
using SpotMatch.Media;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.RabbitMQ;
using Wolverine.Runtime;

namespace SpotMatch.Enrichment.Worker;

/// <summary>
/// Configures dependency injection, AI chat client resilience, media storage, and Wolverine RabbitMQ handlers.
/// </summary>
public static class EnrichmentWorkerHost
{
    public const string LlmHttpClientName = "ai-llm";

    public static void Configure(
        HostApplicationBuilder builder,
        Action<IServiceCollection>? configureOverrides = null)
    {
        builder.AddServiceDefaults(addDefaultHttpResilience: false);
        builder.Services.Configure<AiOptions>(builder.Configuration.GetSection(AiOptions.SectionName));
        builder.Services.Configure<PlaceProvidersOptions>(builder.Configuration.GetSection(PlaceProvidersOptions.SectionName));

        var aiOptions = builder.Configuration.GetSection(AiOptions.SectionName).Get<AiOptions>() ?? new AiOptions();
        var placesOptions = builder.Configuration.GetSection(PlaceProvidersOptions.SectionName).Get<PlaceProvidersOptions>() ?? new PlaceProvidersOptions();
        var effectiveTimeoutSeconds = Math.Max(1, aiOptions.TimeoutSeconds);

        builder.Services.AddHttpClient(LlmHttpClientName, client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler(options =>
            {
                options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(effectiveTimeoutSeconds);
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(effectiveTimeoutSeconds * 2);
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(effectiveTimeoutSeconds * 2);
                options.Retry.MaxRetryAttempts = 1;
            });

        builder.Services.AddHttpClient(RemoteImageFetcher.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false
        }).AddStandardResilienceHandler();

        builder.Services.AddHttpClient(PlaceEnrichmentWaterfall.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(placesOptions.TimeoutSeconds, 2, 30));
        });

        builder.Services.AddSpotMatchMedia(builder.Configuration);
        builder.Services.AddSingleton<RemoteImageFetcher>();
        builder.Services.AddSingleton<IPlaceDataProvider, GooglePlacesProvider>();
        builder.Services.AddSingleton<IPlaceDataProvider, FoursquarePlacesProvider>();
        builder.Services.AddSingleton<IPlaceDataProvider, OsmWikipediaProvider>();
        builder.Services.AddSingleton<IPlaceDataProvider, UnsplashPhotoProvider>();
        builder.Services.AddSingleton<PlaceEnrichmentWaterfall>();
        builder.Services.AddSingleton<IChatClient>(sp => CreateChatClient(sp));
        builder.Services.AddHostedService<AiWarmupService>();

        var retryDelays = (aiOptions.RetryDelaySeconds ?? [])
            .Where(s => s > 0)
            .Select(s => TimeSpan.FromSeconds(s))
            .ToArray();

        builder.UseWolverine(opts =>
        {
            opts.Discovery.IncludeAssembly(typeof(SpotEnrichmentHandler).Assembly);
            opts.DefaultExecutionTimeout = TimeSpan.FromSeconds(Math.Max(60, effectiveTimeoutSeconds * 2 + 30));

            var rabbitConnection = builder.Configuration.GetConnectionString("rabbitmq");
            if (!string.IsNullOrWhiteSpace(rabbitConnection))
            {
                opts.UseRabbitMq(new Uri(rabbitConnection)).AutoProvision();
                opts.ListenToRabbitQueue(MessagingQueues.SpotEnrichmentRequests)
                    .MaximumParallelMessages(Math.Max(1, aiOptions.MaxParallelMessages));
                opts.ListenToRabbitQueue(MessagingQueues.SpotAiDraftRequests)
                    .MaximumParallelMessages(Math.Max(1, aiOptions.MaxParallelMessages));

                opts.PublishMessage<SpotEnriched>()
                    .ToRabbitQueue(MessagingQueues.SpotEnrichmentResults);
                opts.PublishMessage<SpotEnrichmentFailed>()
                    .ToRabbitQueue(MessagingQueues.SpotEnrichmentResults);
            }

            opts.OnException<PermanentEnrichmentException>()
                .Or<JsonException>()
                .MoveToErrorQueue()
                .And(PublishEnrichmentFailureAsync, "Publish SpotEnrichmentFailed on permanent error");

            var transientPolicy = opts.OnException<TransientEnrichmentException>()
                .Or<HttpRequestException>()
                .Or<TimeoutException>()
                .Or<TaskCanceledException>();

            if (retryDelays.Length > 0)
            {
                transientPolicy.ScheduleRetry(retryDelays)
                    .Then.MoveToErrorQueue()
                    .And(PublishEnrichmentFailureAsync, "Publish SpotEnrichmentFailed after retry exhaustion");
            }
            else
            {
                transientPolicy.MoveToErrorQueue()
                    .And(PublishEnrichmentFailureAsync, "Publish SpotEnrichmentFailed on transient failure");
            }
        });

        configureOverrides?.Invoke(builder.Services);
    }

    private static async ValueTask PublishEnrichmentFailureAsync(
        IWolverineRuntime runtime,
        IEnvelopeLifecycle lifecycle,
        Exception ex)
    {
        if (lifecycle.Envelope?.Message is not SpotEnrichmentRequested request)
        {
            return;
        }

        var error = string.IsNullOrWhiteSpace(ex.Message)
            ? "AI enrichment failed."
            : (ex.Message.Length > 500 ? ex.Message.Trim()[..500] : ex.Message.Trim());

        var bus = new MessageBus(runtime);
        await bus.PublishAsync(new SpotEnrichmentFailed(request.SpotId, error, request.PreserveStatus));
    }

    private static IChatClient CreateChatClient(IServiceProvider sp)
    {
        var options = sp.GetRequiredService<IOptions<AiOptions>>().Value;
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
        var provider = options.Provider.Trim();

        IChatClient innerClient;
        if (string.Equals(provider, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            innerClient = new MockChatClient();
        }
        else
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient(LlmHttpClientName);
            var endpoint = options.Endpoint?.Trim();
            var model = !string.IsNullOrWhiteSpace(options.Model)
                ? options.Model.Trim()
                : throw new InvalidOperationException($"AI:Model is required for provider '{provider}'.");
            var apiKey = !string.IsNullOrWhiteSpace(options.ApiKey)
                ? options.ApiKey.Trim()
                : throw new InvalidOperationException($"AI:ApiKey is required for provider '{provider}'.");

            var clientOptions = new OpenAIClientOptions
            {
                Transport = new HttpClientPipelineTransport(httpClient),
                NetworkTimeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds) * 2)
            };

            if (!string.IsNullOrWhiteSpace(endpoint))
            {
                clientOptions.Endpoint = new Uri(endpoint);
            }

            var openAiClient = new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions);
            innerClient = openAiClient.GetChatClient(model).AsIChatClient();
        }

        return new ChatClientBuilder(innerClient)
            .UseLogging(loggerFactory)
            .UseOpenTelemetry(loggerFactory)
            .Build();
    }
}
