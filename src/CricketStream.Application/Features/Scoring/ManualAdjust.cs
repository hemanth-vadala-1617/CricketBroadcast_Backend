using CricketStream.Domain.Entities;
using CricketStream.Domain.Enums;

namespace CricketStream.Application.Features.Scoring;

/// <summary>
/// Reads the manual corrections (<see cref="ScoreAdjustment"/>) of an innings. The SAME numbers are applied by the scoring engine
/// (InningsWork: totals, all out, bowler quotas, end of over, innings end) and by the state builder (what everyone sees), so the two
/// can never disagree.
/// </summary>
public static class ManualAdjust
{
    public static ScoreAdjustment? Team(IEnumerable<ScoreAdjustment> rows) => rows.FirstOrDefault(r => r.Kind == AdjustmentKind.Team);
    public static ScoreAdjustment? Batter(IEnumerable<ScoreAdjustment> rows, Guid id) => rows.FirstOrDefault(r => r.Kind == AdjustmentKind.Batter && r.PlayerId == id);
    public static ScoreAdjustment? Bowler(IEnumerable<ScoreAdjustment> rows, Guid id) => rows.FirstOrDefault(r => r.Kind == AdjustmentKind.Bowler && r.PlayerId == id);

    /// <summary>Legal balls added (or taken off) by hand. Not 0 means over boundaries follow the innings total, not the Over rows.</summary>
    public static int TeamBalls(IEnumerable<ScoreAdjustment> rows) => Team(rows)?.Balls ?? 0;

    /// <summary>Batters marked out by hand (no ball records their dismissal).</summary>
    public static IEnumerable<ScoreAdjustment> ManualOuts(IEnumerable<ScoreAdjustment> rows) =>
        rows.Where(r => r.Kind == AdjustmentKind.Batter && r.ManualOut);

    /// <summary>A row that changes nothing can be deleted.</summary>
    public static bool IsEmpty(ScoreAdjustment r) =>
        r.Runs == 0 && r.Balls == 0 && r.Fours == 0 && r.Sixes == 0 && r.Wickets == 0 && r.Maidens == 0 && r.Extras == 0 && !r.ManualOut;
}
