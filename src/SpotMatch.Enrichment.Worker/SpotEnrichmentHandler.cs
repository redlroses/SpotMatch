using System.ClientModel;
using System.Text.Json;
using Microsoft.Extensions.AI;
using SpotMatch.Contracts.Events;
using Wolverine;

namespace SpotMatch.Enrichment.Worker;

/// <summary>
/// Consumes place enrichment requests from RabbitMQ, invokes IChatClient, sanitizes output, and publishes results.
/// </summary>
public sealed class SpotEnrichmentHandler(
    IChatClient chatClient,
    RemoteImageFetcher remoteImageFetcher,
    ILogger<SpotEnrichmentHandler> logger)
{
    public async Task HandleAsync(
        SpotEnrichmentRequested message,
        IMessageContext context,
        CancellationToken ct)
    {
        var messages = PromptBuilder.Build(message);
        ChatResponse<EnrichedSpotResult> response;

        try
        {
            response = await chatClient.GetResponseAsync<EnrichedSpotResult>(
                messages,
                cancellationToken: ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (JsonException ex)
        {
            throw new PermanentEnrichmentException("AI returned malformed JSON response.", ex);
        }
        catch (Exception ex) when (IsTransientException(ex))
        {
            logger.LogWarning(ex, "Transient AI failure for spot {SpotId}", message.SpotId);
            throw new TransientEnrichmentException(ex.Message, ex);
        }
        catch (ClientResultException ex)
        {
            throw new PermanentEnrichmentException($"AI provider rejected request with HTTP {ex.Status}.", ex);
        }

        if (!response.TryGetResult(out var rawResult) || rawResult is null)
        {
            logger.LogWarning("AI returned unparseable payload for spot {SpotId}", message.SpotId);
            throw new PermanentEnrichmentException("AI response did not match the expected schema.");
        }

        var sanitized = EnrichmentSanitizer.Sanitize(rawResult);
        var photoKeys = await FetchPhotoKeysAsync(sanitized.CandidatePhotoUrl, message.SourceUrl, ct);

        await context.PublishAsync(new SpotEnriched(
            message.SpotId,
            sanitized.DetailedDescription,
            sanitized.Tags,
            sanitized.PriceTier,
            sanitized.SearchName,
            sanitized.Latitude,
            sanitized.Longitude,
            photoKeys,
            sanitized.MetadataJson));
    }

    private async Task<string[]> FetchPhotoKeysAsync(
        string? candidatePhotoUrl,
        string? sourceUrl,
        CancellationToken ct)
    {
        var key = await remoteImageFetcher.TryFetchAndStoreAsync(candidatePhotoUrl, ct);
        if (key is not null)
        {
            return [key];
        }

        if (!string.IsNullOrWhiteSpace(sourceUrl) &&
            !string.Equals(candidatePhotoUrl?.Trim(), sourceUrl.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            var fallbackKey = await remoteImageFetcher.TryFetchAndStoreAsync(sourceUrl, ct);
            if (fallbackKey is not null)
            {
                return [fallbackKey];
            }
        }

        return [];
    }

    private static bool IsTransientException(Exception ex) =>
        ex is TransientEnrichmentException or HttpRequestException or TimeoutException or TaskCanceledException ||
        ex is ClientResultException { Status: 429 or >= 500 } ||
        ex.GetType().FullName is "Polly.Timeout.TimeoutRejectedException" or "Polly.CircuitBreaker.BrokenCircuitException";
}
