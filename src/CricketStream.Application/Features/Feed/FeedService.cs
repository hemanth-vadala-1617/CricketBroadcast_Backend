using System.Text.Json;
using CricketStream.Application.Common;
using CricketStream.Application.Features.Matches;
using CricketStream.Application.Features.Scoring;
using CricketStream.Application.Interfaces;
using CricketStream.Contracts.Feed;
using CricketStream.Contracts.Matches;
using CricketStream.Domain.Entities;
using CricketStream.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CricketStream.Application.Features.Feed;

/// <summary>How often auto-sync runs (Feed:AutoSyncMinutes, default 3 minutes: about 70 requests for a T20, inside the free 100 a day).</summary>
public sealed record FeedOptions(int AutoSyncMinutes = 3);

public interface IFeedService {
    Task<FeedSettingsDto?> GetAsync(Guid matchId);
    Task<Result<FeedSettingsDto>> SaveAsync(Guid matchId, FeedSettingsRequest request);
    /// <summary>
    /// Reads the provider and writes it into the innings in progress through the manual-scorecard path. full = false: the score only
    /// (runs, wickets, overs; 1 request on the free plan). full = true: the whole scorecard with batters and bowlers (10 requests).
    /// </summary>
    Task<Result<FeedSyncResultDto>> SyncAsync(Guid matchId, string userId, bool full = false);
    Task<Result<FeedMatchListDto>> CurrentMatchesAsync();
}

/// <summary>
/// The live data feed. "Sync now" (or auto-sync, when switched on) reads the provider's scorecard and writes it as figures typed by hand,
/// so ball-by-ball scoring and manual edits keep working in between: the next sync simply sets the figures to the provider's again.
/// </summary>
public class FeedService : IFeedService {
    private readonly ICricketDbContext _db;
    private readonly IFeedProvider _provider;
    private readonly IFeedKeyStore _keys;
    private readonly IMatchStateService _state;
    private readonly IManualScorecardService _manual;
    private readonly int _autoMinutes;

    public FeedService(ICricketDbContext db, IFeedProvider provider, IFeedKeyStore keys, IMatchStateService state, IManualScorecardService manual, FeedOptions options) {
        _db = db; _provider = provider; _keys = keys; _state = state; _manual = manual;
        _autoMinutes = Math.Clamp(options.AutoSyncMinutes, 1, 60);
    }

    private FeedSettingsDto Dto(Match m) => new() {
        Provider = _provider.Name, FeedMatchId = m.FeedMatchId, AutoSync = m.FeedEnabled, AutoSyncMinutes = _autoMinutes,
        LastSyncAt = m.FeedLastSyncAt, Status = m.FeedStatus, HasApiKey = !string.IsNullOrWhiteSpace(_keys.Get()), KeyFromConfiguration = _keys.FromConfiguration,
    };

