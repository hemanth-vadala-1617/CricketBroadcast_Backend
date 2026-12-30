using CricketStream.Application.Common;
using CricketStream.Application.Features.Matches;
using CricketStream.Application.Interfaces;
using CricketStream.Contracts.Matches;
using CricketStream.Domain.Entities;
using CricketStream.Domain.Enums;
using CricketStream.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace CricketStream.Application.Features.Reviews;

public interface IReviewService {
    Task<Result<MatchStateDto>> StartAsync(Guid matchId, StartReviewRequest request);
    Task<Result<MatchStateDto>> SetStageAsync(Guid matchId, Guid reviewId, ReviewStageRequest request);
    Task<Result<MatchStateDto>> DecideAsync(Guid matchId, Guid reviewId, DecideReviewRequest request);
    Task<Result<MatchStateDto>> CancelAsync(Guid matchId, Guid reviewId);
    Task<Result<MatchStateDto>> SubstituteAsync(Guid matchId, SubstitutionRequest request);
}

public class ReviewService : IReviewService {
    private readonly ICricketDbContext _db;
    private readonly MatchCommitter _committer;
    public ReviewService(ICricketDbContext db, MatchCommitter committer) { _db = db; _committer = committer; }

    private static readonly MatchStatus[] OnGround = { MatchStatus.Live, MatchStatus.InningsBreak, MatchStatus.Paused, MatchStatus.RainDelay };

    private Task<Match?> LoadAsync(Guid matchId) => _db.Matches
        .Include(m => m.MatchRules).Include(m => m.MatchPlayers).Include(m => m.Innings)
        .FirstOrDefaultAsync(m => m.Id == matchId);

    private static Innings? Current(Match m) => m.Innings.OrderBy(i => i.InningsNumber).LastOrDefault(i => i.Id == m.CurrentInningsId) ?? m.Innings.OrderBy(i => i.InningsNumber).LastOrDefault();
    private static string OverText(Match m, Innings? inn) => inn is null ? "" : CricketRules.FormatOvers(inn.LegalBalls, m.MatchRules.BallsPerOver);

    /// <summary>Puts a graphic on or off air as part of a command, so one save and one broadcast cover both.</summary>
    private async Task SetGraphicAsync(Guid matchId, string key, bool visible, string? payloadJson = null) {
        var row = await _db.OverlayGraphicStates.FirstOrDefaultAsync(g => g.MatchId == matchId && g.GraphicKey == key);
        if (row is null) { row = new OverlayGraphicState { MatchId = matchId, GraphicKey = key }; _db.OverlayGraphicStates.Add(row); }
        row.IsVisible = visible; row.PayloadJson = payloadJson ?? row.PayloadJson; row.UpdatedAt = DateTimeOffset.UtcNow;
    }

    // ---------------- decision reviews ----------------
    public async Task<Result<MatchStateDto>> StartAsync(Guid matchId, StartReviewRequest request) {
        var m = await LoadAsync(matchId);
        if (m is null) return Result<MatchStateDto>.Fail(Fail.NotFound("Match not found."));
        if (!OnGround.Contains(m.Status)) return Result<MatchStateDto>.Fail(Fail.Unprocessable("A review can only be taken while the match is on."));
        var inn = Current(m);
        if (inn is null) return Result<MatchStateDto>.Fail(Fail.Unprocessable("No innings is in progress."));
        if (request.TeamId != m.HomeTeamId && request.TeamId != m.AwayTeamId) return Result<MatchStateDto>.Fail(Fail.Validation("Pick the side that took the review."));
        var kind = ReviewRules.CanonicalKind(request.Kind);
        if (kind is null) return Result<MatchStateDto>.Fail(Fail.Validation($"Pick the kind of review: {string.Join(", ", ReviewRules.Kinds)}."));
        if (request.BatterId is { } b && !m.MatchPlayers.Any(p => p.PlayerId == b)) return Result<MatchStateDto>.Fail(Fail.Validation("That batter is not in either squad."));
        var all = await _db.DecisionReviews.Where(r => r.MatchId == matchId).ToListAsync();
        if (all.Any(r => !r.IsDecided)) return Result<MatchStateDto>.Fail(Fail.Unprocessable("A review is already in progress. Decide or cancel it first."));
        if (ReviewRules.ReviewsLeft(all, request.TeamId, inn.InningsNumber) == 0)
            return Result<MatchStateDto>.Fail(Fail.Unprocessable("That side has no reviews left in this innings."));

        _db.DecisionReviews.Add(new DecisionReview {
            MatchId = matchId, TeamId = request.TeamId, InningsNumber = inn.InningsNumber, Kind = kind, BatterId = request.BatterId,
            OverText = OverText(m, inn),
        });
        await SetGraphicAsync(matchId, "Review", true);
        return await _committer.CommitAsync(m);
    }

