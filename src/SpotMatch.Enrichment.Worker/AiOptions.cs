namespace SpotMatch.Enrichment.Worker;

/// <summary>
/// Configuration options controlling AI provider selection, timeouts, concurrency, and retries.
/// </summary>
public sealed class AiOptions
{
    public const string SectionName = "AI";

    public string Provider { get; set; } = string.Empty;
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public string? Model { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxParallelMessages { get; set; } = 4;
    public int[]? RetryDelaySeconds { get; set; }
    public bool WarmupOnStartup { get; set; } = false;
}
