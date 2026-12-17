using SpotMatch.Api.Modules.Boards;

namespace SpotMatch.Api.Modules.Voting;

public static class MatchEvaluator
{
    public static bool IsMatchReached(
        MatchRule rule,
        int? minMatchCount,
        int activeMembersCount,
        int yesVotesCount)
    {
        if (yesVotesCount <= 0)
        {
            return false;
        }

        return rule switch
        {
            MatchRule.Unanimous => activeMembersCount >= 2 && yesVotesCount >= activeMembersCount,
            MatchRule.Majority => activeMembersCount >= 2 && yesVotesCount > activeMembersCount / 2,
            MatchRule.Threshold => minMatchCount is >= 2 && yesVotesCount >= minMatchCount.Value,
            _ => false
        };
    }

    public static int CalculateConsensusScore(int yesCount, int maybeCount, int noCount) =>
        yesCount * 2 + maybeCount - noCount;
}
