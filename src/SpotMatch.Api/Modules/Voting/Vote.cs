namespace SpotMatch.Api.Modules.Voting;

public sealed class Vote
{
    public Guid Id { get; set; }
    public Guid BoardId { get; set; }
    public Guid SpotId { get; set; }
    public long TelegramId { get; set; }
    public VoteValue VoteValue { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
