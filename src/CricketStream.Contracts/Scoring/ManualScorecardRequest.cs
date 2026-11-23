namespace CricketStream.Contracts.Scoring;

/// <summary>
/// "Edit scorecard": the figures the current innings SHOULD show, typed in (or read from a data feed). Every field is the full
/// number you want to see, not a change. Leave a field null (or a player out of the lists) to keep it as it is.
/// The server keeps the difference from the ball log, so balls scored afterwards add on top.
/// </summary>
public class ManualScorecardRequest {
    public int? Runs { get; set; }
    public int? Wickets { get; set; }
    /// <summary>Overs as on a scoreboard: "12.3" = 12 overs and 3 balls.</summary>
    public string? Overs { get; set; }
    public int? Extras { get; set; }

    public List<ManualBatterLine> Batters { get; set; } = new();
    public List<ManualBowlerLine> Bowlers { get; set; } = new();

    /// <summary>Who is at the crease / bowling after the edit (optional). Use them when a batter marked out needs replacing, or to put
    /// the players right after typing a whole scorecard in.</summary>
    public Guid? StrikerId { get; set; }
    public Guid? NonStrikerId { get; set; }
    public Guid? BowlerId { get; set; }

    public string? Reason { get; set; }
}

public class ManualBatterLine {
    public Guid PlayerId { get; set; }
    public int Runs { get; set; }
    public int Balls { get; set; }
    public int Fours { get; set; }
    public int Sixes { get; set; }
    /// <summary>True to mark him out by hand, false to clear a manual "out". A dismissal recorded on a ball cannot be changed here
    /// (undo or edit that ball instead).</summary>
    public bool? Out { get; set; }
    public string? DismissalText { get; set; }
}

public class ManualBowlerLine {
    public Guid PlayerId { get; set; }
    public string Overs { get; set; } = "0";
    public int Maidens { get; set; }
    public int Runs { get; set; }
    public int Wickets { get; set; }
}
