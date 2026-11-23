using CricketStream.Domain.Enums;
using CricketStream.Domain.Rules;
using Xunit;

namespace CricketStream.Domain.Tests;

public class SeriesRulesTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid();
    private static SeriesResult Win(Guid t) => new(t, MatchResultType.Win);
    private static SeriesStanding S(int total, params SeriesResult[] r) => SeriesRules.Standing(total, A, "IND", B, "AUS", r);

    [Theory]
    [InlineData(1, MatchFormat.ODI, "1st ODI")]
    [InlineData(2, MatchFormat.TEST, "2nd Test")]
    [InlineData(3, MatchFormat.T20, "3rd T20")]
    [InlineData(4, MatchFormat.CUSTOM, "4th match")]
    [InlineData(11, MatchFormat.ODI, "11th ODI")]
    [InlineData(12, MatchFormat.ODI, "12th ODI")]
    public void Match_labels(int n, MatchFormat f, string expected) => Assert.Equal(expected, SeriesRules.MatchLabel(n, f));

    [Fact]
    public void Before_any_result_it_says_how_long_the_series_is() => Assert.Equal("3-match series", S(3).Text);

    [Fact]
    public void A_lead_a_level_score_and_a_decided_series()
    {
        Assert.Equal("IND lead 1-0", S(3, Win(A)).Text);
        Assert.Equal("Series level 1-1", S(3, Win(A), Win(B)).Text);
        var won = S(3, Win(B), Win(B));
        Assert.True(won.Decided);
        Assert.Equal("AUS win the series 2-0", won.Text);
        Assert.Equal("AUS won the series 2-1", S(3, Win(B), Win(A), Win(B)).Text);
    }

    [Fact]
    public void Ties_draws_and_no_results_count_for_nobody_but_use_up_a_match()
    {
        var s = S(3, Win(A), new SeriesResult(null, MatchResultType.NoResult), new SeriesResult(null, MatchResultType.Tie));
        Assert.Equal((1, 0, 1, 1, 0), (s.AWins, s.BWins, s.Ties, s.NoResults, s.Remaining));
        Assert.Equal("IND won the series 1-0", s.Text);
        Assert.Equal("Series drawn 1-1", S(3, Win(A), Win(B), new SeriesResult(null, MatchResultType.Draw)).Text);
    }
}
