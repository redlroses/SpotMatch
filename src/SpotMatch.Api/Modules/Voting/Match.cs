namespace SpotMatch.Api.Modules.Voting;

public sealed class Match
{
    public Guid BoardId { get; set; }
    public Guid SpotId { get; set; }
    public int MatchedVotesCount { get; set; }
    public DateTimeOffset MatchedAt { get; set; }
}
