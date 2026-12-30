using System.Text.Json;
using CricketStream.Application.Common;
using CricketStream.Application.Features.Matches;
using CricketStream.Application.Features.Scoring;
using CricketStream.Application.Interfaces;
using CricketStream.Contracts.Matches;
using CricketStream.Contracts.Revisions;
using CricketStream.Contracts.Scoring;
using CricketStream.Domain.Rules;
using CricketStream.Domain.Entities;
using CricketStream.Domain.Enums;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace CricketStream.Application.Features.Revisions;

/// <summary>Undo walks back one ball at a time (unlimited depth). To correct an older ball, undo back to it
/// and re-score; the scorer's crease positions then stay consistent by construction.</summary>
public class RevisionService : IRevisionService {
    private readonly ICricketDbContext _db;
    private readonly MatchCommitter _committer;
    private readonly IValidator<UndoBallRequest> _undoValidator;
    private readonly IValidator<EditBallRequest> _editValidator;

    public RevisionService(ICricketDbContext db, MatchCommitter committer, IValidator<UndoBallRequest> undoValidator, IValidator<EditBallRequest> editValidator) {
        _db = db; _committer = committer; _undoValidator = undoValidator; _editValidator = editValidator;
    }

    public async Task<Result<MatchStateDto>> UndoLastBallAsync(Guid matchId, UndoBallRequest request, string userId) {
        var bad = await _undoValidator.FirstErrorAsync(request);
        if (bad is not null) return Result<MatchStateDto>.Fail(Fail.Validation(bad));

        var load = await InningsWork.LoadAsync(_db, matchId, requireInProgress: false);
        if (!load.Succeeded) return Result<MatchStateDto>.Fail(load.Error!);
        var w = load.Value!;
        var err = BallEngine.VoidLast(w, userId, request.Reason, out var previous, _db);
        if (err is not null) return Result<MatchStateDto>.Fail(err);

        _db.AuditLogs.Add(new AuditLog {
            UserId = userId, MatchId = matchId, ActionType = "Undo", EntityName = "Ball", EntityId = w.Balls.Where(b => b.IsVoided).OrderBy(b => b.Sequence).Last().Id,
            PreviousStateJson = previous ?? "{}", Reason = request.Reason,
        });
        return await _committer.CommitAsync(w.Match);
    }

    public async Task<Result<MatchStateDto>> EditLastBallAsync(Guid matchId, EditBallRequest request, string userId) {
        var bad = await _editValidator.FirstErrorAsync(request);
        if (bad is not null) return Result<MatchStateDto>.Fail(Fail.Validation(bad));
        if (await _db.Balls.AnyAsync(b => b.ClientRequestId == request.Ball.ClientRequestId))
            return Result<MatchStateDto>.Fail(Fail.Conflict("This edit was already applied (duplicate clientRequestId)."));

        var load = await InningsWork.LoadAsync(_db, matchId, requireInProgress: false);
        if (!load.Succeeded) return Result<MatchStateDto>.Fail(load.Error!);
        var w = load.Value!;
        var voidErr = BallEngine.VoidLast(w, userId, $"Edited: {request.Reason}", out var previous, _db);
        if (voidErr is not null) return Result<MatchStateDto>.Fail(voidErr);
        var voidedId = w.Balls.Where(b => b.IsVoided).OrderBy(b => b.Sequence).Last().Id;

        var applyErr = BallEngine.Apply(w, request.Ball, userId, _db);
        if (applyErr is not null) return Result<MatchStateDto>.Fail(applyErr); // nothing was saved, so nothing is half-edited

        var replacement = w.Balls.Last();
        _db.AuditLogs.Add(new AuditLog {
            UserId = userId, MatchId = matchId, ActionType = "Edit", EntityName = "Ball", EntityId = voidedId,
            PreviousStateJson = previous ?? "{}", AfterStateJson = JsonSerializer.Serialize(BallEngine.Snapshot(replacement)),
            Reason = request.Reason,
        });
        return await _committer.CommitAsync(w.Match);
    }

    /// <summary>The most balls that can be rewound and replayed by one fix.</summary>
    public const int MaxReplay = 12;

