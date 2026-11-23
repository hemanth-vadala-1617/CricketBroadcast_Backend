using System.Text.Json;
using CricketStream.Application.Common;
using CricketStream.Application.Features.Matches;
using CricketStream.Application.Interfaces;
using CricketStream.Contracts.Matches;
using CricketStream.Contracts.Scoring;
using CricketStream.Domain.Entities;
using CricketStream.Domain.Enums;
using CricketStream.Domain.Rules;

namespace CricketStream.Application.Features.Scoring;

public interface IManualScorecardService {
    /// <summary>Sets the current innings' figures to what was typed in (or read from a data feed).</summary>
    Task<Result<MatchStateDto>> SetAsync(Guid matchId, ManualScorecardRequest request, string userId, string source = "Manual");
    /// <summary>Removes every manual figure of the current innings: it goes back to exactly what the balls say.</summary>
    Task<Result<MatchStateDto>> ClearAsync(Guid matchId, string userId);
}

/// <summary>
/// The "Edit scorecard" screen. The scorer types the figures the innings should show; this stores the DIFFERENCE from the ball log
/// (ScoreAdjustment rows), so ball-by-ball scoring carries on from the new figures and the two can be mixed at any time.
/// </summary>
public class ManualScorecardService : IManualScorecardService {
    private readonly ICricketDbContext _db;
    private readonly MatchCommitter _committer;
    public ManualScorecardService(ICricketDbContext db, MatchCommitter committer) { _db = db; _committer = committer; }

    /// <summary>"12.3" -> legal balls (12 overs and 3 balls). Null when it is not a valid overs figure.</summary>
    public static int? ParseOvers(string? text, int ballsPerOver) {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Trim().Split('.');
        if (parts.Length > 2 || !int.TryParse(parts[0], out var o) || o < 0) return null;
        var b = 0;
        if (parts.Length == 2 && parts[1].Length > 0 && (!int.TryParse(parts[1], out b) || b < 0 || b >= ballsPerOver)) return null;
        return o * ballsPerOver + b;
    }

    // ---- what the balls alone say (no manual figures) ----
    private sealed record BatBase(int Runs, int Balls, int Fours, int Sixes);
    private sealed record BowlBase(int Balls, int Runs, int Wickets, int Maidens);

    private static BatBase BatterFromBalls(IEnumerable<Ball> live, Guid id) {
        var faced = live.Where(b => b.StrikerId == id).ToList();
        return new BatBase(faced.Sum(b => b.RunsBat), faced.Count(b => b.ExtrasType != ExtrasType.Wide), faced.Count(b => b.IsFour), faced.Count(b => b.IsSix));
    }

    private static BowlBase BowlerFromBalls(InningsWork w, Guid id, int bpo) {
        var bowled = w.Live.Where(b => b.BowlerId == id).ToList();
        var maidens = w.Overs.Count(o => {
            var lv = w.Live.Where(b => b.OverId == o.Id).ToList();
            return lv.Count > 0 && lv.Count(b => b.IsLegal) >= bpo && lv.All(b => b.BowlerId == id) && lv.Sum(b => b.BowlerRuns) == 0;
        });
        return new BowlBase(bowled.Count(b => b.IsLegal), bowled.Sum(b => b.BowlerRuns),
            bowled.Count(b => b.IsWicket && b.Dismissal is { } d && CricketRules.CreditsBowler(d.DismissalType)), maidens);
    }

    private ScoreAdjustment Row(InningsWork w, AdjustmentKind kind, Guid playerId) {
        var row = w.Adjustments.FirstOrDefault(a => a.Kind == kind && a.PlayerId == playerId);
        if (row is not null) return row;
        // CreatedAt orders the scorecard (batting / bowling order as entered), so each new row is strictly later than the last one
        var after = w.Adjustments.Select(a => a.CreatedAt).DefaultIfEmpty(DateTimeOffset.MinValue).Max();
        var now = DateTimeOffset.UtcNow;
        row = new ScoreAdjustment { InningsId = w.Innings.Id, Kind = kind, PlayerId = playerId, CreatedAt = now > after ? now : after.AddTicks(1) };
        _db.ScoreAdjustments.Add(row);
        w.Adjustments.Add(row);
        return row;
    }

