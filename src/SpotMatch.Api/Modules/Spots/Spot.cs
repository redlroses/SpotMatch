namespace SpotMatch.Api.Modules.Spots;

public sealed class Spot
{
    public Guid Id { get; set; }
    public Guid BoardId { get; set; }
    public required string Title { get; set; }
    public string? LocationLabel { get; set; }
    public string? Category { get; set; }
    public short? PriceTier { get; set; }
    public required string BriefDescription { get; set; }
    public string? DetailedDescription { get; set; }
    public string[] Tags { get; set; } = [];
    public string? SourceUrl { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? SearchName { get; set; }
    public string[] PhotoKeys { get; set; } = [];
    public string Metadata { get; set; } = "{}";
    public SpotStatus Status { get; set; } = SpotStatus.PendingEnrichment;
    public string? EnrichmentError { get; set; }
    public long? CreatedBy { get; set; }
    public long? ApprovedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public uint Version { get; set; }
}
