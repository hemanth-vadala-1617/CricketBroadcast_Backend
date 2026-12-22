using CricketStream.Application.Features.Scoring;
using CricketStream.Contracts.Scoring;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CricketStream.API.Controllers;

[Route("api/[controller]"), Authorize(Roles = Roles.Scoring)]
public class ScoringController : ApiControllerBase {
    private readonly IScoringService _scoring;
    private readonly IManualScorecardService _manual;
    public ScoringController(IScoringService scoring, IManualScorecardService manual) { _scoring = scoring; _manual = manual; }

    /// <summary>Edit scorecard: type the figures the current innings should show. Ball-by-ball scoring carries on from them.</summary>
    [HttpPut("match/{matchId:guid}/scorecard")]
    public async Task<IActionResult> SetScorecard(Guid matchId, ManualScorecardRequest request) => From(await _manual.SetAsync(matchId, request, UserId));

    /// <summary>Removes every figure typed by hand in the current innings (back to what the balls say).</summary>
    [HttpDelete("match/{matchId:guid}/scorecard")]
    public async Task<IActionResult> ClearScorecard(Guid matchId) => From(await _manual.ClearAsync(matchId, UserId));

    [HttpPost("match/{matchId:guid}/ball")]
    public async Task<IActionResult> ScoreBall(Guid matchId, ScoreBallRequest request) => From(await _scoring.ScoreBallAsync(matchId, request, UserId));

    [HttpPost("match/{matchId:guid}/new-batter")]
    public async Task<IActionResult> NewBatter(Guid matchId, NewBatterRequest request) => From(await _scoring.NewBatterAsync(matchId, request));

    [HttpPost("match/{matchId:guid}/new-bowler")]
    public async Task<IActionResult> NewBowler(Guid matchId, NewBowlerRequest request) => From(await _scoring.NewBowlerAsync(matchId, request));

    [HttpPost("match/{matchId:guid}/power-surge")]
    public async Task<IActionResult> PowerSurge(Guid matchId, PowerSurgeRequest request) => From(await _scoring.PowerSurgeAsync(matchId, request));

    [HttpPost("match/{matchId:guid}/six-distance")]
    public async Task<IActionResult> SixDistance(Guid matchId, SixDistanceRequest request) => From(await _scoring.SetSixDistanceAsync(matchId, request));

    [HttpPost("match/{matchId:guid}/placement")]
    public async Task<IActionResult> Placement(Guid matchId, PlacementRequest request) => From(await _scoring.SetPlacementAsync(matchId, request));

    [HttpPost("match/{matchId:guid}/swap-strike")]
    public async Task<IActionResult> SwapStrike(Guid matchId) => From(await _scoring.SwapStrikeAsync(matchId));

    [HttpPost("match/{matchId:guid}/retire")]
    public async Task<IActionResult> Retire(Guid matchId, RetireRequest request) => From(await _scoring.RetireAsync(matchId, request, UserId));

    [HttpPost("match/{matchId:guid}/absent-hurt")]
    public async Task<IActionResult> AbsentHurt(Guid matchId, AbsentHurtRequest request) => From(await _scoring.AbsentHurtAsync(matchId, request, UserId));

    [HttpPost("match/{matchId:guid}/dead-ball")]
    public async Task<IActionResult> DeadBall(Guid matchId) => From(await _scoring.DeadBallAsync(matchId, UserId));

    [HttpPost("match/{matchId:guid}/revise")]
    public async Task<IActionResult> Revise(Guid matchId, ReviseInningsRequest request) => From(await _scoring.ReviseInningsAsync(matchId, request, UserId));

    [HttpPost("match/{matchId:guid}/penalty")]
    public async Task<IActionResult> Penalty(Guid matchId, PenaltyRequest request) => From(await _scoring.PenaltyAsync(matchId, request, UserId));
}