    public async Task<Result<MatchStateDto>> SetAsync(Guid matchId, ManualScorecardRequest r, string userId, string source = "Manual") {
        var load = await InningsWork.LoadAsync(_db, matchId);
        if (!load.Succeeded) return Result<MatchStateDto>.Fail(load.Error!);
        var w = load.Value!; var inn = w.Innings; var rules = w.Rules; var bpo = rules.BallsPerOver;
        var m = w.Match;
        if (m.Status is MatchStatus.Completed or MatchStatus.Abandoned or MatchStatus.Cancelled)
            return Result<MatchStateDto>.Fail(Fail.Unprocessable($"The match is {m.Status}."));

        var live = w.Live.ToList();
        var battingXi = w.BattingXi().Select(p => p.PlayerId).ToHashSet();
        var fieldingXi = m.MatchPlayers.Where(p => p.TeamId == inn.BowlingTeamId && p.IsPlayingXI).Select(p => p.PlayerId).ToHashSet();
        var outOnBall = live.Where(b => b.IsWicket && b.Dismissal is not null).Select(b => b.Dismissal!.DismissedPlayerId).ToHashSet();

        // ---- check everything before changing anything ----
        if (r.Runs is < 0 || r.Wickets is < 0 || r.Extras is < 0) return Bad("Runs, wickets and extras cannot be negative.");
        if (r.Runs is > 3000 || r.Extras is > 500) return Bad("Those figures are too large.");
        if (r.Wickets is { } wk && wk > Math.Max(1, battingXi.Count - 1) && inn.WicketLimit is null) return Bad($"An innings has at most {Math.Max(1, battingXi.Count - 1)} wickets.");
        if (r.Extras is { } ex && r.Runs is { } ru && ex > ru) return Bad("Extras cannot be more than the total.");
        int? wantBalls = null;
        if (r.Overs is not null) {
            wantBalls = ParseOvers(r.Overs, bpo);
            if (wantBalls is null) return Bad($"Overs must look like 12.3 (the part after the dot is balls, 0 to {bpo - 1}).");
            var limit = CricketRules.OversLimit(rules, inn);
            if (!rules.IsTest && limit > 0 && wantBalls > limit * bpo) return Bad($"This innings is limited to {limit} overs.");
        }
        foreach (var b in r.Batters) {
            if (!battingXi.Contains(b.PlayerId)) return Bad("Every batter must be in the batting side's playing XI.");
            if (b.Runs < 0 || b.Balls < 0 || b.Fours < 0 || b.Sixes < 0) return Bad("Batting figures cannot be negative.");
            if (b.Fours * 4 + b.Sixes * 6 > b.Runs) return Bad("A batter's fours and sixes add up to more than his runs.");
            if (b.Out == false && outOnBall.Contains(b.PlayerId)) return Bad("That batter was dismissed on a ball. Undo or edit that ball to bring him back.");
            if (b.DismissalText is { Length: > 120 }) return Bad("Keep the dismissal text short (120 characters).");
        }
        if (r.Batters.Select(b => b.PlayerId).Distinct().Count() != r.Batters.Count) return Bad("A batter is listed twice.");
        var bowlerBalls = new Dictionary<Guid, int>();
        foreach (var b in r.Bowlers) {
            if (!fieldingXi.Contains(b.PlayerId)) return Bad("Every bowler must be in the fielding side's playing XI.");
            if (ParseOvers(b.Overs, bpo) is not { } balls) return Bad($"Bowler overs must look like 3.4 (balls 0 to {bpo - 1}).");
            if (b.Maidens < 0 || b.Runs < 0 || b.Wickets < 0) return Bad("Bowling figures cannot be negative.");
            if (b.Maidens * bpo > balls) return Bad("A bowler has more maidens than overs.");
            if (!rules.IsTest && balls > CricketRules.MaxOversForBowler(rules, inn) * bpo) return Bad($"A bowler can bowl at most {CricketRules.MaxOversForBowler(rules, inn)} overs.");
            bowlerBalls[b.PlayerId] = balls;
        }
        if (r.Bowlers.Select(b => b.PlayerId).Distinct().Count() != r.Bowlers.Count) return Bad("A bowler is listed twice.");

        var before = Snapshot(w);
        var now = DateTimeOffset.UtcNow;
        int runChange = 0, wicketChange = 0, ballChange = 0;

        // ---- batters ----
        foreach (var b in r.Batters) {
            var basis = BatterFromBalls(live, b.PlayerId);
            var row = Row(w, AdjustmentKind.Batter, b.PlayerId);
            var oldRuns = basis.Runs + row.Runs;
            row.Runs = b.Runs - basis.Runs; row.Balls = b.Balls - basis.Balls; row.Fours = b.Fours - basis.Fours; row.Sixes = b.Sixes - basis.Sixes;
            runChange += b.Runs - oldRuns;
            if (b.Out == true && !outOnBall.Contains(b.PlayerId)) {
                if (!row.ManualOut) { row.OutAt = now; wicketChange++; }
                row.ManualOut = true;
                row.DismissalText = string.IsNullOrWhiteSpace(b.DismissalText) ? "out" : b.DismissalText.Trim();
                if (inn.CurrentStrikerId == b.PlayerId) inn.CurrentStrikerId = null;
                if (inn.CurrentNonStrikerId == b.PlayerId) inn.CurrentNonStrikerId = null;
            } else if (b.Out == false && row.ManualOut) {
                row.ManualOut = false; row.DismissalText = null; row.OutAt = null; wicketChange--;
            }
            row.UpdatedAt = now;
        }

        // ---- bowlers ----
        foreach (var b in r.Bowlers) {
            var basis = BowlerFromBalls(w, b.PlayerId, bpo);
            var row = Row(w, AdjustmentKind.Bowler, b.PlayerId);
            ballChange += bowlerBalls[b.PlayerId] - (basis.Balls + row.Balls);
            row.Balls = bowlerBalls[b.PlayerId] - basis.Balls; row.Runs = b.Runs - basis.Runs;
            row.Wickets = b.Wickets - basis.Wickets; row.Maidens = b.Maidens - basis.Maidens;
            row.UpdatedAt = now;
        }

        // ---- team totals: what was typed, or (for a field left empty) moved on by the batters' / bowlers' changes ----
        var team = Row(w, AdjustmentKind.Team, Guid.Empty);
        var baseRuns = live.Sum(b => b.RunsBat + b.RunsExtra) + inn.PenaltyRuns;
        var baseExtras = live.Sum(b => b.RunsExtra) + inn.PenaltyRuns;
        var baseWickets = live.Count(b => b.IsWicket);
        var baseBalls = live.Count(b => b.IsLegal);
        var oldTeamBalls = team.Balls;
        var extrasChange = r.Extras is { } e2 ? e2 - (baseExtras + team.Extras) : 0;
        team.Extras = r.Extras is { } e ? e - baseExtras : team.Extras;
        team.Runs = r.Runs is { } runs ? runs - baseRuns : team.Runs + runChange + extrasChange;
        team.Wickets = r.Wickets is { } wkts ? wkts - baseWickets : team.Wickets + wicketChange;
        team.Balls = wantBalls is { } wb ? wb - baseBalls : team.Balls + ballChange;
        team.UpdatedAt = now;
        if (baseWickets + team.Wickets < 0 || baseRuns + team.Runs < 0) return Bad("The totals cannot go below zero.");

        foreach (var row in w.Adjustments.Where(ManualAdjust.IsEmpty).ToList()) { w.Adjustments.Remove(row); _db.ScoreAdjustments.Remove(row); }

        // ---- who is at the crease / bowling ----
        var gone = w.Dismissed();
        var absent = w.AbsentHurt();
        Error? CheckBatter(Guid id) =>
            !battingXi.Contains(id) ? Fail.Validation("The batters at the crease must be in the batting XI.")
            : gone.Contains(id) ? Fail.Validation("A batter at the crease cannot be out.")
            : absent.Contains(id) ? Fail.Validation("That player is absent hurt.") : null;
        var striker = r.StrikerId ?? inn.CurrentStrikerId;
        var nonStriker = r.NonStrikerId ?? inn.CurrentNonStrikerId;
        if (r.StrikerId is { } s && CheckBatter(s) is { } e3) return Result<MatchStateDto>.Fail(e3);
        if (r.NonStrikerId is { } n && CheckBatter(n) is { } e4) return Result<MatchStateDto>.Fail(e4);
        if (striker is not null && striker == nonStriker) return Bad("The striker and the non-striker must be different players.");
        inn.CurrentStrikerId = striker is { } st && !gone.Contains(st) ? st : null;
        inn.CurrentNonStrikerId = nonStriker is { } ns && !gone.Contains(ns) ? ns : null;
        if (r.BowlerId is { } bw) {
            if (!fieldingXi.Contains(bw)) return Bad("The bowler must be in the fielding XI.");
            inn.CurrentBowlerId = bw;
        }

        // Overs typed to a whole number of overs close the over in progress: the next ball starts a new over (and a new bowler).
        var adjusted = w.AdjustedLegalBalls;
        if (team.Balls != oldTeamBalls && adjusted > 0 && adjusted % bpo == 0) {
            var open = w.Overs.FirstOrDefault(o => !o.IsCompleted);
            if (open is not null && w.LiveBallsInOver(open) > 0) open.IsCompleted = true;
            if (r.BowlerId is null && inn.CurrentBowlerId is { } cb) { inn.LastBowlerId = cb; inn.CurrentBowlerId = null; }
        }

        w.RecomputeTotals();
        _db.AuditLogs.Add(new AuditLog {
            UserId = userId, MatchId = matchId, ActionType = source == "Feed" ? "FeedSync" : "ManualScorecard", EntityName = "Innings", EntityId = inn.Id,
            PreviousStateJson = JsonSerializer.Serialize(before), AfterStateJson = JsonSerializer.Serialize(Snapshot(w)),
            Reason = string.IsNullOrWhiteSpace(r.Reason) ? (source == "Feed" ? "Live data feed" : "Scorecard edited by hand") : r.Reason.Trim(),
        });

        // The new figures can finish the innings: all out, the overs bowled, or the target reached.
        // (wickets typed as a number count too: 10 down is all out even if the batters were not each marked out)
        var allOut = (wicketChange > 0 || r.Wickets is not null) && (CricketRules.InningsAllOut(inn, w.BattersAvailable(), inn.TotalWickets)
            || inn.TotalWickets >= Math.Max(1, w.BattingXi().Count - w.AbsentHurt().Count - 1));
        var oversDone = adjusted > 0 && adjusted % bpo == 0 && CricketRules.OversComplete(inn.LegalBalls, rules, inn);
        var targetDone = inn.Target is { } target && inn.TotalRuns >= target;
        if (allOut || oversDone || targetDone) MatchCompletion.EndInnings(w);
        return await _committer.CommitAsync(m);

        Result<MatchStateDto> Bad(string message) => Result<MatchStateDto>.Fail(Fail.Validation(message));
    }