    /// <summary>Corrects any recent ball: the balls from it onwards are voided, the corrected ball is scored, and the later balls are replayed on top
    /// of it in the same transaction. Each replayed ball must come out with the same runs, extras and wicket as before; if the fix makes that
    /// impossible (a batter who is now already out, say) nothing is saved and the scorer is told why.</summary>
    public async Task<Result<MatchStateDto>> FixBallAsync(Guid matchId, Guid ballId, EditBallRequest request, string userId) {
        var bad = await _editValidator.FirstErrorAsync(request);
        if (bad is not null) return Result<MatchStateDto>.Fail(Fail.Validation(bad));
        if (await _db.Balls.AnyAsync(b => b.ClientRequestId == request.Ball.ClientRequestId))
            return Result<MatchStateDto>.Fail(Fail.Conflict("This fix was already applied (duplicate clientRequestId)."));

        var load = await InningsWork.LoadAsync(_db, matchId, requireInProgress: false);
        if (!load.Succeeded) return Result<MatchStateDto>.Fail(load.Error!);
        var w = load.Value!;
        var live = w.Live.OrderBy(b => b.Sequence).ToList();
        var at = live.FindIndex(b => b.Id == ballId);
        if (at < 0) return Result<MatchStateDto>.Fail(Fail.NotFound("That ball is not in the current innings, or was already undone."));
        var tail = live.Skip(at).ToList();
        if (tail.Count > MaxReplay) return Result<MatchStateDto>.Fail(Fail.Unprocessable($"Only the last {MaxReplay} balls can be fixed. Undo back to it and score again."));
        if (w.Statuses.Any(s => s.AfterBallSequence >= tail[0].Sequence))
            return Result<MatchStateDto>.Fail(Fail.Unprocessable("A retirement or absence was recorded after this ball. Undo back to it and score again."));
        if (tail.Skip(1).Any(b => b.ShortRuns > 0))
            return Result<MatchStateDto>.Fail(Fail.Unprocessable("A later ball has short runs, so it cannot be replayed. Undo back to the ball you want to fix and score again."));

        var originals = tail.Select(b => (Ball: b, Dismissal: b.Dismissal, Positions: (b.StrikerId, b.NonStrikerId, b.BowlerId))).ToList();
        var replays = new List<ScoreBallRequest>();
        for (var i = 1; i < tail.Count; i++) {
            var r = Rebuild(tail[i], w.Rules);
            if (r is null) return Result<MatchStateDto>.Fail(Fail.Unprocessable("A later ball could not be rebuilt. Undo back to the ball you want to fix and score again."));
            replays.Add(r);
        }

        string? firstPrevious = null;
        for (var i = tail.Count - 1; i >= 0; i--) {
            var err = BallEngine.VoidLast(w, userId, $"Fixed: {request.Reason}", out var prev, _db);
            if (err is not null) return Result<MatchStateDto>.Fail(err);
            if (i == 0) firstPrevious = prev;
        }
        var voidedId = ballId;

        var applyErr = BallEngine.Apply(w, request.Ball, userId, _db);
        if (applyErr is not null) return Result<MatchStateDto>.Fail(applyErr);
        var replacement = w.Balls.Last();

        for (var i = 1; i < originals.Count; i++) {
            var o = originals[i];
            // The innings can only be waiting for a batter or a bowler where it was waiting before this ball, so they come from the original log.
            if (w.Innings.CurrentBowlerId is null) w.Innings.CurrentBowlerId = o.Positions.BowlerId;
            var out_ = w.Dismissed();
            if (w.Innings.CurrentStrikerId is null || w.Innings.CurrentNonStrikerId is null) {
                var need = w.Innings.CurrentStrikerId is null ? o.Positions.StrikerId : o.Positions.NonStrikerId;
                if (out_.Contains(need)) return Result<MatchStateDto>.Fail(Fail.Unprocessable("Fixing this ball changes who comes in next, so the later balls cannot be replayed. Choose the incoming batter in the fix, or undo back to the ball and score again."));
                if (w.Innings.CurrentStrikerId is null) w.Innings.CurrentStrikerId = need; else w.Innings.CurrentNonStrikerId = need;
            }
            var err = BallEngine.Apply(w, replays[i - 1], userId, _db);
            if (err is not null) return Result<MatchStateDto>.Fail(Fail.Unprocessable($"The fix cannot be applied because ball {i + 1} after it no longer fits ({err.Message}). Undo back to the ball and score again."));
            var made = w.Balls.Last();
            if (made.RunsBat != o.Ball.RunsBat || made.RunsExtra != o.Ball.RunsExtra || made.IsWicket != o.Ball.IsWicket || made.IsLegal != o.Ball.IsLegal)
                return Result<MatchStateDto>.Fail(Fail.Unprocessable("Replaying the later balls gave different figures, so nothing was changed. Undo back to the ball and score again."));
        }

        _db.AuditLogs.Add(new AuditLog {
            UserId = userId, MatchId = matchId, ActionType = "Fix", EntityName = "Ball", EntityId = voidedId,
            PreviousStateJson = firstPrevious ?? "{}", AfterStateJson = JsonSerializer.Serialize(BallEngine.Snapshot(replacement)), Reason = request.Reason,
        });
        return await _committer.CommitAsync(w.Match);
    }

