using CricketStream.Domain.Common;
using CricketStream.Domain.Enums;
namespace CricketStream.Domain.Entities;

/// <summary>
/// A manual correction to an innings, entered as figures instead of balls (the "Edit scorecard" screen, or a live data feed).
/// It is stored as a DIFFERENCE from what the ball log says, never as the typed number: the ball log stays the source of truth,
/// and balls scored after the edit simply add on top. So the scorer can switch between typing figures and scoring ball by ball
/// at any time, in the middle of an over if need be.
/// One row per innings for the team totals (Kind = Team, PlayerId = Guid.Empty), and one per batter / bowler that was edited.
/// </summary>
public class ScoreAdjustment : BaseEntity {
    public Guid InningsId { get; set; }
    public AdjustmentKind Kind { get; set; }
    public Guid PlayerId { get; set; }            // Guid.Empty for the team row

    public int Runs { get; set; }                 // team runs / batter runs / runs conceded by the bowler
    public int Balls { get; set; }                // team legal balls / balls faced / legal balls bowled
    public int Fours { get; set; }
    public int Sixes { get; set; }
    public int Wickets { get; set; }              // team wickets / bowler wickets
    public int Maidens { get; set; }
    public int Extras { get; set; }               // team extras (already part of Runs)

    /// <summary>The batter was marked out by hand (no ball records it). DismissalText says how ("c Smith b Starc").</summary>
    public bool ManualOut { get; set; }
    public string? DismissalText { get; set; }
    public DateTimeOffset? OutAt { get; set; }

    public Innings Innings { get; set; } = null!;
}