    public async Task<Result<MatchStateDto>> ClearAsync(Guid matchId, string userId) {
        var load = await InningsWork.LoadAsync(_db, matchId);
        if (!load.Succeeded) return Result<MatchStateDto>.Fail(load.Error!);
        var w = load.Value!;
        if (w.Adjustments.Count == 0) return Result<MatchStateDto>.Fail(Fail.Unprocessable("This innings has no figures entered by hand."));
        var before = Snapshot(w);
        foreach (var row in w.Adjustments.ToList()) _db.ScoreAdjustments.Remove(row);
        w.Adjustments.Clear();
        w.RecomputeTotals();
        _db.AuditLogs.Add(new AuditLog {
            UserId = userId, MatchId = matchId, ActionType = "ManualScorecardCleared", EntityName = "Innings", EntityId = w.Innings.Id,
            PreviousStateJson = JsonSerializer.Serialize(before), Reason = "Back to the ball-by-ball figures",
        });
        return await _committer.CommitAsync(w.Match);
    }

    private static object Snapshot(InningsWork w) => new {
        runs = w.Innings.TotalRuns, wickets = w.Innings.TotalWickets, legalBalls = w.Innings.LegalBalls,
        adjustments = w.Adjustments.Select(a => new { kind = a.Kind.ToString(), a.PlayerId, a.Runs, a.Balls, a.Fours, a.Sixes, a.Wickets, a.Maidens, a.Extras, a.ManualOut, a.DismissalText }).ToList(),
    };
}
