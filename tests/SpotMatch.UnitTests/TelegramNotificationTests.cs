using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SpotMatch.Api.Common;
using SpotMatch.Api.Modules.Boards;
using SpotMatch.Api.Modules.Telegram;
using SpotMatch.Contracts.Events;
using Telegram.Bot;
using Telegram.Bot.Args;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Requests.Abstractions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace SpotMatch.UnitTests;

public sealed class TelegramNotificationTests
{
    [Fact]
    public async Task NotifyMatchCreatedAsync_ShouldContinueDeliveringToOtherMembers_WhenOneUserBlocksBot403()
    {
        var boardId = Guid.NewGuid();
        var spotId = Guid.NewGuid();
        var bot = new StubTelegramBotClient
        {
            OnSend = (chatId, _) =>
            {
                if (chatId == 202)
                {
                    throw new ApiRequestException("Forbidden: bot was blocked by the user", 403);
                }
            }
        };

        var boardContext = new BoardAccessContext(
            boardId,
            "Tokyo Eats",
            "Food",
            MatchRule.Majority,
            null,
            false,
            false,
            null,
            3,
            new Dictionary<long, BoardRole>
            {
                [101] = BoardRole.Admin,
                [202] = BoardRole.Member,
                [303] = BoardRole.Member
            });

        var spotTarget = new SpotVoteTarget(
            spotId,
            boardId,
            "Ramen <Ichiran>",
            true,
            [],
            35.6598,
            139.7006,
            "Ichiran Shibuya");

        var service = CreateService(bot, boardContext, spotTarget);

        await service.NotifyMatchCreatedAsync(
            new MatchCreated(boardId, spotId, "Ramen <Ichiran>", 2, DateTimeOffset.UtcNow),
            CancellationToken.None);

        Assert.Equal([101L, 303L], bot.SentMessages.Select(m => m.ChatId.Identifier!.Value).OrderBy(x => x).ToArray());
        var first = bot.SentMessages[0];
        Assert.Contains("Ramen &lt;Ichiran&gt;", first.Text);
        var markup = Assert.IsType<InlineKeyboardMarkup>(first.ReplyMarkup);
        var buttons = markup.InlineKeyboard.SelectMany(r => r).ToArray();
        Assert.Contains(buttons, b => b.Url == "https://www.google.com/maps/search/?api=1&query=35.6598,139.7006");
        Assert.Contains(buttons, b => b.WebApp?.Url == "https://spotmatch.example.com/");
    }

