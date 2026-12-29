namespace CricketStream.Contracts.Master;

public class VenueDto {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public int Capacity { get; set; }
    public string Timezone { get; set; } = "UTC";
    public string? LogoUrl { get; set; }
    public string? GroundImageUrl { get; set; }
}
public class TournamentDto {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string Season { get; set; } = string.Empty;
    public string Format { get; set; } = "T20";
    public DateTimeOffset StartDate { get; set; }
    public DateTimeOffset EndDate { get; set; }
    public string? LogoUrl { get; set; }
    public string Status { get; set; } = "Upcoming";
    public string? Description { get; set; }
    public Guid? DefaultMatchRulesId { get; set; }
    public Guid? OverlayThemeId { get; set; }

    /// <summary>"Tournament" (many teams) or "Series" (two teams, SeriesMatches matches).</summary>
    public string Kind { get; set; } = "Tournament";
    public int? SeriesMatches { get; set; }
    public Guid? SeriesTeamAId { get; set; }
    public Guid? SeriesTeamBId { get; set; }
    /// <summary>How many Tests, ODIs and T20s the series has (SeriesMatches is their total). All empty = a one-format series.</summary>
    public int? SeriesTests { get; set; }
    public int? SeriesOdis { get; set; }
    public int? SeriesT20s { get; set; }
    /// <summary>Read only: the series score so far (null for a tournament). Ignored when saving.</summary>
    public SeriesStandingDto? Standing { get; set; }
}
public class SeriesStandingDto {
    public string TeamAShortName { get; set; } = string.Empty;
    public string TeamBShortName { get; set; } = string.Empty;
    public int TeamAWins { get; set; }
    public int TeamBWins { get; set; }
    public int Ties { get; set; }
    public int Draws { get; set; }
    public int NoResults { get; set; }
    public int Played { get; set; }
    public int Remaining { get; set; }
    public bool Decided { get; set; }
    /// <summary>"IND lead 2-1", "Series level 1-1", "AUS won the series 3-0", "3-match series".</summary>
    public string Text { get; set; } = string.Empty;
}
public class MatchRulesDto {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsTest { get; set; }
    public int BallsPerOver { get; set; } = 6;
    public int OversPerInnings { get; set; } = 20;
    public int MaxOversPerBowler { get; set; } = 4;
    public int PowerplayOvers { get; set; } = 6;
    public int WideRuns { get; set; } = 1;
    public int NoBallRuns { get; set; } = 1;
    public bool FreeHitEnabled { get; set; } = true;
    public bool FollowOnEnabled { get; set; }
    public int InningsPerSide { get; set; } = 1;
    public int Days { get; set; } = 1;
    public int OversPerDay { get; set; }
    public int SessionsPerDay { get; set; } = 1;
    public int NewBallAfterOvers { get; set; }
    public int FollowOnMargin { get; set; } = 200;
    public bool PowerSurgeEnabled { get; set; }
    public int PowerSurgeOvers { get; set; } = 2;
    public int PowerSurgeFromOver { get; set; } = 11;
    public int PowerSurgeToOver { get; set; } = 16;
}
public class OverlayThemeDto {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string PrimaryColor { get; set; } = "#0f6b4f";
    public string SecondaryColor { get; set; } = "#7a1fa2";
    public string AccentColor { get; set; } = "#ffd400";
    public string? BackgroundUrl { get; set; }
    public string? LogoUrl { get; set; }
    public string? WatermarkUrl { get; set; }
    public string? WatermarkText { get; set; }
    public bool UseTeamColors { get; set; }
}
