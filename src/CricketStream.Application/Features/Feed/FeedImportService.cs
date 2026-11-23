using System.Text.Json;
using CricketStream.Application.Common;
using CricketStream.Application.Features.Matches;
using CricketStream.Application.Interfaces;
using CricketStream.Contracts.Feed;
using CricketStream.Contracts.Matches;
using CricketStream.Domain.Entities;
using CricketStream.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CricketStream.Application.Features.Feed;

public interface IFeedImportService {
    /// <summary>Creates a match from the data feed: teams, players, venue, squads, toss, all from the provider; links the feed.</summary>
    Task<Result<FeedImportResultDto>> ImportAsync(FeedImportRequest request);
}

/// <summary>
/// "Import from data feed": instead of typing two squads, the match is built from the provider. Teams and players that already exist
/// (same name) are reused, never duplicated; the rest are created. Costs: match_info 1 request + match_squad 10 (or, when the squad is
/// not available, the full scorecard, 10, which gives every player who has batted or bowled).
/// </summary>
public class FeedImportService : IFeedImportService {
    private readonly ICricketDbContext _db;
    private readonly IFeedProvider _provider;
    private readonly IFeedKeyStore _keys;
    private readonly IMatchService _matches;
    private readonly IFeedService _feed;

    public FeedImportService(ICricketDbContext db, IFeedProvider provider, IFeedKeyStore keys, IMatchService matches, IFeedService feed) {
        _db = db; _provider = provider; _keys = keys; _matches = matches; _feed = feed;
    }

    // ---------------- small pure helpers (tested) ----------------

    /// <summary>"Batsman" / "WK-Batsman" / "Batting Allrounder" / "Bowler" -> our role.</summary>
    public static PlayerRole RoleFor(string role) {
        var r = role.ToLowerInvariant();
        if (r.Contains("wk") || r.Contains("keeper")) return PlayerRole.WicketKeeper;
        if (r.Contains("allrounder") || r.Contains("all-rounder") || r.Contains("all rounder")) return PlayerRole.AllRounder;
        if (r.Contains("bowl")) return PlayerRole.Bowler;
        return PlayerRole.Batter;
    }

    /// <summary>"Rishabh Pant" -> "R Pant" (at most 20 characters).</summary>
    public static string ShortNameFor(string name) {
        var parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var s = parts.Length <= 1 ? name.Trim() : $"{parts[0][0]} {string.Join(' ', parts[1..])}";
        return s.Length <= 20 ? s : s[..20];
    }

    public static MatchFormat FormatFor(string matchType, string matchName) {
        var t = (matchType + " " + matchName).ToLowerInvariant();
        if (t.Contains("test") || t.Contains("four-day") || t.Contains("first-class") || t.Contains("shield")) return MatchFormat.TEST;
        if (t.Contains("odi") || t.Contains("one-day") || t.Contains("50-over")) return MatchFormat.ODI;
        if (t.Contains("t20") || t.Contains("twenty")) return MatchFormat.T20;
        return MatchFormat.CUSTOM;
    }

    /// <summary>Home side first, as the provider names the match: "New Zealand vs India, 1st Test, ..." -> ("New Zealand", "India").</summary>
    public static (string Home, string Away)? SidesFrom(string matchName) {
        var head = matchName.Split(',')[0];
        var i = head.IndexOf(" vs ", StringComparison.OrdinalIgnoreCase);
        return i <= 0 ? null : (head[..i].Trim(), head[(i + 4)..].Trim());
    }

    private static string Norm(string s) => FeedMapper.Normalise(s);

