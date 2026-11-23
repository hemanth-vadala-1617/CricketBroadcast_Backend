using CricketStream.Domain.Enums;

namespace CricketStream.Domain.Rules;

/// <summary>One finished match of a series, as far as the series score is concerned.</summary>
public sealed record SeriesResult(Guid? WinnerTeamId, MatchResultType ResultType);

/// <summary>The series score: wins of each side, ties, draws / no results, and how it reads on air.</summary>
public sealed record SeriesStanding(int AWins, int BWins, int Ties, int Draws, int NoResults, int Played, int Remaining, bool Decided, string Text);

/// <summary>Pure series arithmetic (no EF, no HTTP): match labels ("2nd ODI") and the series score ("IND lead 2-1").</summary>
public static class SeriesRules
{
    public static string Ordinal(int n) =>
        (n % 100) is 11 or 12 or 13 ? $"{n}th" : (n % 10) switch { 1 => $"{n}st", 2 => $"{n}nd", 3 => $"{n}rd", _ => $"{n}th" };

    /// <summary>"2nd ODI", "1st Test", "3rd T20", "4th match".</summary>
    public static string MatchLabel(int number, MatchFormat format) => format switch
    {
        MatchFormat.ODI => $"{Ordinal(number)} ODI",
        MatchFormat.TEST => $"{Ordinal(number)} Test",
        MatchFormat.T20 => $"{Ordinal(number)} T20",
        _ => $"{Ordinal(number)} match",
    };

    /// <summary>
    /// Works out the series score from the finished matches. A win counts for the winner; a tie, a draw (Tests) and a no result / abandoned
    /// match count for nobody. The series is decided when one side has more wins than the other can still reach, or no match is left.
    /// </summary>
    public static SeriesStanding Standing(int totalMatches, Guid teamA, string aShort, Guid teamB, string bShort, IEnumerable<SeriesResult> results)
    {
        int a = 0, b = 0, ties = 0, draws = 0, nr = 0;
        foreach (var r in results)
        {
            switch (r.ResultType)
            {
                case MatchResultType.Win when r.WinnerTeamId == teamA: a++; break;
                case MatchResultType.Win when r.WinnerTeamId == teamB: b++; break;
                case MatchResultType.Tie: ties++; break;
                case MatchResultType.Draw: draws++; break;
                case MatchResultType.NoResult or MatchResultType.Abandoned: nr++; break;
            }
        }
        var played = a + b + ties + draws + nr;
        var remaining = Math.Max(0, totalMatches - played);
        var decided = remaining == 0 || a > b + remaining || b > a + remaining;
        var (hi, lo) = (Math.Max(a, b), Math.Min(a, b));
        var leader = a > b ? aShort : bShort;
        string text;
        if (played == 0) text = $"{totalMatches}-match series";
        else if (a == b) text = remaining == 0 ? $"Series drawn {a}-{b}" : $"Series level {a}-{b}";
        else if (decided) text = remaining == 0 ? $"{leader} won the series {hi}-{lo}" : $"{leader} win the series {hi}-{lo}";
        else text = $"{leader} lead {hi}-{lo}";
        return new SeriesStanding(a, b, ties, draws, nr, played, remaining, decided, text);
    }
}
