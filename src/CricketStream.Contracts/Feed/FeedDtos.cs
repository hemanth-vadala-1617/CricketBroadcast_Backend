using CricketStream.Contracts.Matches;

namespace CricketStream.Contracts.Feed;

/// <summary>The live data feed of one match, as the scorer console shows it. The API key itself is never sent back.</summary>
public class FeedSettingsDto {
    public string Provider { get; set; } = "CricketData.org";
    /// <summary>The provider's id of the match being followed (picked from its list of current matches).</summary>
    public string? FeedMatchId { get; set; }
    /// <summary>Auto-sync on: the server syncs by itself every AutoSyncMinutes while the match is live.</summary>
    public bool AutoSync { get; set; }
    public int AutoSyncMinutes { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    /// <summary>What the last sync did ("Synced India Inning 1 · 37/100 requests today", or why it failed).</summary>
    public string? Status { get; set; }
    public bool HasApiKey { get; set; }
    /// <summary>The key is set in the server configuration, so it cannot be changed from the console.</summary>
    public bool KeyFromConfiguration { get; set; }
}

public class FeedSettingsRequest {
    public string? FeedMatchId { get; set; }
    public bool AutoSync { get; set; }
    /// <summary>Null keeps the saved key; "" removes it; anything else replaces it.</summary>
    public string? ApiKey { get; set; }
}

public class FeedSyncResultDto {
    public MatchStateDto State { get; set; } = null!;
    public FeedSettingsDto Feed { get; set; } = null!;
    /// <summary>Provider names that match nobody in the squads (their figures were not written). Fix the names or the squads.</summary>
    public List<string> Unmatched { get; set; } = new();
    /// <summary>Players the feed named that no squad had: added to the squad (and created when new) by this sync.</summary>
    public List<string> AddedPlayers { get; set; } = new();
}

/// <summary>Create a match from the data feed: its teams, players, venue, squads and toss come from the provider.</summary>
public class FeedImportRequest {
    public string FeedMatchId { get; set; } = string.Empty;
    public Guid TournamentId { get; set; }
    /// <summary>Null = the tournament's default rules, else the usual rules for the feed's format (Test / ODI / T20).</summary>
    public Guid? MatchRulesId { get; set; }
    public Guid? OverlayThemeId { get; set; }
}

public class FeedImportResultDto {
    public MatchResponse Match { get; set; } = null!;
    public List<string> CreatedTeams { get; set; } = new();
    public List<string> CreatedPlayers { get; set; } = new();
    public int ReusedPlayers { get; set; }
    /// <summary>True when the playing XIs are known (squads of 11, or read from the scorecard), so the toss could be recorded.</summary>
    public bool PlayingXiKnown { get; set; }
    /// <summary>What is left to do by hand, in plain words ("Pick India's playing XI in Match setup"...).</summary>
    public List<string> Notes { get; set; } = new();
}

public class FeedKeyRequest { public string? ApiKey { get; set; } }

public class FeedMatchDto {
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public List<string> Teams { get; set; } = new();
}

public class FeedMatchListDto {
    public List<FeedMatchDto> Matches { get; set; } = new();
    public int? HitsToday { get; set; }
    public int? HitsLimit { get; set; }
}