    // ---------------- import ----------------
    public async Task<Result<FeedImportResultDto>> ImportAsync(FeedImportRequest r) {
        Result<FeedImportResultDto> Bad(string m) => Result<FeedImportResultDto>.Fail(Fail.Validation(m));
        if (string.IsNullOrWhiteSpace(r.FeedMatchId)) return Bad("Pick the match from the data feed.");
        var key = _keys.Get();
        if (string.IsNullOrWhiteSpace(key)) return Bad("Add your CricketData.org API key first.");
        var tournament = await _db.Tournaments.FirstOrDefaultAsync(t => t.Id == r.TournamentId);
        if (tournament is null) return Bad("Choose the tournament or series this match belongs to.");
        var feedId = r.FeedMatchId.Trim();
        if (await _db.Matches.AnyAsync(m => m.FeedMatchId == feedId && m.Status != MatchStatus.Cancelled))
            return Result<FeedImportResultDto>.Fail(Fail.Conflict("This data-feed match has already been imported. Open it from the Matches list."));

        // ---- read the provider: details, then the squads (or the scorecard when there is no squad yet) ----
        FeedMatchInfo info;
        List<FeedSquadTeam> squads = new();
        FeedScorecard? card = null;
        var notes = new List<string>();
        try {
            info = await _provider.GetMatchInfoAsync(key, feedId);
            try { squads = await _provider.GetSquadAsync(key, feedId); }
            catch (FeedException e) when (!IsQuota(e)) { notes.Add($"Squads were not available ({e.Message})."); }
            if (squads.Sum(s => s.Players.Count) == 0 && info.Started) card = await _provider.GetScorecardAsync(key, feedId);
        } catch (Exception e) when (e is FeedException or HttpRequestException or TaskCanceledException or JsonException) {
            return Result<FeedImportResultDto>.Fail(Fail.Unprocessable(e is FeedException ? e.Message : "Cannot reach the data feed. Check the internet connection."));
        }

        var sides = SidesFrom(info.Name);
        var teamNames = sides is { } s ? new[] { s.Home, s.Away } : info.Teams.Take(2).Select(t => t.Name).ToArray();
        if (teamNames.Length < 2) return Bad("The data feed does not say which two teams play this match.");
        string ShortOf(string name) => info.Teams.FirstOrDefault(t => Norm(t.Name) == Norm(name))?.ShortName
            ?? squads.FirstOrDefault(t => Norm(t.Name) == Norm(name))?.ShortName ?? "";

        var result = new FeedImportResultDto { Notes = notes };

        // ---- teams: reuse by name (or short name), else create ----
        var allTeams = await _db.Teams.ToListAsync();
        async Task<Team> TeamFor(string name) {
            var shortName = ShortOf(name);
            var t = allTeams.FirstOrDefault(x => Norm(x.Name) == Norm(name))
                 ?? (shortName.Length > 0 ? allTeams.FirstOrDefault(x => x.ShortName.Equals(shortName, StringComparison.OrdinalIgnoreCase) && Norm(x.Name).StartsWith(Norm(name).Split(' ')[0])) : null);
            if (t is not null) return t;
            var sn = (shortName.Length > 0 ? shortName : new string(name.Where(char.IsLetter).Take(3).ToArray())).ToUpperInvariant();
            t = new Team { Name = name.Trim(), ShortName = sn.Length > 6 ? sn[..6] : sn, Country = name.Trim() };
            _db.Teams.Add(t); allTeams.Add(t);
            await _db.SaveChangesAsync();
            result.CreatedTeams.Add(t.Name);
            return t;
        }
        var home = await TeamFor(teamNames[0]);
        var away = await TeamFor(teamNames[1]);

        // ---- players of each side, in the provider's order ----
        var feedPlayers = new Dictionary<Guid, List<FeedSquadPlayer>> { [home.Id] = new(), [away.Id] = new() };
        bool xiFromScorecard = false;
        foreach (var side in squads) {
            var team = Norm(side.Name) == Norm(home.Name) || Norm(side.Name).Contains(Norm(home.Name)) ? home
                     : Norm(side.Name) == Norm(away.Name) || Norm(side.Name).Contains(Norm(away.Name)) ? away : null;
            if (team is not null) feedPlayers[team.Id].AddRange(side.Players);
        }
        if (card is not null) {
            // no squad: everyone who has batted or bowled, batting order from the scorecard (bowlers belong to the other side)
            foreach (var inn in card.Innings) {
                var batting = Norm(inn.Name).Contains(Norm(home.Name)) && !Norm(inn.Name).Contains(Norm(away.Name)) ? home
                            : Norm(inn.Name).Contains(Norm(away.Name)) && !Norm(inn.Name).Contains(Norm(home.Name)) ? away
                            : card.Innings.IndexOf(inn) % 2 == 0 ? home : away;   // "Home,Away Inning 1": by position
                var fielding = batting == home ? away : home;
                foreach (var b in inn.Batters) if (!feedPlayers[batting.Id].Any(p => Norm(p.Name) == Norm(b.Name))) feedPlayers[batting.Id].Add(new FeedSquadPlayer(b.Name, "", "", ""));
                foreach (var b in inn.Bowlers) if (!feedPlayers[fielding.Id].Any(p => Norm(p.Name) == Norm(b.Name))) feedPlayers[fielding.Id].Add(new FeedSquadPlayer(b.Name, "Bowler", "", ""));
            }
            xiFromScorecard = true;
            notes.Add("No squad from the data feed yet: the players are everyone who has batted or bowled so far. Add anyone missing in Match setup.");
        }

        // ---- players: reuse by name (same team first), else create ----
        var everyone = await _db.Players.ToListAsync();
        async Task<List<Player>> PlayersFor(Team team) {
            var list = new List<Player>();
            foreach (var fp in feedPlayers[team.Id]) {
                var n = Norm(fp.Name);
                var p = everyone.FirstOrDefault(x => Norm(x.DisplayName) == n && x.CurrentTeamId == team.Id)
                     ?? everyone.FirstOrDefault(x => Norm(x.DisplayName) == n && x.CurrentTeamId == null)
                     ?? everyone.FirstOrDefault(x => Norm(x.DisplayName) == n);
                if (p is null) {
                    var parts = fp.Name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    p = new Player {
                        DisplayName = fp.Name.Trim(), ShortName = ShortNameFor(fp.Name), FirstName = string.Join(' ', parts.SkipLast(1)), LastName = parts.LastOrDefault() ?? "",
                        PlayerRole = RoleFor(fp.Role), BattingStyle = fp.BattingStyle, BowlingStyle = fp.BowlingStyle, CurrentTeamId = team.Id, IsActive = true,
                    };
                    _db.Players.Add(p); everyone.Add(p);
                    result.CreatedPlayers.Add(p.DisplayName);
                } else {
                    result.ReusedPlayers++;
                    if (!p.IsActive) p.IsActive = true;
                    p.CurrentTeamId ??= team.Id;
                }
                if (!list.Contains(p)) list.Add(p);
            }
            await _db.SaveChangesAsync();
            return list;
        }
        var homePlayers = await PlayersFor(home);
        var awayPlayers = await PlayersFor(away);

        // ---- venue ----
        var venueName = info.Venue.Split(',')[0].Trim();
        if (venueName.Length == 0) venueName = "Venue to be confirmed";
        var venue = (await _db.Venues.ToListAsync()).FirstOrDefault(v => Norm(v.Name) == Norm(venueName));
        if (venue is null) {
            venue = new Venue { Name = venueName, City = info.Venue.Contains(',') ? info.Venue[(info.Venue.IndexOf(',') + 1)..].Trim() : "" };
            _db.Venues.Add(venue);
            await _db.SaveChangesAsync();
        }

        // ---- rules: as chosen, else the tournament's default, else the usual rules for the format ----
        var format = FormatFor(info.MatchType, info.Name);
        var rules = await _db.MatchRules.ToListAsync();
        var rulesId = r.MatchRulesId ?? tournament.DefaultMatchRulesId
            ?? (format == MatchFormat.TEST ? rules.FirstOrDefault(x => x.IsTest)?.Id : rules.FirstOrDefault(x => !x.IsTest && x.Name.Contains(format == MatchFormat.ODI ? "ODI" : "T20", StringComparison.OrdinalIgnoreCase))?.Id);
        if (rulesId is null) return Bad("Choose the match rules (no rules preset fits this format).");

        // ---- the match ----
        // "New Zealand vs India, 1st Test" (the series name after it is the tournament's)
        var title = string.Join(", ", info.Name.Split(',').Take(2).Select(x => x.Trim()).Where(x => x.Length > 0));
        if (title.Length == 0) title = $"{home.Name} vs {away.Name}";
        var created = await _matches.CreateAsync(new CreateMatchRequest {
            TournamentId = tournament.Id, HomeTeamId = home.Id, AwayTeamId = away.Id, VenueId = venue.Id, MatchRulesId = rulesId.Value,
            OverlayThemeId = r.OverlayThemeId, Title = title.Length > 200 ? title[..200] : title, MatchFormat = format.ToString(), ScheduledStart = info.StartsAt,
        });
        if (!created.Succeeded) return Result<FeedImportResultDto>.Fail(created.Error!);
        var matchId = created.Value!.Id;

        // ---- squads: the XI is known when a side has 11 or fewer, or the players came from the scorecard ----
        bool XiKnown(List<Player> ps) => ps.Count >= 2 && (ps.Count <= 11 || xiFromScorecard);
        async Task<string?> Squad(Team team, List<Player> ps) {
            if (ps.Count == 0) return $"The data feed lists no players for {team.Name}: add the squad in Match setup.";
            var xi = XiKnown(ps);
            var keepers = ps.Where(p => p.PlayerRole == PlayerRole.WicketKeeper).ToList();
            var req = new SetSquadRequest {
                TeamId = team.Id,
                Players = ps.Take(25).Select((p, i) => new SquadPlayerRequest {
                    PlayerId = p.Id, IsPlayingXI = xi && i < 11, BattingOrder = xi && i < 11 ? i + 1 : 0,
                    IsWicketKeeper = xi && i < 11 && keepers.Count == 1 && keepers[0].Id == p.Id,
                }).ToList(),
            };
            var set = await _matches.SetSquadAsync(matchId, req);
            if (!set.Succeeded) return $"{team.Name} squad: {set.Error!.Message}";
            return xi ? null : $"Pick {team.Name}'s playing XI in Match setup (the data feed gives the {ps.Count}-player squad).";
        }
        foreach (var note in new[] { await Squad(home, homePlayers), await Squad(away, awayPlayers) }) if (note is not null) notes.Add(note);
        result.PlayingXiKnown = XiKnown(homePlayers) && XiKnown(awayPlayers);

        // ---- toss and start, when the provider has them and the XIs are set ----
        if (result.PlayingXiKnown && info.TossWinner is { } tw && info.TossChoice is { } tc) {
            var winner = Norm(tw) == Norm(home.Name) || Norm(home.Name).Contains(Norm(tw)) ? home : Norm(tw) == Norm(away.Name) || Norm(away.Name).Contains(Norm(tw)) ? away : null;
            if (winner is not null) {
                var toss = await _matches.RecordTossAsync(matchId, new TossRequest { TossWinnerTeamId = winner.Id, TossDecision = tc.StartsWith("bat", StringComparison.OrdinalIgnoreCase) ? "Bat" : "Bowl" });
                if (!toss.Succeeded) notes.Add($"Toss: {toss.Error!.Message}");
                else if (info.Started) {
                    var start = await _matches.StartMatchAsync(matchId);
                    if (!start.Succeeded) notes.Add($"Start: {start.Error!.Message}");
                    else notes.Add("The match is under way: open the scorer console, start the innings with the batters at the crease and the bowler, then Sync from the data feed.");
                }
            }
        }
        if (info.TossWinner is null) notes.Add("Record the toss when it happens.");

        // ---- link the feed ----
        var link = await _feed.SaveAsync(matchId, new FeedSettingsRequest { FeedMatchId = feedId, AutoSync = false });
        if (!link.Succeeded) notes.Add($"Data feed link: {link.Error!.Message}");

        result.Match = (await _matches.GetAsync(matchId))!;
        return Result<FeedImportResultDto>.Ok(result);
    }

    private static bool IsQuota(FeedException e) => e.Message.Contains("limit", StringComparison.OrdinalIgnoreCase);
}