    /// <summary>The scoring input that produces this ball again (a new idempotency key), or null if none matches.</summary>
    private static ScoreBallRequest? Rebuild(Ball b, MatchRules rules) {
        for (var extra = 0; extra <= b.RunsExtra; extra++) {
            var input = new DeliveryInput(b.RunsBat, extra, b.ExtrasType, b.SecondaryExtrasType, b.IsBoundary, b.IsWicket, b.Dismissal?.DismissalType, b.IsFreeHit);
            if (CricketRules.Validate(input) is not null) continue;
            var o = CricketRules.Evaluate(input, rules);
            if (o.RunsBat != b.RunsBat || o.ExtrasTotal != b.RunsExtra || o.BowlerRuns != b.BowlerRuns || o.IsLegal != b.IsLegal || o.RunsCompleted != b.RunsCompleted) continue;
            return new ScoreBallRequest {
                ClientRequestId = Guid.NewGuid(), RunsBat = b.RunsBat, ExtraRuns = extra, ExtrasType = b.ExtrasType.ToString(), SecondaryExtrasType = b.SecondaryExtrasType.ToString(),
                IsBoundary = b.IsBoundary, Wicket = b.Dismissal is null ? null : new WicketRequest {
                    DismissalType = b.Dismissal.DismissalType.ToString(), DismissedPlayerId = b.Dismissal.DismissedPlayerId, FielderId = b.Dismissal.FielderId, NewBatterId = b.Dismissal.NewBatterId },
            };
        }
        return null;
    }

    public async Task<Result<MatchStateDto>> CancelInningsStartAsync(Guid matchId, string userId) {
        var load = await InningsWork.LoadAsync(_db, matchId, requireInProgress: false);
        if (!load.Succeeded) return Result<MatchStateDto>.Fail(load.Error!);
        var w = load.Value!;
        if (w.Balls.Count > 0)
            return Result<MatchStateDto>.Fail(Fail.Unprocessable("Balls have been scored in this innings. Undo them instead."));

        var m = w.Match; var inn = w.Innings;
        _db.AuditLogs.Add(new AuditLog {
            UserId = userId, MatchId = matchId, ActionType = "CancelInnings", EntityName = "Innings", EntityId = inn.Id,
            PreviousStateJson = JsonSerializer.Serialize(new { inn.InningsNumber, inn.BattingTeamId, inn.CurrentStrikerId, inn.CurrentNonStrikerId, inn.CurrentBowlerId }),
            Reason = "Innings start cancelled before the first ball",
        });
        var previous = m.Innings.Where(i => i.Id != inn.Id).OrderBy(i => i.InningsNumber).LastOrDefault();
        m.CurrentInningsId = previous?.Id;
        m.Status = previous is null ? MatchStatus.Live : MatchStatus.InningsBreak;
        // Penalty runs that were waiting for this side go back to waiting.
        if (inn.PenaltyRuns > 0) { if (inn.BattingTeamId == m.HomeTeamId) m.PendingPenaltyHome += inn.PenaltyRuns; else m.PendingPenaltyAway += inn.PenaltyRuns; }
        // Backing out of the first Super Over innings leaves the match tied again.
        if (inn.IsSuperOver && previous is { IsSuperOver: false }) {
            m.Status = MatchStatus.Completed; m.ResultType = MatchResultType.Tie; m.ResultText = "Match tied"; m.WinnerTeamId = null; m.ActualEnd = DateTimeOffset.UtcNow;
        }
        m.Innings.Remove(inn);
        _db.Innings.Remove(inn);
        return await _committer.CommitAsync(m);
    }
}
