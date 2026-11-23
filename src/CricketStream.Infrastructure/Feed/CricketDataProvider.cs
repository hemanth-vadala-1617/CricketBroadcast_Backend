using System.Globalization;
using System.Text.Json;
using CricketStream.Application.Features.Feed;

namespace CricketStream.Infrastructure.Feed;

/// <summary>
/// CricketData.org (CricAPI v1): https://api.cricapi.com/v1/... with ?apikey=. One call = one "hit" (free plan: 100 a day).
/// Its documentation shows the scorecard fields only as pictures, so the parsing below is deliberately forgiving: numbers may come as
/// numbers or strings, and missing fields are simply left out. <see cref="ParseScorecard"/> is public so it can be checked against a
/// real saved response.
/// </summary>
public sealed class CricketDataProvider : IFeedProvider
{
    public const string BaseUrl = "https://api.cricapi.com/v1/";
    private readonly HttpClient _http;
    public CricketDataProvider(HttpClient http) { _http = http; if (_http.BaseAddress is null) _http.BaseAddress = new Uri(BaseUrl); }

    public string Name => "CricketData.org";

    // Costs checked against the live API (info.hitsUsed): match_scorecard 10 hits, match_info 1 hit, currentMatches 1 hit.
    public async Task<FeedScorecard> GetScorecardAsync(string apiKey, string matchId, CancellationToken ct = default) =>
        ParseScorecard(await GetAsync($"match_scorecard?apikey={Uri.EscapeDataString(apiKey)}&id={Uri.EscapeDataString(matchId)}", ct));

    /// <summary>match_info has the same "score" list as the scorecard (runs, wickets, overs per innings) without the batting and bowling.</summary>
    public async Task<FeedScorecard> GetScoreAsync(string apiKey, string matchId, CancellationToken ct = default) =>
        ParseScorecard(await GetAsync($"match_info?apikey={Uri.EscapeDataString(apiKey)}&id={Uri.EscapeDataString(matchId)}", ct));

    public async Task<(List<FeedMatchSummary> Matches, int? HitsToday, int? HitsLimit)> CurrentMatchesAsync(string apiKey, CancellationToken ct = default)
    {
        using var doc = await GetAsync($"currentMatches?apikey={Uri.EscapeDataString(apiKey)}&offset=0", ct);
        var root = doc.RootElement;
        var list = new List<FeedMatchSummary>();
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            foreach (var m in data.EnumerateArray())
            {
                var teams = m.TryGetProperty("teams", out var t) && t.ValueKind == JsonValueKind.Array
                    ? t.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : new List<string>();
                list.Add(new FeedMatchSummary(Str(m, "id"), Str(m, "name"), Str(m, "status"), teams));
            }
        var (hits, limit) = Hits(root);
        return (list.Where(x => x.Id.Length > 0).ToList(), hits, limit);
    }

