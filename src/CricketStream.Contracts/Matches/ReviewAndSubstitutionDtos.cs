namespace CricketStream.Contracts.Matches;

// ---- requests ----
public class StartReviewRequest {
    /// <summary>The side that asked for the review (one of the two teams).</summary>
    public Guid TeamId { get; set; }
    /// <summary>LBW, Caught behind, Run out, Stumping or Other.</summary>
    public string Kind { get; set; } = "LBW";
    /// <summary>The batter the decision is about (optional).</summary>
    public Guid? BatterId { get; set; }
}
public class ReviewStageRequest { public int Stage { get; set; } }
public class DecideReviewRequest {
    /// <summary>"Out" or "Not out": what stands after the review.</summary>
    public string FinalCall { get; set; } = "Out";
    /// <summary>"Overturned", "Upheld" (the review is lost) or "Umpire's call" (the review is kept).</summary>
    public string Outcome { get; set; } = "Upheld";
}
public class SubstitutionRequest {
    public Guid TeamId { get; set; }
    /// <summary>Impact, Concussion or Fielder.</summary>
    public string Kind { get; set; } = "Impact";
    /// <summary>The player going out of the XI (not needed for a substitute fielder).</summary>
    public Guid? OutPlayerId { get; set; }
    /// <summary>The player coming in: a bench player, or anyone from the player list who is not in the squad yet.</summary>
    public Guid InPlayerId { get; set; }
    /// <summary>Put the Impact player card on air straight away.</summary>
    public bool ShowOnAir { get; set; } = true;
}
public class CreateSeriesMatchesRequest {
    /// <summary>The ground for the new matches (the first venue when empty). It can be changed on each match later.</summary>
    public Guid? VenueId { get; set; }
}

// ---- what the overlay and the consoles read ----
public class ReviewsDto {
    /// <summary>The latest review, in progress or decided (null before the first one).</summary>
    public ReviewDto? Current { get; set; }
    /// <summary>Reviews left for each side in the current innings.</summary>
    public List<TeamReviewsDto> Teams { get; set; } = new();
}
public class ReviewDto {
    public Guid Id { get; set; }
    public Guid TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public string TeamShortName { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string? BatterName { get; set; }
    public string? BowlerName { get; set; }
    public string OverText { get; set; } = string.Empty;
    public int InningsNumber { get; set; }
    /// <summary>The checks for this kind of review, in order, and the one being looked at now.</summary>
    public List<string> Steps { get; set; } = new();
    public int Stage { get; set; }
    public bool IsDecided { get; set; }
    public string? FinalCall { get; set; }
    public string? Outcome { get; set; }
    public bool ReviewLost { get; set; }
}
public class TeamReviewsDto {
    public Guid TeamId { get; set; }
    public string ShortName { get; set; } = string.Empty;
    public int Left { get; set; }
    public int Total { get; set; }
}
public class SubstitutionsDto {
    /// <summary>Newest first.</summary>
    public List<SubstitutionDto> Items { get; set; } = new();
    /// <summary>Impact players each side may still use (limited-overs matches only).</summary>
    public List<TeamImpactDto> Impact { get; set; } = new();
}
public class SubstitutionDto {
    public Guid Id { get; set; }
    public Guid TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public string TeamShortName { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public SubstitutePlayerDto? Out { get; set; }
    public SubstitutePlayerDto In { get; set; } = new();
    public string OverText { get; set; } = string.Empty;
    public int InningsNumber { get; set; }
}
public class SubstitutePlayerDto {
    public Guid PlayerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public string Role { get; set; } = string.Empty;
}
public class TeamImpactDto {
    public Guid TeamId { get; set; }
    public string ShortName { get; set; } = string.Empty;
    public int Left { get; set; }
}
