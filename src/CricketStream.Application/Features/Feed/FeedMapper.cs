using System.Globalization;
using System.Text;
using CricketStream.Contracts.Matches;
using CricketStream.Contracts.Scoring;

namespace CricketStream.Application.Features.Feed;

/// <summary>What one sync would write, and the provider names that could not be matched to our squads.</summary>
public sealed record FeedMapping(ManualScorecardRequest? Request, string? FeedInningsName, List<string> Unmatched, string? Problem);

/// <summary>
/// Turns a provider scorecard into the "Edit scorecard" request for the innings in progress: team totals, every batter and bowler the
/// provider lists, and the two batters at the crease. Pure (no network, no database), so it can be tested on a recorded response.
/// </summary>
public static class FeedMapper
{
    /// <summary>"Virat Kohli (c)" / "†Alex Carey" -> "virat kohli".</summary>
    public static string Normalise(string name)
    {
        var s = name;
        var paren = s.IndexOf('(');
        if (paren >= 0) s = s[..paren];
        var sb = new StringBuilder();
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Finds our player for a provider name: a saved link first (playerMap), then the same full name, then the same surname with the same
    /// first initial, then a surname only one player has. Null when it is not clear.
    /// </summary>
    public static Guid? MatchPlayer(string feedName, IReadOnlyList<PlayerLiteDto> squad, IReadOnlyDictionary<string, Guid>? playerMap = null)
    {
        var n = Normalise(feedName);
        if (n.Length == 0) return null;
        if (playerMap is not null && playerMap.TryGetValue(n, out var linked) && squad.Any(p => p.Id == linked)) return linked;
        var exact = squad.Where(p => Normalise(p.Name) == n || Normalise(p.ShortName) == n).ToList();
        if (exact.Count == 1) return exact[0].Id;
        var parts = n.Split(' ');
        var surname = parts[^1];
        var initial = parts[0][0];
        var bySurname = squad.Where(p => Normalise(p.Name).Split(' ')[^1] == surname).ToList();
        var withInitial = bySurname.Where(p => Normalise(p.Name)[0] == initial).ToList();
        if (withInitial.Count == 1) return withInitial[0].Id;
        return bySurname.Count == 1 ? bySurname[0].Id : null;
    }

    public static bool IsNotOut(string dismissal)
    {
        var d = dismissal.Trim().ToLowerInvariant();
        return d.Length == 0 || d == "not out" || d == "batting" || d.StartsWith("not out") || d == "retired not out";
    }

    /// <summary>
    /// The provider innings for ours. CricketData.org names an innings after its batting side ("India Inning 1"), but sometimes lists both
    /// teams ("Pakistan Women,Ireland Women Inning 1" for Ireland's innings). So: an innings named after our side only (its 1st, 2nd...
    /// innings), else the innings in the same position as ours, unless that one is plainly the other side's.
    /// </summary>
    public static FeedInnings? PickInnings(FeedScorecard feed, MatchStateDto state)
    {
        var inn = state.Innings;
        if (inn is null) return null;
        var team = inn.BattingTeam;
        var other = state.HomeTeam.Id == team.Id ? state.AwayTeam : state.HomeTeam;
        var ourTurn = state.Scorecard.Count(c => c.BattingTeam.Id == team.Id && c.InningsNumber <= inn.InningsNumber);   // 1 = this side's first innings
        static bool Names(FeedInnings f, TeamLiteDto t)
        {
            var name = Normalise(f.Name);
            return (t.Name.Length > 0 && name.Contains(Normalise(t.Name))) || (t.ShortName.Length > 0 && name.Split(' ').Contains(Normalise(t.ShortName)));
        }
        var ours = feed.Innings.Where(f => Names(f, team) && !Names(f, other)).ToList();
        if (ourTurn >= 1 && ourTurn <= ours.Count) return ours[ourTurn - 1];
        var index = inn.InningsNumber - 1;
        if (index < 0 || index >= feed.Innings.Count) return null;
        var same = feed.Innings[index];
        return Names(same, other) && !Names(same, team) ? null : same;
    }

    public static FeedMapping Map(FeedScorecard feed, MatchStateDto state, IReadOnlyDictionary<string, Guid>? playerMap = null)
    {
        var inn = state.Innings;
        if (inn is null || inn.Status != "InProgress") return new(null, null, new(), "Start the innings in the console first (openers and bowler); the feed then keeps it up to date.");
        var fi = PickInnings(feed, state);
        if (fi is null) return new(null, null, new(), $"The data feed has no innings for {inn.BattingTeam.Name} yet.");

        var batting = state.Actions.BattingXI;
        var fielding = state.Actions.FieldingXI;
        var card = state.Scorecard.FirstOrDefault(c => c.InningsNumber == inn.InningsNumber);
        var outOnBall = card?.Batting.Where(b => b.Status == "out" && !b.OutByHand).Select(b => b.PlayerId).ToHashSet() ?? new HashSet<Guid>();
        var unmatched = new List<string>();
        // CricketData.org's full scorecard sends "extras": {} (empty): the extras are then the total less what the batters scored.
        var extras = fi.Extras ?? (fi.Runs is { } total && fi.Batters.Count > 0 ? Math.Max(0, total - fi.Batters.Sum(b => b.Runs)) : null);
        var r = new ManualScorecardRequest
        {
            Runs = fi.Runs, Wickets = fi.Wickets, Overs = fi.Overs, Extras = extras,
            Reason = "Live data feed",
        };

        var atCrease = new List<Guid>();
        foreach (var b in fi.Batters)
        {
            if (MatchPlayer(b.Name, batting, playerMap) is not { } id) { unmatched.Add(b.Name); continue; }
            if (r.Batters.Any(x => x.PlayerId == id)) continue;
            var notOut = IsNotOut(b.DismissalText);
            // a provider glitch where boundaries add up to more than the runs would be refused: keep the runs, drop the boundaries
            var boundariesOk = b.Fours * 4 + b.Sixes * 6 <= b.Runs;
            r.Batters.Add(new ManualBatterLine
            {
                PlayerId = id, Runs = b.Runs, Balls = b.Balls, Fours = boundariesOk ? b.Fours : 0, Sixes = boundariesOk ? b.Sixes : 0,
                // a dismissal recorded on one of our balls stays as it is; otherwise the feed decides
                Out = outOnBall.Contains(id) ? null : !notOut,
                DismissalText = notOut ? null : b.DismissalText.Trim(),
            });
            if (notOut && !outOnBall.Contains(id)) atCrease.Add(id);
        }
        foreach (var b in fi.Bowlers)
        {
            if (MatchPlayer(b.Name, fielding, playerMap) is not { } id) { unmatched.Add(b.Name); continue; }
            if (r.Bowlers.Any(x => x.PlayerId == id)) continue;
            r.Bowlers.Add(new ManualBowlerLine { PlayerId = id, Overs = b.Overs, Maidens = b.Maidens, Runs = b.Runs, Wickets = b.Wickets });
        }

        // The two batters still in: keep our striker / non-striker where they are, and put a new man in the free place.
        if (atCrease.Count == 2)
        {
            var s = inn.Striker?.PlayerId; var n = inn.NonStriker?.PlayerId;
            if (!(atCrease.Contains(s ?? Guid.Empty) && atCrease.Contains(n ?? Guid.Empty)))
            {
                Guid striker, nonStriker;
                if (s is { } ks && atCrease.Contains(ks)) { striker = ks; nonStriker = atCrease.First(x => x != ks); }
                else if (n is { } kn && atCrease.Contains(kn)) { nonStriker = kn; striker = atCrease.First(x => x != kn); }
                else { striker = atCrease[0]; nonStriker = atCrease[1]; }
                r.StrikerId = striker; r.NonStrikerId = nonStriker;
            }
        }
        return new(r, fi.Name, unmatched, null);
    }
}
