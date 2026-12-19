using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using JasperFx;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SpotMatch.Api.Common;
using SpotMatch.Api.Modules.Boards;
using SpotMatch.Api.Modules.Spots;
using SpotMatch.Api.Modules.Telegram;
using SpotMatch.Api.Modules.Users;
using SpotMatch.Api.Modules.Voting;
using SpotMatch.Contracts.Events;
using SpotMatch.Media;
using StackExchange.Redis;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddOpenApi();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

var connectionString = builder.Configuration.GetConnectionString("spotmatch")
    ?? "Host=localhost;Database=spotmatch;Username=postgres;Password=postgres";

var redisConnection = builder.Configuration.GetConnectionString("redis");
if (!string.IsNullOrWhiteSpace(redisConnection))
{
    builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redisConnection);
}

builder.Services.AddHybridCache();
builder.Services.AddSpotMatchMedia(builder.Configuration);

var signalRBuilder = builder.Services.AddSignalR();
if (!string.IsNullOrWhiteSpace(redisConnection))
{
    signalRBuilder.AddStackExchangeRedis(redisConnection, options =>
    {
        options.Configuration.ChannelPrefix = RedisChannel.Literal("spotmatch");
    });
}

var rabbitConnection = builder.Configuration.GetConnectionString("rabbitmq");

builder.Host.UseWolverine(opts =>
{
    opts.PersistMessagesWithPostgresql(connectionString, "wolverine");
    opts.UseEntityFrameworkCoreTransactions();
    opts.Policies.UseDurableOutboxOnAllSendingEndpoints();
    opts.Policies.UseDurableLocalQueues();
    opts.AutoBuildMessageStorageOnStartup = AutoCreate.CreateOrUpdate;

    if (!string.IsNullOrWhiteSpace(rabbitConnection))
    {
        opts.UseRabbitMq(new Uri(rabbitConnection)).AutoProvision();
        opts.PublishMessage<SpotEnrichmentRequested>()
            .ToRabbitQueue(MessagingQueues.SpotEnrichmentRequests);
        opts.PublishMessage<SpotAiDraftRequested>()
            .ToRabbitQueue(MessagingQueues.SpotAiDraftRequests);
        opts.PublishMessage<SpotDuplicateCheckRequested>()
            .ToRabbitQueue(MessagingQueues.SpotAiDraftRequests);
        opts.ListenToRabbitQueue(MessagingQueues.SpotEnrichmentResults)
            .UseDurableInbox();
    }
});

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.Configure<TelegramAuthOptions>(builder.Configuration.GetSection(TelegramAuthOptions.SectionName));

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
var signingKeyBytes = Encoding.UTF8.GetBytes(
    string.IsNullOrWhiteSpace(jwtOptions.SigningKey)
        ? "dev-only-signing-key-spotmatch-minimum-32-bytes-long"
        : jwtOptions.SigningKey);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrWhiteSpace(accessToken) &&
                    context.HttpContext.Request.Path.StartsWithSegments(MatchHub.Route))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();

var joinBoardLimit = builder.Configuration.GetValue("RateLimiting:JoinBoardPermitLimit", 5);
var createSpotLimit = builder.Configuration.GetValue("RateLimiting:CreateSpotPermitLimit", 10);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("join-board", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "anon",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = joinBoardLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("create-spot", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "anon",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = createSpotLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddUsersModule(builder.Configuration);
builder.Services.AddBoardsModule(builder.Configuration);
builder.Services.AddSpotsModule(builder.Configuration);
builder.Services.AddVotingModule(builder.Configuration);
builder.Services.AddTelegramModule();

var app = builder.Build();

if (args.Contains("--migrate", StringComparer.OrdinalIgnoreCase))
{
    await DatabaseMigrator.MigrateWithAdvisoryLockAsync(app.Services, CancellationToken.None);
    return;
}

app.UseExceptionHandler();
app.MapDefaultEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    await DatabaseMigrator.MigrateWithAdvisoryLockAsync(app.Services, CancellationToken.None);
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/api/ping", Ok<PingResponse> () =>
    TypedResults.Ok(new PingResponse("ok", DateTimeOffset.UtcNow)))
    .WithName("Ping")
    .WithSummary("Health probe returning API status and UTC timestamp");

app.MapMediaEndpoints();
app.MapUsersEndpoints(app.Environment.IsDevelopment());
app.MapBoardsEndpoints();
app.MapSpotsEndpoints();
app.MapVotingEndpoints();
app.MapTelegramEndpoints();
app.MapHub<MatchHub>(MatchHub.Route);

app.Run();

public sealed record PingResponse(string Status, DateTimeOffset Timestamp);

public partial class Program;
