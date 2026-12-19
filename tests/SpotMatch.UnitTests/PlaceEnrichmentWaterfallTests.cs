using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NetVips;
using SpotMatch.Contracts.Events;
using SpotMatch.Enrichment.Worker;
using SpotMatch.Enrichment.Worker.Places;
using SpotMatch.Media;
using Wolverine;

namespace SpotMatch.UnitTests;

public sealed class PlaceEnrichmentWaterfallTests
{
    [Fact]
    public async Task EnrichAsync_ShouldFallThroughInPriorityOrder_AndStorePhotoInMediaStorage()
    {
        var callOrder = new List<string>();
        var p1 = new FakeProvider("GooglePlaces", 10, true, () =>
        {
            callOrder.Add("GooglePlaces");
            return null;
        });
        var p2 = new FakeProvider("Foursquare", 20, true, () =>
        {
            callOrder.Add("Foursquare");
            throw new HttpRequestException("Simulated 500");
        });
        var p3 = new FakeProvider("OsmWikipedia", 30, true, () =>
        {
            callOrder.Add("OsmWikipedia");
            return new PlaceLookupResult(35.0116, 135.7681, "Kyoto Tower", ["https://93.184.216.34/photo.png"], "OsmWikipedia");
        });
        var p4 = new FakeProvider("Unsplash", 40, true, () =>
        {
            callOrder.Add("Unsplash");
            return new PlaceLookupResult(null, null, null, ["https://93.184.216.34/fallback.png"], "Unsplash");
        });

        var storage = new RecordingMediaStorage();
        var waterfall = CreateWaterfall([p4, p2, p3, p1], storage, enabled: true);

        var outcome = await waterfall.EnrichAsync(
            new PlaceLookupQuery("Kyoto Tower", "Kyoto Tower", "Kyoto", "Travel", null, null),
            CancellationToken.None);

        Assert.Equal(["GooglePlaces", "Foursquare", "OsmWikipedia"], callOrder);
        Assert.Equal(35.0116, outcome.Latitude);
        Assert.Equal(135.7681, outcome.Longitude);
        Assert.Equal("OsmWikipedia", outcome.CoordinatesProvider);
        Assert.Equal("OsmWikipedia", outcome.PhotoProvider);
        Assert.Single(outcome.PhotoKeys);
        Assert.Contains(outcome.PhotoKeys[0], storage.UploadedKeys);
    }

    [Fact]
    public async Task EnrichAsync_ShouldStopEarlyWhenTopProviderSuppliesCoordsAndPhoto()
    {
        var callOrder = new List<string>();
        var p1 = new FakeProvider("GooglePlaces", 10, true, () =>
        {
            callOrder.Add("GooglePlaces");
            return new PlaceLookupResult(35.6598, 139.7006, "Shibuya", ["https://93.184.216.34/google.png"], "GooglePlaces");
        });
        var p2 = new FakeProvider("OsmWikipedia", 30, true, () =>
        {
            callOrder.Add("OsmWikipedia");
            return null;
        });

        var waterfall = CreateWaterfall([p1, p2], new RecordingMediaStorage(), enabled: true);

        var outcome = await waterfall.EnrichAsync(
            new PlaceLookupQuery("Shibuya", "Shibuya", "Tokyo", "Travel", null, null),
            CancellationToken.None);

        Assert.Equal(["GooglePlaces"], callOrder);
        Assert.Equal("GooglePlaces", outcome.CoordinatesProvider);
        Assert.Equal("GooglePlaces", outcome.PhotoProvider);
    }

    [Fact]
    public async Task EnrichAsync_ShouldCombineOsmCoordsWithUnsplashPhoto_WhenOsmHasNoPhoto()
    {
        var osm = new FakeProvider("OsmWikipedia", 30, true, () =>
            new PlaceLookupResult(48.8584, 2.2945, "Eiffel Tower", [], "OsmWikipedia"));
        var unsplash = new FakeProvider("Unsplash", 40, true, () =>
            new PlaceLookupResult(null, null, null, ["https://93.184.216.34/eiffel.png"], "Unsplash"));

        var waterfall = CreateWaterfall([osm, unsplash], new RecordingMediaStorage(), enabled: true);

        var outcome = await waterfall.EnrichAsync(
            new PlaceLookupQuery("Eiffel Tower", "Eiffel Tower", "Paris", "Travel", null, null),
            CancellationToken.None);

        Assert.Equal(48.8584, outcome.Latitude);
        Assert.Equal("OsmWikipedia", outcome.CoordinatesProvider);
        Assert.Equal("Unsplash", outcome.PhotoProvider);
        Assert.Single(outcome.PhotoKeys);
    }