    [Fact]
    public async Task NotifyMatchCreatedAsync_ShouldRespect429RetryAfterAndRetry()
    {
        var boardId = Guid.NewGuid();
        var spotId = Guid.NewGuid();
        var attempts = 0;

        var bot = new StubTelegramBotClient
        {
            OnSend = (_, _) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    throw new ApiRequestException(
                        "Too Many Requests: retry after 1",
                        429,
                        new ResponseParameters { RetryAfter = 1 });
                }
            }
        };

        var boardContext = new BoardAccessContext(
            boardId,
            "Weekend Dates",
            "Dates",
            MatchRule.Unanimous,
            null,
            false,
            false,
            null,
            2,
            new Dictionary<long, BoardRole>
            {
                [101] = BoardRole.Admin
            });

        var service = CreateService(bot, boardContext, null);

        await service.NotifyMatchCreatedAsync(
            new MatchCreated(boardId, spotId, "Skyline Rooftop", 2, DateTimeOffset.UtcNow),
            CancellationToken.None);

        Assert.Equal(2, attempts);
        Assert.Single(bot.SentMessages);
        Assert.Equal(101L, bot.SentMessages[0].ChatId.Identifier!.Value);
    }

    [Fact]
    public async Task NotifySpotPendingApprovalAsync_ShouldNotifyOnlyAdmins()
    {
        var boardId = Guid.NewGuid();
        var spotId = Guid.NewGuid();
        var bot = new StubTelegramBotClient();

        var boardContext = new BoardAccessContext(
            boardId,
            "Team Retreat",
            "Travel",
            MatchRule.Majority,
            null,
            true,
            false,
            null,
            3,
            new Dictionary<long, BoardRole>
            {
                [1001] = BoardRole.Admin,
                [1002] = BoardRole.Member,
                [1003] = BoardRole.Member
            });

        var service = CreateService(bot, boardContext, null);

        await service.NotifySpotPendingApprovalAsync(
            new SpotPendingApproval(boardId, spotId, "Mount Fuji Hostel", 1002),
            CancellationToken.None);

        var delivered = Assert.Single(bot.SentMessages);
        Assert.Equal(1001L, delivered.ChatId.Identifier!.Value);
        Assert.Contains("Mount Fuji Hostel", delivered.Text);
    }

    [Fact]
    public void BuildMapUrl_ShouldFormatInvariantCoordinatesOrFallbackQuery()
    {
        var coordUrl = TelegramNotificationService.BuildMapUrl("Spot", 35.0116, 135.7681, "Spot Kyoto");
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=35.0116,135.7681", coordUrl);

        var queryUrl = TelegramNotificationService.BuildMapUrl("Kurasu", null, null, "Kurasu Kyoto");
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=Kurasu%20Kyoto", queryUrl);
    }

    [Fact]
    public void TryExtractJoinCode_AndBuildWebAppUri_ShouldParseDeepLinksSafely()
    {
        Assert.True(TelegramWebhookEndpoint.TryExtractJoinCode("/start join_ab12cd34", out var code));
        Assert.Equal("AB12CD34", code);

        Assert.False(TelegramWebhookEndpoint.TryExtractJoinCode("/start", out _));
        Assert.False(TelegramWebhookEndpoint.TryExtractJoinCode("/start join_ab", out _));
        Assert.False(TelegramWebhookEndpoint.TryExtractJoinCode("/start join_../../evil", out _));

        var uri = TelegramWebhookEndpoint.BuildWebAppUri(new Uri("https://spotmatch.example.com/"), code);
        Assert.Equal("https://spotmatch.example.com/?join=AB12CD34", uri.ToString());
    }

    [Fact]
    public async Task TelegramBotConfigurator_ShouldRegisterCommandsDescriptionsAndMenuButton()
    {
        var bot = new StubTelegramBotClient();
        var options = Options.Create(new TelegramAuthOptions
        {
            BotToken = "123456:unit-test-token",
            WebAppUrl = "https://spotmatch.example.com/",
            AutoConfigureBot = true
        });

        var configurator = new TelegramBotConfigurator(
            bot,
            options,
            NullLogger<TelegramBotConfigurator>.Instance);

        await configurator.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        await configurator.StopAsync(CancellationToken.None);

        Assert.Contains(bot.AllRequests, r => r is SetMyCommandsRequest);
        Assert.Contains(bot.AllRequests, r => r is SetMyShortDescriptionRequest);
        Assert.Contains(bot.AllRequests, r => r is SetMyDescriptionRequest);
        Assert.Contains(bot.AllRequests, r => r is SetChatMenuButtonRequest);
    }

    private static TelegramNotificationService CreateService(
        StubTelegramBotClient bot,
        BoardAccessContext? boardContext,
        SpotVoteTarget? spotTarget)
    {
        var options = Options.Create(new TelegramAuthOptions
        {
            BotToken = "123456:unit-test-token",
            WebhookSecretToken = "secret",
            WebAppUrl = "https://spotmatch.example.com/",
            NotificationsEnabled = true
        });

        return new TelegramNotificationService(
            bot,
            new FakeBoardReadService(boardContext),
            new FakeSpotReadService(spotTarget),
            options,
            TimeProvider.System,
            NullLogger<TelegramNotificationService>.Instance);
    }

    private sealed class FakeBoardReadService(BoardAccessContext? context) : IBoardReadService
    {
        public Task<BoardAccessContext?> GetBoardContextAsync(Guid boardId, CancellationToken ct) =>
            Task.FromResult(context);
    }

    private sealed class FakeSpotReadService(SpotVoteTarget? spot) : ISpotReadService
    {
        public Task<SpotVoteTarget?> GetSpotForVotingAsync(Guid boardId, Guid spotId, CancellationToken ct) =>
            Task.FromResult(spot);

        public Task<IReadOnlyDictionary<Guid, SpotVoteTarget>> GetSpotsByIdsAsync(
            Guid boardId,
            IReadOnlyCollection<Guid> spotIds,
            CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<Guid, SpotVoteTarget>>(new Dictionary<Guid, SpotVoteTarget>());
    }

    private sealed class StubTelegramBotClient : ITelegramBotClient
    {
        public ConcurrentBag<SendMessageRequest> SentMessagesBag { get; } = [];
        public List<SendMessageRequest> SentMessages { get; } = [];
        public ConcurrentBag<object> AllRequests { get; } = [];
        public Action<long, SendMessageRequest>? OnSend { get; init; }

        public bool LocalBotServer => false;
        public long BotId => 123456;
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
        public IExceptionParser ExceptionsParser { get; set; } = new DefaultExceptionParser();

        public event AsyncEventHandler<ApiRequestEventArgs>? OnMakingApiRequest
        {
            add { }
            remove { }
        }

        public event AsyncEventHandler<ApiResponseEventArgs>? OnApiResponseReceived
        {
            add { }
            remove { }
        }

        public Task<TResponse> SendRequest<TResponse>(
            IRequest<TResponse> request,
            CancellationToken cancellationToken = default)
        {
            AllRequests.Add(request);
            if (request is SendMessageRequest send)
            {
                var chatId = send.ChatId.Identifier ?? 0;
                OnSend?.Invoke(chatId, send);
                lock (SentMessages)
                {
                    SentMessages.Add(send);
                }
                SentMessagesBag.Add(send);
                return Task.FromResult((TResponse)(object)new Message());
            }

            return Task.FromResult(default(TResponse)!);
        }

        public Task<bool> TestApi(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task DownloadFile(string filePath, Stream destination, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DownloadFile(TGFile file, Stream destination, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