    public async Task<FeedSettingsDto?> GetAsync(Guid matchId) {
        var m = await _db.Matches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == matchId);
        return m is null ? null : Dto(m);
    }

    public async Task<Result<FeedSettingsDto>> SaveAsync(Guid matchId, FeedSettingsRequest r) {
        var m = await _db.Matches.FirstOrDefaultAsync(x => x.Id == matchId);
        if (m is null) return Result<FeedSettingsDto>.Fail(Fail.NotFound("Match not found."));
        if (r.ApiKey is not null) {
            if (_keys.FromConfiguration) return Result<FeedSettingsDto>.Fail(Fail.Unprocessable("The API key is set in the server configuration; change it there."));
            var key = r.ApiKey.Trim();
            if (key.Length > 200) return Result<FeedSettingsDto>.Fail(Fail.Validation("That does not look like an API key."));
            _keys.Save(key.Length == 0 ? null : key);
        }
        var feedId = string.IsNullOrWhiteSpace(r.FeedMatchId) ? null : r.FeedMatchId.Trim();
        if (feedId is { Length: > 100 }) return Result<FeedSettingsDto>.Fail(Fail.Validation("That match id is too long."));
        if (r.AutoSync && feedId is null) return Result<FeedSettingsDto>.Fail(Fail.Validation("Pick the data-feed match before switching auto-sync on."));
        if (r.AutoSync && string.IsNullOrWhiteSpace(_keys.Get())) return Result<FeedSettingsDto>.Fail(Fail.Validation("Add the API key before switching auto-sync on."));
        if (feedId != m.FeedMatchId) { m.FeedStatus = null; m.FeedLastSyncAt = null; }
        m.FeedProvider = _provider.Name; m.FeedMatchId = feedId; m.FeedEnabled = r.AutoSync; m.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();
        return Result<FeedSettingsDto>.Ok(Dto(m));
    }

    public async Task<Result<FeedMatchListDto>> CurrentMatchesAsync() {
        var key = _keys.Get();
        if (string.IsNullOrWhiteSpace(key)) return Result<FeedMatchListDto>.Fail(Fail.Validation("Add your CricketData.org API key first."));
        try {
            var (list, hits, limit) = await _provider.CurrentMatchesAsync(key);
            return Result<FeedMatchListDto>.Ok(new FeedMatchListDto {
                Matches = list.Select(x => new FeedMatchDto { Id = x.Id, Name = x.Name, Status = x.Status, Teams = x.Teams.ToList() }).ToList(),
                HitsToday = hits, HitsLimit = limit,
            });
        } catch (Exception e) when (e is FeedException or HttpRequestException or TaskCanceledException or JsonException) {
            return Result<FeedMatchListDto>.Fail(Fail.Unprocessable(Explain(e)));
        }
    }

    private static string Explain(Exception e) => e switch {
        FeedException f => f.Message,
        TaskCanceledException => "The data feed did not answer in time.",
        JsonException => "The data feed sent something unexpected.",
        _ => "Cannot reach the data feed. Check the internet connection.",
    };

    private static string Hits(FeedScorecard f) => f.HitsToday is { } h && f.HitsLimit is { } l && l > 0 ? $" · {h}/{l} requests today" : "";

    public async Task<Result<FeedSyncResultDto>> SyncAsync(Guid matchId, string userId, bool full = false) {
        var m = await _db.Matches.FirstOrDefaultAsync(x => x.Id == matchId);
        if (m is null) return Result<FeedSyncResultDto>.Fail(Fail.NotFound("Match not found."));
        if (string.IsNullOrWhiteSpace(m.FeedMatchId)) return Result<FeedSyncResultDto>.Fail(Fail.Validation("Pick the data-feed match first."));
        var key = _keys.Get();
        if (string.IsNullOrWhiteSpace(key)) return Result<FeedSyncResultDto>.Fail(Fail.Validation("Add your CricketData.org API key first."));

        FeedScorecard feed;
        try { feed = full ? await _provider.GetScorecardAsync(key, m.FeedMatchId) : await _provider.GetScoreAsync(key, m.FeedMatchId); }
        catch (Exception e) when (e is FeedException or HttpRequestException or TaskCanceledException or JsonException) {
            return await FailedAsync(matchId, Explain(e));
        }

        var state = await _state.GetAsync(matchId);
        if (state is null) return Result<FeedSyncResultDto>.Fail(Fail.NotFound("Match not found."));
        var map = FeedMapper.Map(feed, state, PlayerMap(m.FeedPlayerMapJson));
        if (map.Problem is not null || map.Request is null) return await FailedAsync(matchId, map.Problem ?? "Nothing to sync." + Hits(feed));

        // A name the squads do not have (a late change, a substitute who bowled): add him to the side's squad and map again,
        // instead of leaving his figures out.
        var added = new List<string>();
        if (map.Unmatched.Count > 0 && FeedMapper.PickInnings(feed, state) is { } fi) {
            added = await AddMissingPlayersAsync(m, state, fi, map.Unmatched);
            if (added.Count > 0) {
                state = (await _state.GetAsync(matchId))!;
                map = FeedMapper.Map(feed, state, PlayerMap(m.FeedPlayerMapJson));
                if (map.Problem is not null || map.Request is null) return await FailedAsync(matchId, map.Problem ?? "Nothing to sync." + Hits(feed));
            }
        }

        var unmatched = (added.Count == 0 ? "" : $" · added to the squad: {string.Join(", ", added.Take(6))}")
            + (map.Unmatched.Count == 0 ? "" : $" · not matched: {string.Join(", ", map.Unmatched.Take(6))}{(map.Unmatched.Count > 6 ? "…" : "")}");
        m.FeedLastSyncAt = DateTimeOffset.UtcNow;
        m.FeedStatus = Trim($"Synced {(full ? "full scorecard" : "score")} of {map.FeedInningsName}{Hits(feed)}{unmatched}");
        var written = await _manual.SetAsync(matchId, map.Request, userId, "Feed");   // saves the status with the figures
        if (!written.Succeeded) return await FailedAsync(matchId, $"The feed's figures were not written: {written.Error!.Message}{Hits(feed)}");
        return Result<FeedSyncResultDto>.Ok(new FeedSyncResultDto { State = written.Value!, Feed = Dto(m), Unmatched = map.Unmatched, AddedPlayers = added });
    }

    /// <summary>
    /// Adds the provider's batters (to the batting side) and bowlers (to the fielding side) that no squad has: an existing player of that
    /// name is reused, else one is created. They join the playing XI, since they are batting or bowling.
    /// </summary>
    private async Task<List<string>> AddMissingPlayersAsync(Match m, MatchStateDto state, FeedInnings fi, List<string> names) {
        var inn = state.Innings!;
        var wanted = names.Select(FeedMapper.Normalise).ToHashSet();
        var plan = fi.Batters.Where(b => wanted.Contains(FeedMapper.Normalise(b.Name))).Select(b => (b.Name, Team: inn.BattingTeam.Id, Role: PlayerRole.Batter))
            .Concat(fi.Bowlers.Where(b => wanted.Contains(FeedMapper.Normalise(b.Name))).Select(b => (b.Name, Team: inn.BowlingTeam.Id, Role: PlayerRole.Bowler)))
            .GroupBy(x => FeedMapper.Normalise(x.Name)).Select(g => g.First()).ToList();
        if (plan.Count == 0) return new();
        var squad = await _db.MatchPlayers.Where(x => x.MatchId == m.Id).ToListAsync();
        var everyone = await _db.Players.ToListAsync();
        var added = new List<string>();
        foreach (var (name, team, role) in plan) {
            var n = FeedMapper.Normalise(name);
            var p = everyone.FirstOrDefault(x => FeedMapper.Normalise(x.DisplayName) == n && x.CurrentTeamId == team) ?? everyone.FirstOrDefault(x => FeedMapper.Normalise(x.DisplayName) == n);
            if (p is null) {
                var parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                p = new Player { DisplayName = name.Trim(), ShortName = FeedImportService.ShortNameFor(name), FirstName = string.Join(' ', parts.SkipLast(1)), LastName = parts.LastOrDefault() ?? "",
                    PlayerRole = role, CurrentTeamId = team, IsActive = true };
                _db.Players.Add(p); everyone.Add(p);
            }
            if (squad.Any(x => x.PlayerId == p.Id)) continue;   // in the other squad already: leave him for a manual check
            var mp = new MatchPlayer { MatchId = m.Id, TeamId = team, PlayerId = p.Id, IsPlayingXI = true,
                BattingOrder = squad.Where(x => x.TeamId == team).Select(x => x.BattingOrder).DefaultIfEmpty(0).Max() + 1 };
            _db.MatchPlayers.Add(mp); squad.Add(mp);
            added.Add(p.DisplayName);
        }
        await _db.SaveChangesAsync();
        return added;
    }

    /// <summary>
    /// The provider is refusing requests: the day's free requests are used ("Blocking since hits today exceeded hits limit"), or it has
    /// blocked the key for a while after too many calls ("Blocked for 15 minutes", seen from the live API). Calling again only extends it.
    /// </summary>
    public static bool IsDailyLimit(string message) =>
        (message.Contains("hits", StringComparison.OrdinalIgnoreCase) && message.Contains("limit", StringComparison.OrdinalIgnoreCase))
        || message.Contains("blocked", StringComparison.OrdinalIgnoreCase) || message.Contains("blocking", StringComparison.OrdinalIgnoreCase);

    /// <summary>Records why a sync failed (so auto-sync does not retry at once and the console can say why), and nothing else.
    /// At the daily limit auto-sync is switched off, so it stops calling until the scorer switches it on again.</summary>
    private async Task<Result<FeedSyncResultDto>> FailedAsync(Guid matchId, string why) {
        if (_db is DbContext ctx) ctx.ChangeTracker.Clear();   // drop anything a refused write left behind
        var m = await _db.Matches.FirstAsync(x => x.Id == matchId);
        if (IsDailyLimit(why) && m.FeedEnabled) {
            m.FeedEnabled = false;
            why += " · Auto-sync switched off: the data feed is refusing requests (daily limit used, or a temporary block). Switch it on again later.";
        }
        m.FeedLastSyncAt = DateTimeOffset.UtcNow;
        m.FeedStatus = Trim(why);
        await _db.SaveChangesAsync();
        return Result<FeedSyncResultDto>.Fail(Fail.Unprocessable(why));
    }

    private static string Trim(string s) => s.Length <= 300 ? s : s[..297] + "...";

    /// <summary>Saved links from a provider name to one of our players (normalised name -> player id).</summary>
    private static Dictionary<string, Guid>? PlayerMap(string? json) {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try {
            return JsonSerializer.Deserialize<Dictionary<string, Guid>>(json)?.ToDictionary(kv => FeedMapper.Normalise(kv.Key), kv => kv.Value);
        } catch (JsonException) { return null; }
    }
}
