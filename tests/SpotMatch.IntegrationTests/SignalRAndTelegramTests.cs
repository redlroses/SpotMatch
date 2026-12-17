using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using SpotMatch.Api.Modules.Boards;
using SpotMatch.Api.Modules.Spots;
using SpotMatch.Api.Modules.Telegram;
using SpotMatch.Api.Modules.Users;
using SpotMatch.Api.Modules.Voting;

namespace SpotMatch.IntegrationTests;

[Collection("Integration")]
public sealed class SignalRAndTelegramTests(IntegrationTestFixture fixture)
{
    [Fact]
    public async Task MatchHub_ShouldDeliverRealTimeMatchCreated_UsingQueryAccessTokenAndRedisBackplane()
    {
        var (client1, token1) = await CreateAuthenticatedClientWithTokenAsync(500_001, "SignalRUser1");
        var (client2, _) = await CreateAuthenticatedClientWithTokenAsync(500_002, "SignalRUser2");

        var boardResp = await client1.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Kyoto Live", null, "Travel", MatchRule.Majority));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var joinResp = await client2.PostAsJsonAsync("/api/boards/join", new JoinBoardRequest(board.InviteCode));
        joinResp.EnsureSuccessStatusCode();

        var spotResp = await client1.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots",
            new CreateSpotRequest("Kiyomizu-dera", "Iconic wooden temple", "Kyoto", "Travel", 1, null, 34.9949, 135.7850, ["temple"]));
        Assert.Equal(HttpStatusCode.Accepted, spotResp.StatusCode);
        var spot = (await spotResp.Content.ReadFromJsonAsync<SpotDto>())!;

        var moderateResp = await client1.PostAsJsonAsync(
            $"/api/boards/{board.Id}/spots/{spot.Id}/moderate",
            new ModerateSpotRequest(true));
        moderateResp.EnsureSuccessStatusCode();

        var hubUri = new Uri(
            fixture.Factory.Server.BaseAddress,
            $"{MatchHub.Route}?access_token={Uri.EscapeDataString(token1)}");

        await using var hub = new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.HttpMessageHandlerFactory = _ => fixture.Factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();

        var receivedMatch = new TaskCompletionSource<MatchCreatedPushDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<MatchCreatedPushDto>(MatchHub.MatchCreatedEvent, payload => receivedMatch.TrySetResult(payload));

        await hub.StartAsync();
        await hub.InvokeAsync("JoinBoard", board.Id);

        var vote1 = await client1.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes));
        vote1.EnsureSuccessStatusCode();

        var vote2 = await client2.PostAsJsonAsync($"/api/boards/{board.Id}/votes", new CastVoteRequest(spot.Id, VoteValue.Yes));
        vote2.EnsureSuccessStatusCode();

        var push = await receivedMatch.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(board.Id, push.BoardId);
        Assert.Equal(spot.Id, push.SpotId);
        Assert.Equal("Kiyomizu-dera", push.SpotTitle);
        Assert.Equal(2, push.MatchedVotesCount);
        Assert.Equal(34.9949, push.Latitude);
        Assert.Equal(135.7850, push.Longitude);
    }

    [Fact]
    public async Task MatchHub_JoinBoard_ShouldThrowHubException_ForNonMember()
    {
        var (ownerClient, _) = await CreateAuthenticatedClientWithTokenAsync(500_010, "HubOwner");
        var (_, outsiderToken) = await CreateAuthenticatedClientWithTokenAsync(500_011, "HubOutsider");

        var boardResp = await ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Private SignalR Board", null, "Food"));
        var board = (await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var hubUri = new Uri(
            fixture.Factory.Server.BaseAddress,
            $"{MatchHub.Route}?access_token={Uri.EscapeDataString(outsiderToken)}");

        await using var outsiderHub = new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.HttpMessageHandlerFactory = _ => fixture.Factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();

        await outsiderHub.StartAsync();

        var ex = await Assert.ThrowsAsync<HubException>(() => outsiderHub.InvokeAsync("JoinBoard", board.Id));
        Assert.Contains("Access denied", ex.Message);
    }

    [Fact]
    public async Task TelegramWebhook_ShouldReturn401_WhenSecretTokenMissingOrInvalid_And200WhenValid()
    {
        var anonymous = fixture.Factory.CreateClient();
        const string payload = """
            {"update_id":1001,"message":{"message_id":10,"date":1700000000,"chat":{"id":500001,"type":"private"},"text":"/start"}}
            """;

        using var missingReq = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/webhook")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        var missingResp = await anonymous.SendAsync(missingReq);
        Assert.Equal(HttpStatusCode.Unauthorized, missingResp.StatusCode);

        using var wrongReq = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/webhook")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        wrongReq.Headers.Add(TelegramWebhookEndpoint.SecretTokenHeader, "wrong-secret");
        var wrongResp = await anonymous.SendAsync(wrongReq);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongResp.StatusCode);

        using var validReq = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/webhook")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        validReq.Headers.Add(TelegramWebhookEndpoint.SecretTokenHeader, IntegrationTestFixture.TestWebhookSecret);
        var validResp = await anonymous.SendAsync(validReq);
        Assert.Equal(HttpStatusCode.OK, validResp.StatusCode);
    }

    private async Task<(HttpClient Client, string Token)> CreateAuthenticatedClientWithTokenAsync(
        long telegramId,
        string firstName)
    {
        var client = fixture.Factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/auth/dev",
            new DevAuthRequest(telegramId, firstName, firstName.ToLowerInvariant()));
        response.EnsureSuccessStatusCode();

        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth.AccessToken);
    }
}