    private async Task<(Match? Match, DecisionReview? Review, Error? Error)> LoadReviewAsync(Guid matchId, Guid reviewId) {
        var m = await LoadAsync(matchId);
        if (m is null) return (null, null, Fail.NotFound("Match not found."));
        var r = await _db.DecisionReviews.FirstOrDefaultAsync(x => x.Id == reviewId && x.MatchId == matchId);
        return r is null ? (m, null, Fail.NotFound("Review not found.")) : (m, r, null);
    }

    public async Task<Result<MatchStateDto>> SetStageAsync(Guid matchId, Guid reviewId, ReviewStageRequest request) {
        var (m, r, err) = await LoadReviewAsync(matchId, reviewId);
        if (err is not null) return Result<MatchStateDto>.Fail(err);
        if (r!.IsDecided) return Result<MatchStateDto>.Fail(Fail.Unprocessable("This review has already been decided."));
        var steps = ReviewRules.Steps(r.Kind);
        if (request.Stage < 0 || request.Stage >= steps.Count) return Result<MatchStateDto>.Fail(Fail.Validation($"Stage must be from 0 to {steps.Count - 1}."));
        r.Stage = request.Stage; r.UpdatedAt = DateTimeOffset.UtcNow;
        return await _committer.CommitAsync(m!);
    }

    public async Task<Result<MatchStateDto>> DecideAsync(Guid matchId, Guid reviewId, DecideReviewRequest request) {
        var (m, r, err) = await LoadReviewAsync(matchId, reviewId);
        if (err is not null) return Result<MatchStateDto>.Fail(err);
        if (r!.IsDecided) return Result<MatchStateDto>.Fail(Fail.Unprocessable("This review has already been decided."));
        var call = ReviewRules.CanonicalFinalCall(request.FinalCall);
        var outcome = ReviewRules.CanonicalOutcome(request.Outcome);
        if (call is null) return Result<MatchStateDto>.Fail(Fail.Validation("The final call is Out or Not out."));
        if (outcome is null) return Result<MatchStateDto>.Fail(Fail.Validation("The outcome is Overturned, Upheld or Umpire's call."));
        r.FinalCall = call; r.Outcome = outcome; r.ReviewLost = ReviewRules.IsLost(outcome);
        r.Stage = ReviewRules.Steps(r.Kind).Count - 1; r.IsDecided = true; r.UpdatedAt = DateTimeOffset.UtcNow;
        return await _committer.CommitAsync(m!);
    }

    public async Task<Result<MatchStateDto>> CancelAsync(Guid matchId, Guid reviewId) {
        var (m, r, err) = await LoadReviewAsync(matchId, reviewId);
        if (err is not null) return Result<MatchStateDto>.Fail(err);
        if (r!.IsDecided) return Result<MatchStateDto>.Fail(Fail.Unprocessable("A decided review cannot be cancelled."));
        _db.DecisionReviews.Remove(r);                     // taken back before it was checked: it costs nothing
        await SetGraphicAsync(matchId, "Review", false);
        return await _committer.CommitAsync(m!);
    }

    // ---------------- substitutions ----------------
    /// <summary>
    /// A substitute can come on in the middle of an over. If the player going off is at the crease the newcomer takes that end (the
    /// scorecard keeps the batter's runs and says "replaced"); if he is bowling the over, the newcomer bowls the balls that are left.
    /// </summary>
    private async Task TakeOverAsync(Innings? inn, Guid outId, Guid inId) {
        if (inn is null || inn.Status != InningsStatus.InProgress) return;
        if (outId == inn.CurrentStrikerId || outId == inn.CurrentNonStrikerId) {
            var after = await _db.Balls.Where(b => b.InningsId == inn.Id).Select(b => (int?)b.Sequence).MaxAsync() ?? 0;
            _db.InningsBatterStatuses.Add(new InningsBatterStatus { InningsId = inn.Id, PlayerId = outId, Kind = BatterStatusKind.Replaced, AfterBallSequence = after, Reason = "Replaced by a substitute" });
            if (inn.CurrentStrikerId == outId) inn.CurrentStrikerId = inId; else inn.CurrentNonStrikerId = inId;
        }
        if (outId == inn.CurrentBowlerId) inn.CurrentBowlerId = inId;
    }

