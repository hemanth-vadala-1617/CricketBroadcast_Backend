using System.Text.Json;
namespace CricketStream.Contracts.Matches;

/// <summary>The single payload pushed to every client (overlay, scorer, producer, public).
/// Clients render it verbatim and never compute cricket maths.</summary>
public class MatchStateDto {
    public Guid MatchId { get; set; }
    public long Version { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Format { get; set; } = string.Empty;
    public bool IsTest { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? ResultText { get; set; }
    public string? ResultType { get; set; }
    public string TournamentName { get; set; } = string.Empty;
    public string VenueName { get; set; } = string.Empty;
    public string? BackgroundUrl { get; set; }
    public ThemeDto Theme { get; set; } = new();
    public TeamLiteDto HomeTeam { get; set; } = new();
    public TeamLiteDto AwayTeam { get; set; } = new();
    public string? TossText { get; set; }
    public int BallsPerOver { get; set; } = 6;
    public int OversPerInnings { get; set; }

    public InningsStateDto? Innings { get; set; }
    public List<InningsSummaryDto> PreviousInnings { get; set; } = new();
    public List<InningsScorecardDto> Scorecard { get; set; } = new();

    /// <summary>Playing XI of both teams, for the pre-match player-intro graphic.</summary>
    public LineupsDto Lineups { get; set; } = new();
    public ReviewsDto Reviews { get; set; } = new();
    public SubstitutionsDto Substitutions { get; set; } = new();

    public LastBallDto? LastBall { get; set; }

    /// <summary>The last five balls of the current innings (newest last), so a scorer can pick one to fix.</summary>
    public List<RecentBallDto> RecentBalls { get; set; } = new();

    /// <summary>Set when this match is part of a series: "2nd ODI" and the series score, for the scorebug.</summary>
    public SeriesInfoDto? Series { get; set; }

    /// <summary>The batter who has just been dismissed (the last ball of the current innings was a wicket, or a batter was marked out
    /// in the manual scorecard), with his final figures, for the IPL-style "OUT" card. Id is new for every dismissal.</summary>
    public OutBatterDto? LastDismissal { get; set; }

    /// <summary>The stoppage in progress (strategic timeout, drinks break, lunch...), or null while play is on.</summary>
    public BreakDto? Break { get; set; }

    /// <summary>Milestones reached ON THE LAST BALL (a fifty, a hundred, a maiden over, a five-wicket haul). Each has an id that is new
    /// for every occurrence, so the overlay shows each once. Empty most of the time.</summary>
    public List<MilestoneDto> Milestones { get; set; } = new();

    /// <summary>The most recent penalty award (runs added without a ball). The overlay shows a burst for each new one.</summary>
    public LastPenaltyDto? LastPenalty { get; set; }
    public List<OverTimelineDto> Timeline { get; set; } = new();
    public List<InningsOversDto> OverComparison { get; set; } = new();
    /// <summary>An automatic win estimate for the side chasing in a limited-overs match; Available is false otherwise.</summary>
    public WinEstimateDto WinEstimate { get; set; } = new();

    public TestClockDto? TestClock { get; set; }
    public WinProbabilityDto WinProbability { get; set; } = new();
    public Dictionary<string, GraphicVisibilityDto> Graphics { get; set; } = new();

    public MatchActionsDto Actions { get; set; } = new();
}

public class ThemeDto {
    public string PrimaryColor { get; set; } = "#0f6b4f";
    public string SecondaryColor { get; set; } = "#7a1fa2";
    public string AccentColor { get; set; } = "#ffd400";
    public string? LogoUrl { get; set; }
    public string? WatermarkUrl { get; set; }
    public string? WatermarkText { get; set; }
    public bool UseTeamColors { get; set; }
}

public class TeamLiteDto {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string? LogoUrl { get; set; }
    public string? PrimaryColor { get; set; }
    public string? SecondaryColor { get; set; }
}

public class InningsStateDto {
    public Guid InningsId { get; set; }
    public int InningsNumber { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsFollowOn { get; set; }
    public TeamLiteDto BattingTeam { get; set; } = new();
    public TeamLiteDto BowlingTeam { get; set; } = new();
    public int Runs { get; set; }
    public int Wickets { get; set; }
    public string Overs { get; set; } = "0.0";
    public int LegalBalls { get; set; }
    public decimal CurrentRunRate { get; set; }
    public int Extras { get; set; }
    public int? Target { get; set; }
    public int? RunsRequired { get; set; }
    public int? BallsRemaining { get; set; }
    public decimal? RequiredRunRate { get; set; }
    public decimal ProjectedScore { get; set; }
    public string? LeadText { get; set; }      // "BAN lead by 157 runs" / "need 24 runs from 18 balls"
    public int? LeadRuns { get; set; }          // positive = batting side leads (Test)
    public PartnershipDto Partnership { get; set; } = new();
    /// <summary>Balls of this innings that have a shot or pitch position entered.</summary>
    public List<ShotDto> Shots { get; set; } = new();
    /// <summary>What each batter has done against each bowler in this innings, for the head-to-head card.</summary>
    public List<MatchupDto> Matchups { get; set; } = new();
    public bool FreeHit { get; set; }
    public bool Powerplay { get; set; }
    public PowerSurgeDto? PowerSurge { get; set; }   // null when the rules have no Power Surge
    public bool NewBallDue { get; set; }
    public bool IsSuperOver { get; set; }
    public bool IsDls { get; set; }                  // overs and/or target were revised (rain, DLS)
    public int OversLimit { get; set; }              // overs this innings is limited to (0 = unlimited)
    public int DeadBalls { get; set; }               // dead balls called in this innings; a change flashes DEAD BALL on the overlay
    public bool HasManualFigures { get; set; }       // some figures of this innings were typed in by hand (Edit scorecard / data feed)
    /// <summary>Runs and wickets in the last five overs bowled (the current over included), for the "LAST 5 OVERS 25/1" tile.</summary>
    public RecentOversDto LastFiveOvers { get; set; } = new();
    public BatterDto? Striker { get; set; }
    public BatterDto? NonStriker { get; set; }
    public BowlerDto? Bowler { get; set; }
}

public class PartnershipDto {
    public int Runs { get; set; } public int Balls { get; set; }
    /// <summary>The two batters now together and what each has scored in THIS partnership.</summary>
    public List<PartnerShareDto> Batters { get; set; } = new();
}
public class PartnerShareDto { public Guid PlayerId { get; set; } public string Name { get; set; } = string.Empty; public string ShortName { get; set; } = string.Empty; public int Runs { get; set; } public int Balls { get; set; } }

/// <summary>One ball with a shot and/or pitch position entered, for the wagon wheel and the pitch map.</summary>
public class ShotDto {
    public Guid BallId { get; set; }
    public Guid BatterId { get; set; } public string BatterName { get; set; } = string.Empty;
    public Guid BowlerId { get; set; } public string BowlerName { get; set; } = string.Empty;
    public int Runs { get; set; }
    public string Kind { get; set; } = string.Empty;   // Dot, Runs, Four, Six, Wicket
    public int? ShotX { get; set; } public int? ShotY { get; set; }
    public int? PitchX { get; set; } public int? PitchY { get; set; }
}
/// <summary>One batter against one bowler in one innings.</summary>
public class MatchupDto {
    public Guid BatterId { get; set; } public string BatterName { get; set; } = string.Empty; public string BatterShortName { get; set; } = string.Empty;
    public Guid BowlerId { get; set; } public string BowlerName { get; set; } = string.Empty; public string BowlerShortName { get; set; } = string.Empty;
    public int Runs { get; set; } public int Balls { get; set; } public int Dots { get; set; } public int Fours { get; set; } public int Sixes { get; set; }
    /// <summary>Times this bowler got this batter out.</summary>
    public int Outs { get; set; }
    /// <summary>The balls, oldest first (the last twelve).</summary>
    public List<BallChipDto> Chips { get; set; } = new();
}
/// <summary>The chasing side's chance of winning, worked out from the runs needed, balls left and wickets in hand.</summary>
public class WinEstimateDto {
    public bool Available { get; set; }
    public string BattingShortName { get; set; } = string.Empty; public string BowlingShortName { get; set; } = string.Empty;
    /// <summary>Batting (chasing) side's chance, 0..100.</summary>
    public int BattingPercent { get; set; }
    /// <summary>The batting side's chance at the start and after each over, so the card can draw how it moved.</summary>
    public List<int> History { get; set; } = new();
}
/// <summary>Runs and wickets in each over of one innings, for the over-by-over comparison.</summary>
public class InningsOversDto {
    public int InningsNumber { get; set; } public string TeamShortName { get; set; } = string.Empty; public string Color { get; set; } = string.Empty;
    public List<OverPointDto> Overs { get; set; } = new();
}
public class OverPointDto { public int Over { get; set; } public int Runs { get; set; } public int Wickets { get; set; } }

public class PowerSurgeDto {
    public bool Active { get; set; }           // the surge overs are being bowled now
    public bool Used { get; set; }             // it has been taken (active or finished)
    public bool CanStart { get; set; }         // between overs, in the allowed window, not taken yet
    public bool CanCancel { get; set; }        // just started (or still waiting for the next over), nothing bowled in it yet
    public bool Pending { get; set; }          // started in the middle of an over: it begins with the next over
    public int EarliestOver { get; set; }      // the window it may be started in
    public int LatestOver { get; set; }
    public int NextStartOver { get; set; }     // the over a surge started right now would begin at
    public int StartOver { get; set; }         // the over it began at (0 = not taken)
    public int Overs { get; set; }             // length of the block
    public int OversLeft { get; set; }         // overs of it still to bowl while active
}

public class BatterDto {
    public Guid PlayerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public int Runs { get; set; }
    public int Balls { get; set; }
    public int Fours { get; set; }
    public int Sixes { get; set; }
    public decimal StrikeRate { get; set; }
    public bool OnStrike { get; set; }
    // Used by the "new batter" introduction card.
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public int JerseyNumber { get; set; }
    public string BattingStyle { get; set; } = string.Empty;
    public BatterCareerDto? Career { get; set; }
}
public class BatterCareerDto {
    public string Label { get; set; } = string.Empty;
    public int? Matches { get; set; }
    public int? Runs { get; set; }
    public decimal? Average { get; set; }
    public decimal? StrikeRate { get; set; }
    public int? Fifties { get; set; }
    public int? Hundreds { get; set; }
}

public class BowlerDto {
    public Guid PlayerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public string Overs { get; set; } = "0.0";
    public int Maidens { get; set; }
    public int Runs { get; set; }
    public int Wickets { get; set; }
    public decimal Economy { get; set; }
}

public class InningsSummaryDto {
    public int InningsNumber { get; set; }
    public string TeamShortName { get; set; } = string.Empty;
    public int Runs { get; set; }
    public int Wickets { get; set; }
    public string Overs { get; set; } = "0.0";
    public bool IsDeclared { get; set; }
    public string Text { get; set; } = string.Empty;  // "1st Inng.: 198-10"
}

public class BreakDto {
    public string Kind { get; set; } = string.Empty;     // StrategicTimeout, DrinksBreak, InjuryBreak, RainDelay, BadLight, WetOutfield, Lunch, Tea, Stumps, Other
    public string Label { get; set; } = string.Empty;    // "Strategic timeout"
    public int PlannedSeconds { get; set; }              // 0 = open-ended
    public int ElapsedSeconds { get; set; }              // how long it has lasted when this state was built (clients add the time since they received it)
}

public class RecentOversDto {
    public int Overs { get; set; }
    public int Runs { get; set; }
    public int Wickets { get; set; }
}

public class SeriesInfoDto {
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    /// <summary>"2nd ODI" (empty when the match has no number).</summary>
    public string MatchLabel { get; set; } = string.Empty;
    public int TotalMatches { get; set; }
    public int HomeWins { get; set; }
    public int AwayWins { get; set; }
    /// <summary>"IND lead 1-0", "Series level 1-1"...</summary>
    public string ScoreText { get; set; } = string.Empty;
}

public class OutBatterDto {
    public string Id { get; set; } = string.Empty;
    public Guid PlayerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public int Runs { get; set; }
    public int Balls { get; set; }
    public int Fours { get; set; }
    public int Sixes { get; set; }
    public decimal StrikeRate { get; set; }
    public string DismissalText { get; set; } = string.Empty;
    /// <summary>"85-3 (10.2)": the score when he was out, or empty when not known (a manual entry).</summary>
    public string FallOfWicket { get; set; } = string.Empty;
    public string? BowlerName { get; set; }
}

public class MilestoneDto {
    public string Id { get; set; } = string.Empty;       // ballId + kind + value: unique per occurrence
    public string Kind { get; set; } = string.Empty;     // Runs (batter reached Value), Maiden, FourWickets, FiveWickets
    public int Value { get; set; }                       // Runs: 50, 100, 150...; FiveWickets: wickets taken; Maiden: maidens so far
    public Guid PlayerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public string Detail { get; set; } = string.Empty;   // "104 (61) 9x4 4x6" / "1-0-6-0"  / "5-24 (3.4)"
}

public class LastBallDto {
    public Guid BallId { get; set; }
    public string Label { get; set; } = string.Empty; // "0", "4", "W", "WD", "NB+2"
    public string Kind { get; set; } = string.Empty;  // Dot, Runs, Four, Six, Wicket, Wide, NoBall, Bye, LegBye
    public int Runs { get; set; }
    public int? SixDistance { get; set; }            // metres the six travelled, when the scorer has entered it
    public int? ShotX { get; set; } public int? ShotY { get; set; } public int? PitchX { get; set; } public int? PitchY { get; set; }   // placement entered for this ball
    public int SixStreak { get; set; }
    public string? DuckType { get; set; }            // when the batter dismissed on this ball has no runs: Duck, Golden (out to the first ball he faced) or Diamond (out without facing a ball)
    public string? DuckName { get; set; }            // that batter's name
    public int FourStreak { get; set; }              // fours in a row by this batter ending with this ball (0 unless it was a four)
    public int WicketStreak { get; set; }            // wickets in a row by this bowler ending with this ball (3 = hat-trick; 0 unless it was a bowler's wicket)               // sixes in a row by this batter ending with this ball (0 unless it was a six)
}

public class OverTimelineDto {
    public int OverNumber { get; set; }
    public string BowlerName { get; set; } = string.Empty;
    public int Runs { get; set; }
    public int Wickets { get; set; }
    public int LegalBalls { get; set; }
    public bool IsCompleted { get; set; }
    public List<BallChipDto> Balls { get; set; } = new();
}

public class RecentBallDto {
    public Guid BallId { get; set; }
    public string Label { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Batter { get; set; } = string.Empty;
    public string Bowler { get; set; } = string.Empty;
    public string Over { get; set; } = string.Empty;
}

public class BallChipDto {
    public string Label { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
}

public class TestClockDto {
    public int Day { get; set; }
    public int Session { get; set; }
    public string OversLeftToday { get; set; } = "0.0";
    public int OversLostToday { get; set; }
    /// <summary>Today's sessions (1..sessions per day): what was scored in each, for the session summary graphic.</summary>
    public List<SessionFiguresDto> Sessions { get; set; } = new();
}

public class SessionFiguresDto {
    public int Session { get; set; }
    public int Runs { get; set; }
    public int Wickets { get; set; }
    public int LegalBalls { get; set; }
    public string Overs { get; set; } = "0.0";
    public decimal RunRate { get; set; }
    /// <summary>The session in progress now.</summary>
    public bool IsCurrent { get; set; }
    /// <summary>A ball has been bowled in it (or it is the current one).</summary>
    public bool Started { get; set; }
}

public class WinProbabilityDto {
    public int Home { get; set; }
    public int Draw { get; set; }
    public int Away { get; set; }
}

public class GraphicVisibilityDto {
    public bool IsVisible { get; set; }
    public JsonElement? Payload { get; set; }
}

/// <summary>What the scorer UI is allowed/required to do next.</summary>
public class MatchActionsDto {
    public bool CanRecordToss { get; set; }
    public bool CanStartMatch { get; set; }
    public bool CanStartInnings { get; set; }
    public bool AwaitingNewBatter { get; set; }
    public bool AwaitingNewBowler { get; set; }
    public bool CanScoreBall { get; set; }
    public bool CanUndo { get; set; }
    public bool InningsOver { get; set; }
    public bool CanDeclare { get; set; }
    public bool FollowOnAvailable { get; set; }
    public int FollowOnLead { get; set; }                  // first-innings runs minus second-innings runs (what the follow-on rule looks at)
    public bool CanStartSuperOver { get; set; }            // a limited-overs match that ended tied
    public bool CanReviseTarget { get; set; }              // a limited-overs innings is under way: rain-reduced overs / DLS target can be entered
    public bool CanComplete { get; set; }
    public List<Guid> RetiredHurtIds { get; set; } = new();   // batters who retired hurt in this innings and may come back
    public List<Guid> AbsentHurtIds { get; set; } = new();    // batting-side players who cannot bat in this innings
    public Guid? NextBattingTeamId { get; set; }
    public List<PlayerLiteDto> AvailableBatters { get; set; } = new();
    public List<PlayerLiteDto> EligibleBowlers { get; set; } = new();
    public List<PlayerLiteDto> BattingXI { get; set; } = new();
    public List<PlayerLiteDto> FieldingXI { get; set; } = new();
}

public class PlayerLiteDto {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public bool IsWicketKeeper { get; set; }
}

public class InningsScorecardDto {
    public int InningsNumber { get; set; }
    public TeamLiteDto BattingTeam { get; set; } = new();
    public int Runs { get; set; }
    public int Wickets { get; set; }
    public string Overs { get; set; } = "0.0";
    public int Extras { get; set; }
    public decimal RunRate { get; set; }
    public string ExtrasText { get; set; } = string.Empty; // "(b 4, lb 2, w 5, nb 1)"
    public bool IsCompleted { get; set; }
    public List<BatterLineDto> Batting { get; set; } = new();
    public List<BowlerLineDto> Bowling { get; set; } = new();
    public List<FallOfWicketDto> FallOfWickets { get; set; } = new();
    public List<string> YetToBat { get; set; } = new();
    public List<string> AbsentHurt { get; set; } = new();
    public bool IsSuperOver { get; set; }
    public bool IsFollowOn { get; set; }
    public bool IsDls { get; set; }
}

public class BatterLineDto {
    public Guid PlayerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsCaptain { get; set; }
    public bool IsWicketKeeper { get; set; }
    public int Runs { get; set; }
    public int Balls { get; set; }
    public int Fours { get; set; }
    public int Sixes { get; set; }
    public decimal StrikeRate { get; set; }
    public string Status { get; set; } = string.Empty;   // batting, not out, out, retired hurt
    public string DismissalText { get; set; } = string.Empty;
    /// <summary>Marked out by hand in the manual scorecard (true), rather than on a ball (that one can only be undone/edited).</summary>
    public bool OutByHand { get; set; }
}

public class BowlerLineDto {
    public Guid PlayerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Overs { get; set; } = "0.0";
    public int Maidens { get; set; }
    public int Runs { get; set; }
    public int Wickets { get; set; }
    public int Wides { get; set; }
    public int NoBalls { get; set; }
    public decimal Economy { get; set; }
}

public class FallOfWicketDto {
    public int WicketNumber { get; set; }
    public int Score { get; set; }
    public string Overs { get; set; } = string.Empty;
    public string BatterName { get; set; } = string.Empty;
}

public class LineupsDto {
    public LineupDto Home { get; set; } = new();
    public LineupDto Away { get; set; } = new();
}

public class LineupDto {
    public TeamLiteDto Team { get; set; } = new();
    public List<LineupPlayerDto> Players { get; set; } = new();
    /// <summary>Substitutes on the bench (named in the squad but not in the XI), who could come on as an Impact player.</summary>
    public List<LineupPlayerDto> Bench { get; set; } = new();
}

public class LineupPlayerDto {
    public Guid PlayerId { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public bool IsCaptain { get; set; }
    public bool IsWicketKeeper { get; set; }
    public int BattingOrder { get; set; }
    public string Role { get; set; } = string.Empty;
    /// <summary>Short phrases from the player's profile, for the introduction card.</summary>
    public List<string> Strengths { get; set; } = new();
    public List<string> Weaknesses { get; set; } = new();
    public int JerseyNumber { get; set; }
    public string BattingStyle { get; set; } = string.Empty;
    public string BowlingStyle { get; set; } = string.Empty;
    /// <summary>Career figures from the player's profile (each may be empty), for the introduction card.</summary>
    public string CareerLabel { get; set; } = string.Empty;
    public int? CareerMatches { get; set; }
    public int? CareerRuns { get; set; }
    public decimal? CareerAverage { get; set; }
    public decimal? CareerStrikeRate { get; set; }
    public int? CareerHundreds { get; set; }
}
public class LastPenaltyDto {
    public Guid Id { get; set; }     // changes with every penalty, so clients can tell a NEW one from one they have already shown
    public int Runs { get; set; }
}