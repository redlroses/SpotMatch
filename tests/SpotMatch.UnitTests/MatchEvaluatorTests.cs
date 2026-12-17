using SpotMatch.Api.Modules.Boards;
using SpotMatch.Api.Modules.Voting;

namespace SpotMatch.UnitTests;

public sealed class MatchEvaluatorTests
{
    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(2, 1, false)]
    [InlineData(2, 2, true)]
    [InlineData(3, 2, false)]
    [InlineData(3, 3, true)]
    public void IsMatchReached_Unanimous_ShouldRequireAtLeastTwoMembersAndAllYes(
        int activeMembers,
        int yesVotes,
        bool expected)
    {
        var actual = MatchEvaluator.IsMatchReached(MatchRule.Unanimous, null, activeMembers, yesVotes);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(2, 1, false)]
    [InlineData(2, 2, true)]
    [InlineData(3, 1, false)]
    [InlineData(3, 2, true)]
    [InlineData(4, 2, false)]
    [InlineData(4, 3, true)]
    [InlineData(5, 3, true)]
    public void IsMatchReached_Majority_ShouldRequireStrictMajorityAndAtLeastTwoMembers(
        int activeMembers,
        int yesVotes,
        bool expected)
    {
        var actual = MatchEvaluator.IsMatchReached(MatchRule.Majority, null, activeMembers, yesVotes);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(2, 2, true)]
    [InlineData(3, 2, false)]
    [InlineData(3, 3, true)]
    public void IsMatchReached_Threshold_ShouldCompareAgainstMinMatchCount(
        int minCount,
        int yesVotes,
        bool expected)
    {
        var actual = MatchEvaluator.IsMatchReached(MatchRule.Threshold, minCount, 5, yesVotes);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void CalculateConsensusScore_ShouldWeightYesPlusTwoMaybePlusOneNoMinusOne()
    {
        var score = MatchEvaluator.CalculateConsensusScore(yesCount: 3, maybeCount: 2, noCount: 1);
        Assert.Equal(7, score);
    }
}
