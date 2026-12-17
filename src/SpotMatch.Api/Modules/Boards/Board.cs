namespace SpotMatch.Api.Modules.Boards;

public sealed class Board
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public string Category { get; set; } = "General";
    public MatchRule MatchRule { get; set; } = MatchRule.Unanimous;
    public int? MinMatchCount { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public required string InviteCode { get; set; }
    public bool RequireApproval { get; set; }
    public string? IconUrl { get; set; }
    public bool IsArchived { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public uint Version { get; set; }
    public List<BoardMember> Members { get; set; } = [];
}