    [Fact]
    public async Task EnrichAsync_ShouldSkipAllProviders_WhenDisabled()
    {
        var called = false;
        var provider = new FakeProvider("OsmWikipedia", 30, true, () =>
        {
            called = true;
            return null;
        });

        var waterfall = CreateWaterfall([provider], new RecordingMediaStorage(), enabled: false);
        var outcome = await waterfall.EnrichAsync(
            new PlaceLookupQuery("Test", "Test", null, "Food", null, null),
            CancellationToken.None);

        Assert.False(called);
        Assert.Empty(outcome.PhotoKeys);
    }

    [Fact]
    public async Task GooglePlacesProvider_ShouldSendLanguageCodeAndProFieldMask_AndParsePlaceFacts()
    {
        string? capturedFieldMask = null;
        string? capturedBody = null;

        var responseJson = """
            {
              "places": [
                {
                  "displayName": { "text": "Human Beach Nagase", "languageCode": "en" },
                  "formattedAddress": "Nomicho Nakamachi, Etajima, Hiroshima, Япония",
                  "primaryTypeDisplayName": { "text": "Пляж", "languageCode": "ru" },
                  "types": ["beach", "natural_feature", "establishment", "point_of_interest"],
                  "location": { "latitude": 34.2264, "longitude": 132.4529 }
                }
              ]
            }
            """;

        var httpFactory = new CapturingHttpClientFactory((request, body) =>
        {
            capturedFieldMask = request.Headers.GetValues("X-Goog-FieldMask").Single();
            capturedBody = body;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
            };
        });

        var options = Options.Create(new PlaceProvidersOptions
        {
            Enabled = true,
            GooglePlacesApiKey = "test-google-key",
            MaxPhotosToFetch = 0
        });

        var provider = new GooglePlacesProvider(httpFactory, options, NullLogger<GooglePlacesProvider>.Instance);
        var result = await provider.LookupAsync(
            new PlaceLookupQuery("Human Beach Nagase", "Human Beach Nagase", null, "Travel", null, null, "ru-RU"),
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.NotNull(capturedFieldMask);
        Assert.Contains("places.formattedAddress", capturedFieldMask);
        Assert.Contains("places.primaryTypeDisplayName", capturedFieldMask);
        Assert.Contains("places.types", capturedFieldMask);
        Assert.DoesNotContain("rating", capturedFieldMask);
        Assert.DoesNotContain("openingHours", capturedFieldMask);
        Assert.NotNull(capturedBody);
        using var bodyDoc = JsonDocument.Parse(capturedBody);
        Assert.Equal("ru", bodyDoc.RootElement.GetProperty("languageCode").GetString());
        Assert.Equal("Human Beach Nagase", result.CanonicalName);
        Assert.Equal("Nomicho Nakamachi, Etajima, Hiroshima, Япония", result.FormattedAddress);
        Assert.Equal("Пляж", result.PrimaryType);
        Assert.Equal(["beach", "natural_feature"], result.Types);
        Assert.Equal(34.2264, result.Latitude);
        Assert.Equal(132.4529, result.Longitude);
    }

    [Fact]
    public async Task SpotEnrichmentHandler_ShouldCallWaterfallBeforeChatClient_AndPassGroundingFacts()
    {
        var callOrder = new List<string>();
        string? capturedPrompt = null;
        string? capturedLanguageCode = null;
        SpotEnriched? published = null;

        var provider = new FakeProviderWithQuery("GooglePlaces", 10, true, query =>
        {
            callOrder.Add("provider");
            capturedLanguageCode = query.LanguageCode;
            return new PlaceLookupResult(
                34.2264,
                132.4529,
                "Human Beach Nagase",
                [],
                "GooglePlaces",
                "Nomicho Nakamachi, Etajima, Hiroshima",
                "Пляж",
                ["beach", "natural_feature"]);
        });

        var storage = new RecordingMediaStorage();
        var waterfall = CreateWaterfall([provider], storage, enabled: true);

        var chatClient = new RecordingChatClient(prompt =>
        {
            callOrder.Add("llm");
            capturedPrompt = prompt;
            var result = new EnrichedSpotResult(
                "Спокойный пляж на острове Этадзима.",
                ["beach", "hiroshima"],
                1,
                "Human Beach Nagase",
                null,
                null,
                null,
                new Dictionary<string, string> { ["type"] = "beach" });
            return JsonSerializer.Serialize(result);
        });

        var mediaOptions = Options.Create(new MediaOptions());
        var fetcher = new RemoteImageFetcher(
            new StubImageHttpClientFactory([]),
            new ImageProcessor(mediaOptions),
            storage,
            mediaOptions,
            NullLogger<RemoteImageFetcher>.Instance);

        var handler = new SpotEnrichmentHandler(
            chatClient,
            fetcher,
            waterfall,
            NullLogger<SpotEnrichmentHandler>.Instance);

        var context = PublishingContextProxy.Create(msg =>
        {
            if (msg is SpotEnriched enriched)
            {
                published = enriched;
            }
        });

        var request = new SpotEnrichmentRequested(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Travel",
            "Human Beach Nagase",
            "Nice spot",
            null,
            null,
            LanguageCode: "ru");

        await handler.HandleAsync(request, context, CancellationToken.None);

        Assert.Equal(["provider", "llm"], callOrder);
        Assert.Equal("ru", capturedLanguageCode);
        Assert.NotNull(capturedPrompt);
        Assert.Contains("<output_language>ru</output_language>", capturedPrompt);
        Assert.Contains("<verified_place_facts>", capturedPrompt);
        Assert.Contains("Пляж", capturedPrompt);
        Assert.Contains("Etajima, Hiroshima", capturedPrompt);
        Assert.NotNull(published);
        Assert.Equal(34.2264, published.Latitude);
        Assert.Equal(132.4529, published.Longitude);
        Assert.Contains("\"coordinatesProvider\":\"GooglePlaces\"", published.MetadataJson);
    }

