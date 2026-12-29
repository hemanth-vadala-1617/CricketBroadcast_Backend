using CricketStream.Domain.Common;
using CricketStream.Domain.Enums;
namespace CricketStream.Domain.Entities;
public class Tournament : BaseEntity {
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string Season { get; set; } = string.Empty;
    public MatchFormat Format { get; set; }
    public DateTimeOffset StartDate { get; set; }
    public DateTimeOffset EndDate { get; set; }
    public string? LogoUrl { get; set; }
    public string Status { get; set; } = "Upcoming";
    public string? Description { get; set; }
    public Guid? DefaultMatchRulesId { get; set; }
    public Guid? OverlayThemeId { get; set; }

    // A bilateral series: two teams, a set number of matches; the series score comes from the results of its matches.
    public CompetitionKind Kind { get; set; } = CompetitionKind.Tournament;
    public int? SeriesMatches { get; set; }
    public Guid? SeriesTeamAId { get; set; }
    public Guid? SeriesTeamBId { get; set; }
    // How many matches of each format the series has (Tests, then ODIs, then T20s); SeriesMatches is their total. All null = a one-format series.
    public int? SeriesTests { get; set; }
    public int? SeriesOdis { get; set; }
    public int? SeriesT20s { get; set; }
}