    private async Task<JsonDocument> GetAsync(string path, CancellationToken ct)
    {
        using var res = await _http.GetAsync(path, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new FeedException($"The data feed answered {(int)res.StatusCode}.");
        var doc = JsonDocument.Parse(body);
        // CricAPI reports problems as { "status": "failure", "reason": "..." } with HTTP 200
        if (doc.RootElement.ValueKind == JsonValueKind.Object && Str(doc.RootElement, "status").Equals("failure", StringComparison.OrdinalIgnoreCase))
        {
            var reason = Str(doc.RootElement, "reason");
            doc.Dispose();
            throw new FeedException(string.IsNullOrWhiteSpace(reason) ? "The data feed refused the request." : $"Data feed: {reason}");
        }
        return doc;
    }

    public async Task<FeedMatchInfo> GetMatchInfoAsync(string apiKey, string matchId, CancellationToken ct = default) =>
        ParseMatchInfo(await GetAsync($"match_info?apikey={Uri.EscapeDataString(apiKey)}&id={Uri.EscapeDataString(matchId)}", ct));

    public async Task<List<FeedSquadTeam>> GetSquadAsync(string apiKey, string matchId, CancellationToken ct = default) =>
        ParseSquad(await GetAsync($"match_squad?apikey={Uri.EscapeDataString(apiKey)}&id={Uri.EscapeDataString(matchId)}", ct));

    // ---------------- parsing ----------------

    /// <summary>match_info: name, matchType, venue, dateTimeGMT, teamInfo[{name, shortname}], tossWinner, tossChoice, matchStarted, matchEnded
    /// (fields checked against a real response).</summary>
    public static FeedMatchInfo ParseMatchInfo(JsonDocument doc)
    {
        using (doc)
        {
            var root = doc.RootElement;
            var d = root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object ? data : root;
            var teams = new List<FeedTeam>();
            if (d.TryGetProperty("teamInfo", out var ti) && ti.ValueKind == JsonValueKind.Array)
                foreach (var t in ti.EnumerateArray()) if (Str(t, "name").Length > 0) teams.Add(new FeedTeam(Str(t, "name"), Str(t, "shortname")));
            if (d.TryGetProperty("teams", out var tn) && tn.ValueKind == JsonValueKind.Array)
                foreach (var t in tn.EnumerateArray())
                    if (t.GetString() is { Length: > 0 } n && !teams.Any(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) teams.Add(new FeedTeam(n, ""));
            DateTimeOffset? starts = DateTimeOffset.TryParse(Str(d, "dateTimeGMT"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var when) ? when : null;
            return new FeedMatchInfo
            {
                Id = Str(d, "id"), Name = Str(d, "name"), MatchType = Str(d, "matchType"), Venue = Str(d, "venue"), StartsAt = starts, Teams = teams,
                TossWinner = Str(d, "tossWinner") is { Length: > 0 } w ? w : null, TossChoice = Str(d, "tossChoice") is { Length: > 0 } c ? c : null,
                Started = d.TryGetProperty("matchStarted", out var s) && s.ValueKind == JsonValueKind.True,
                Ended = d.TryGetProperty("matchEnded", out var e) && e.ValueKind == JsonValueKind.True,
            };
        }
    }

    /// <summary>
    /// match_squad: data[] = one entry per side { teamName, shortname, players[] { name, role, battingStyle, bowlingStyle } }.
    /// NOT yet checked against a real response (the free quota ran out before it could be), so it is read loosely: a side may also
    /// come as { name } and a player as a plain string.
    /// </summary>
    public static List<FeedSquadTeam> ParseSquad(JsonDocument doc)
    {
        using (doc)
        {
            var root = doc.RootElement;
            var data = root.TryGetProperty("data", out var d) ? d : root;
            var sides = data.ValueKind == JsonValueKind.Array ? data.EnumerateArray().ToList()
                : data.ValueKind == JsonValueKind.Object && data.TryGetProperty("teams", out var t) && t.ValueKind == JsonValueKind.Array ? t.EnumerateArray().ToList()
                : new List<JsonElement>();
            var list = new List<FeedSquadTeam>();
            foreach (var side in sides)
            {
                var name = Str(side, "teamName") is { Length: > 0 } tn ? tn : Str(side, "name");
                var players = new List<FeedSquadPlayer>();
                if (side.TryGetProperty("players", out var ps) && ps.ValueKind == JsonValueKind.Array)
                    foreach (var p in ps.EnumerateArray())
                    {
                        var pn = p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : Str(p, "name");
                        if (pn.Length > 0) players.Add(new FeedSquadPlayer(pn, Str(p, "role"), Str(p, "battingStyle"), Str(p, "bowlingStyle")));
                    }
                if (name.Length > 0) list.Add(new FeedSquadTeam(name, Str(side, "shortname"), players));
            }
            return list;
        }
    }
    public static FeedScorecard ParseScorecard(JsonDocument doc)
    {
        using (doc)
        {
            var root = doc.RootElement;
            var data = root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : root;
            var (hits, limit) = Hits(root);

            // totals per innings: data.score[] { r, w, o, inning }
            var totals = new Dictionary<string, (int? R, int? W, string? O)>(StringComparer.OrdinalIgnoreCase);
            if (data.TryGetProperty("score", out var score) && score.ValueKind == JsonValueKind.Array)
                foreach (var s in score.EnumerateArray())
                    totals[Str(s, "inning")] = (Int(s, "r"), Int(s, "w"), Overs(s, "o"));

            var innings = new List<FeedInnings>();
            if (data.TryGetProperty("scorecard", out var cards) && cards.ValueKind == JsonValueKind.Array)
                foreach (var c in cards.EnumerateArray())
                {
                    var name = Str(c, "inning");
                    totals.TryGetValue(name, out var t);
                    var batters = new List<FeedBatter>();
                    if (c.TryGetProperty("batting", out var bat) && bat.ValueKind == JsonValueKind.Array)
                        foreach (var b in bat.EnumerateArray())
                            batters.Add(new FeedBatter(PlayerName(b, "batsman"), Int(b, "r") ?? 0, Int(b, "b") ?? 0, Int(b, "4s") ?? 0, Int(b, "6s") ?? 0,
                                Str(b, "dismissal-text").Length > 0 ? Str(b, "dismissal-text") : Str(b, "dismissal")));
                    var bowlers = new List<FeedBowler>();
                    if (c.TryGetProperty("bowling", out var bowl) && bowl.ValueKind == JsonValueKind.Array)
                        foreach (var b in bowl.EnumerateArray())
                            bowlers.Add(new FeedBowler(PlayerName(b, "bowler"), Overs(b, "o") ?? "0", Int(b, "m") ?? 0, Int(b, "r") ?? 0, Int(b, "w") ?? 0));
                    int? extras = c.TryGetProperty("extras", out var ex) ? ex.ValueKind == JsonValueKind.Object ? Int(ex, "r") : AsInt(ex) : null;
                    innings.Add(new FeedInnings
                    {
                        Name = name, Runs = t.R, Wickets = t.W, Overs = t.O, Extras = extras,
                        Batters = batters.Where(x => x.Name.Length > 0).ToList(), Bowlers = bowlers.Where(x => x.Name.Length > 0).ToList(),
                    });
                }
            // a scorecard without per-innings detail still gives the totals
            if (innings.Count == 0)
                foreach (var (name, t) in totals) innings.Add(new FeedInnings { Name = name, Runs = t.R, Wickets = t.W, Overs = t.O });

            return new FeedScorecard
            {
                MatchName = Str(data, "name"), Status = Str(data, "status"),
                Ended = data.TryGetProperty("matchEnded", out var e) && e.ValueKind == JsonValueKind.True,
                Innings = innings, HitsToday = hits, HitsLimit = limit,
            };
        }
    }

    private static (int?, int?) Hits(JsonElement root) =>
        root.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object ? (Int(info, "hitsToday"), Int(info, "hitsLimit")) : (null, null);

    private static string PlayerName(JsonElement e, string prop)
    {
        if (!e.TryGetProperty(prop, out var p)) return "";
        return p.ValueKind switch { JsonValueKind.Object => Str(p, "name"), JsonValueKind.String => p.GetString() ?? "", _ => "" };
    }

    private static string Str(JsonElement e, string prop) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        } : "";

    private static int? AsInt(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number when v.TryGetInt32(out var i) => i,
        JsonValueKind.Number => (int)Math.Round(v.GetDouble()),
        JsonValueKind.String when int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) => s,
        _ => null,
    };
    private static int? Int(JsonElement e, string prop) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) ? AsInt(v) : null;

    /// <summary>Overs come as 12.3 (number) or "12.3": kept as the scoreboard text.</summary>
    private static string? Overs(JsonElement e, string prop)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(prop, out var v)) return null;
        var text = v.ValueKind switch { JsonValueKind.Number => v.GetRawText(), JsonValueKind.String => v.GetString(), _ => null };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