    public async Task<Result<MatchStateDto>> SubstituteAsync(Guid matchId, SubstitutionRequest request) {
        var m = await LoadAsync(matchId);
        if (m is null) return Result<MatchStateDto>.Fail(Fail.NotFound("Match not found."));
        if (!OnGround.Contains(m.Status)) return Result<MatchStateDto>.Fail(Fail.Unprocessable("A substitution can only be made while the match is on."));
        if (request.TeamId != m.HomeTeamId && request.TeamId != m.AwayTeamId) return Result<MatchStateDto>.Fail(Fail.Validation("Pick the team making the change."));
        var kind = new[] { "Impact", "Concussion", "Fielder" }.FirstOrDefault(k => string.Equals(k, request.Kind?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (kind is null) return Result<MatchStateDto>.Fail(Fail.Validation("The change is Impact, Concussion or Fielder."));
        var inn = Current(m);
        var subs = await _db.Substitutions.Where(s => s.MatchId == matchId).ToListAsync();

        if (kind == "Impact") {
            if (m.MatchRules.IsTest) return Result<MatchStateDto>.Fail(Fail.Unprocessable("An Impact player is only used in limited-overs matches."));
            if (ReviewRules.ImpactLeft(subs, request.TeamId) == 0) return Result<MatchStateDto>.Fail(Fail.Unprocessable("That team has already used its Impact player."));
            if (inn is not null && inn.Status == InningsStatus.InProgress && inn.LegalBalls > ReviewRules.ImpactLastOver * m.MatchRules.BallsPerOver)
                return Result<MatchStateDto>.Fail(Fail.Unprocessable($"The Impact player can only come on up to the end of over {ReviewRules.ImpactLastOver}."));
        }

        var player = await _db.Players.FirstOrDefaultAsync(p => p.Id == request.InPlayerId && p.IsActive);
        if (player is null) return Result<MatchStateDto>.Fail(Fail.Validation("The incoming player was not found."));
        var inRow = m.MatchPlayers.FirstOrDefault(p => p.PlayerId == request.InPlayerId);
        if (inRow is not null && inRow.TeamId != request.TeamId) return Result<MatchStateDto>.Fail(Fail.Validation("That player is in the other team's squad."));
        if (inRow is { IsPlayingXI: true }) return Result<MatchStateDto>.Fail(Fail.Validation("That player is already in the XI."));
        if (subs.Any(s => s.OutPlayerId == request.InPlayerId)) return Result<MatchStateDto>.Fail(Fail.Validation("A player who has been replaced cannot come back on."));
        if (subs.Any(s => s.InPlayerId == request.InPlayerId && s.Kind != "Fielder")) return Result<MatchStateDto>.Fail(Fail.Validation("That player has already come on."));

        MatchPlayer? outRow = null;
        if (kind != "Fielder") {
            if (request.OutPlayerId is not { } outId) return Result<MatchStateDto>.Fail(Fail.Validation("Pick the player going out."));
            outRow = m.MatchPlayers.FirstOrDefault(p => p.PlayerId == outId && p.TeamId == request.TeamId && p.IsPlayingXI);
            if (outRow is null) return Result<MatchStateDto>.Fail(Fail.Validation("The player going out must be in that team's XI."));
            if (outId == request.InPlayerId) return Result<MatchStateDto>.Fail(Fail.Validation("Pick a different player to come in."));
        }

        if (kind == "Fielder") {
            if (inRow is null) _db.MatchPlayers.Add(new MatchPlayer { MatchId = matchId, TeamId = request.TeamId, PlayerId = request.InPlayerId, IsPlayingXI = false, IsSubstitute = true });   // through the set: a new row with a preset id is otherwise treated as an update
        } else {
            if (inRow is null) { inRow = new MatchPlayer { MatchId = matchId, TeamId = request.TeamId, PlayerId = request.InPlayerId }; _db.MatchPlayers.Add(inRow); }
            inRow.IsPlayingXI = true; inRow.IsSubstitute = false; inRow.BattingOrder = outRow!.BattingOrder;
            outRow.IsPlayingXI = false; outRow.IsSubstitute = false;   // still on the scorecard through the balls, but takes no further part
            await TakeOverAsync(inn, outRow.PlayerId, request.InPlayerId);
        }

        var sub = new Substitution {
            MatchId = matchId, TeamId = request.TeamId, Kind = kind, OutPlayerId = outRow?.PlayerId, InPlayerId = request.InPlayerId,
            InningsNumber = inn?.InningsNumber ?? 0, OverText = OverText(m, inn),
        };
        _db.Substitutions.Add(sub);
        if (request.ShowOnAir) await SetGraphicAsync(matchId, "ImpactPlayer", true);
        return await _committer.CommitAsync(m);
    }
}
