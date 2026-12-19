using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace SpotMatch.Enrichment.Worker;

/// <summary>
/// Sends a lightweight prompt on worker startup to warm up local or remote LLM models.
/// </summary>
public sealed class AiWarmupService(
    IChatClient chatClient,
    IOptions<AiOptions> options,
    ILogger<AiWarmupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var aiOptions = options.Value;
        if (!aiOptions.WarmupOnStartup ||
            string.Equals(aiOptions.Provider.Trim(), "Mock", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            await chatClient.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Reply with OK.")],
                new ChatOptions { MaxOutputTokens = 4 },
                stoppingToken);

            stopwatch.Stop();
            logger.LogInformation(
                "AI model {Model} ({Provider}) warmed up in {ElapsedMs} ms.",
                aiOptions.Model,
                aiOptions.Provider,
                stopwatch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            logger.LogWarning(
                ex,
                "AI warmup failed for model {Model} ({Provider}) after {ElapsedMs} ms.",
                aiOptions.Model,
                aiOptions.Provider,
                stopwatch.ElapsedMilliseconds);
        }
    }
}