    private static PlaceEnrichmentWaterfall CreateWaterfall(
        IEnumerable<IPlaceDataProvider> providers,
        RecordingMediaStorage storage,
        bool enabled)
    {
        using var img = Image.Black(200, 120);
        var pngBytes = img.PngsaveBuffer();

        var mediaOptions = Options.Create(new MediaOptions());
        var fetcher = new RemoteImageFetcher(
            new StubImageHttpClientFactory(pngBytes),
            new ImageProcessor(mediaOptions),
            storage,
            mediaOptions,
            NullLogger<RemoteImageFetcher>.Instance);

        var options = Options.Create(new PlaceProvidersOptions
        {
            Enabled = enabled,
            MaxPhotosToFetch = 1
        });

        return new PlaceEnrichmentWaterfall(
            providers,
            fetcher,
            options,
            NullLogger<PlaceEnrichmentWaterfall>.Instance);
    }

    private sealed class FakeProvider(
        string name,
        int priority,
        bool isConfigured,
        Func<PlaceLookupResult?> callback) : IPlaceDataProvider
    {
        public string Name => name;
        public int Priority => priority;
        public bool IsConfigured => isConfigured;

        public Task<PlaceLookupResult?> LookupAsync(PlaceLookupQuery query, CancellationToken ct) =>
            Task.FromResult(callback());
    }

    private sealed class StubImageHttpClientFactory(byte[] imageBytes) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(new StubImageHandler(imageBytes));
    }

    private sealed class StubImageHandler(byte[] imageBytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(imageBytes)
            };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            return Task.FromResult(response);
        }
    }

    private sealed class FakeProviderWithQuery(
        string name,
        int priority,
        bool isConfigured,
        Func<PlaceLookupQuery, PlaceLookupResult?> callback) : IPlaceDataProvider
    {
        public string Name => name;
        public int Priority => priority;
        public bool IsConfigured => isConfigured;

        public Task<PlaceLookupResult?> LookupAsync(PlaceLookupQuery query, CancellationToken ct) =>
            Task.FromResult(callback(query));
    }

    private sealed class CapturingHttpClientFactory(
        Func<HttpRequestMessage, string?, HttpResponseMessage> responder) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(new CapturingHttpMessageHandler(responder));
    }

    private sealed class CapturingHttpMessageHandler(
        Func<HttpRequestMessage, string?, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : null;
            return responder(request, body);
        }
    }

    private sealed class RecordingChatClient(Func<string, string> responder) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var prompt = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
            var json = responder(prompt);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    public class PublishingContextProxy : DispatchProxy
    {
        private Action<object?>? _onPublish;

        public static IMessageContext Create(Action<object?> onPublish)
        {
            var proxy = Create<IMessageContext, PublishingContextProxy>();
            ((PublishingContextProxy)(object)proxy)._onPublish = onPublish;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IMessageContext.PublishAsync))
            {
                _onPublish?.Invoke(args is { Length: > 0 } ? args[0] : null);
                return ValueTask.CompletedTask;
            }

            throw new NotSupportedException($"Unexpected IMessageContext call: {targetMethod?.Name}");
        }
    }

    private sealed class RecordingMediaStorage : IMediaStorage
    {
        public List<string> UploadedKeys { get; } = [];

        public Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct)
        {
            UploadedKeys.Add(key);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string key, CancellationToken ct) => Task.CompletedTask;
        public Task<Stream?> OpenReadAsync(string key, CancellationToken ct) => Task.FromResult<Stream?>(null);
        public string GetPublicUrl(string key) => $"/api/media/{key}";
        public string GetThumbKey(string fullKey) => fullKey.Replace(".webp", "_thumb.webp");
    }
}
