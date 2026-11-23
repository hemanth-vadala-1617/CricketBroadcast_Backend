namespace CricketStream.Application.Features.Feed;

/// <summary>A scorecard as a data provider reports it, already turned into plain figures (no provider JSON beyond this point).</summary>
public sealed class FeedScorecard
{
    public string MatchName { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public bool Ended { get; init; }
    public List<FeedInnings> Innings { get; init; } = new();
    /// <summary>Requests used today and the daily limit, when the provider says (the free plan allows 100).</summary>
    public int? HitsToday { get; init; }
    public int? HitsLimit { get; init; }
}

public sealed class FeedInnings
{
    /// <summary>As the provider names it, e.g. "India Inning 1".</summary>
    public string Name { get; init; } = string.Empty;
    public int? Runs { get; init; }
    public int? Wickets { get; init; }
    /// <summary>Overs as on a scoreboard, "12.3".</summary>
    public string? Overs { get; init; }
    public int? Extras { get; init; }
    public List<FeedBatter> Batters { get; init; } = new();
    public List<FeedBowler> Bowlers { get; init; } = new();
}

public sealed record FeedBatter(string Name, int Runs, int Balls, int Fours, int Sixes, string DismissalText);
public sealed record FeedBowler(string Name, string Overs, int Maidens, int Runs, int Wickets);

/// <summary>A match's details as the provider has them (match_info): who plays, where, which format, the toss.</summary>
public sealed class FeedMatchInfo
{
    public string Id { get; init; } = string.Empty;
    /// <summary>"New Zealand vs India, 1st Test, India tour of New Zealand 2026": home side first, then the series after the commas.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>"test", "odi", "t20" (missing for some matches).</summary>
    public string MatchType { get; init; } = string.Empty;
    public string Venue { get; init; } = string.Empty;
    public DateTimeOffset? StartsAt { get; init; }
    public List<FeedTeam> Teams { get; init; } = new();
    public string? TossWinner { get; init; }
    /// <summary>"bat" or "bowl".</summary>
    public string? TossChoice { get; init; }
    public bool Started { get; init; }
    public bool Ended { get; init; }
}

public sealed record FeedTeam(string Name, string ShortName);

/// <summary>One side's squad (match_squad). Before the toss this is usually the whole touring party, not the XI.</summary>
public sealed record FeedSquadTeam(string Name, string ShortName, List<FeedSquadPlayer> Players);
/// <summary>Role as the provider words it: "Batsman", "Bowler", "Batting Allrounder", "WK-Batsman"...</summary>
public sealed record FeedSquadPlayer(string Name, string Role, string BattingStyle, string BowlingStyle);

/// <summary>A match the provider is covering now, so the scorer can pick it instead of typing its id.</summary>
public sealed record FeedMatchSummary(string Id, string Name, string Status, IReadOnlyList<string> Teams);

/// <summary>A provider call that failed in a way worth showing the scorer ("Invalid API key", "Daily limit reached"...).</summary>
public sealed class FeedException : Exception
{
    public FeedException(string message) : base(message) { }
}

/// <summary>
/// A cricket data provider. CricketData.org's free plan allows 100 "hits" a day: the score (match_info) costs 1, the full scorecard
/// (match_scorecard) costs 10, the list of current matches costs 1 (checked against the live API).
/// </summary>
public interface IFeedProvider
{
    string Name { get; }
    /// <summary>Full scorecard: every batter and bowler (10 hits).</summary>
    Task<FeedScorecard> GetScorecardAsync(string apiKey, string matchId, CancellationToken ct = default);
    /// <summary>Score only: runs, wickets and overs of each innings, no batters or bowlers (1 hit).</summary>
    Task<FeedScorecard> GetScoreAsync(string apiKey, string matchId, CancellationToken ct = default);
    /// <summary>Teams, venue, format, toss (match_info, 1 hit).</summary>
    Task<FeedMatchInfo> GetMatchInfoAsync(string apiKey, string matchId, CancellationToken ct = default);
    /// <summary>Both squads (match_squad, 10 hits).</summary>
    Task<List<FeedSquadTeam>> GetSquadAsync(string apiKey, string matchId, CancellationToken ct = default);
    Task<(List<FeedMatchSummary> Matches, int? HitsToday, int? HitsLimit)> CurrentMatchesAsync(string apiKey, CancellationToken ct = default);
}

/// <summary>Where the provider's API key is kept: configuration wins, otherwise a key saved from the scorer console.</summary>
public interface IFeedKeyStore
{
    string? Get();
    void Save(string? key);
    /// <summary>True when the key comes from configuration (it cannot be changed from the console then).</summary>
    bool FromConfiguration { get; }
}
