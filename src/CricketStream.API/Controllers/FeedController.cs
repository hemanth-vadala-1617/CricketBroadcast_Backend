using CricketStream.Application.Features.Feed;
using CricketStream.Contracts.Feed;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CricketStream.API.Controllers;

/// <summary>Live data feed of a match: settings, "Sync now", and the provider's list of current matches to pick from.</summary>
[Route("api/feed"), Authorize(Roles = Roles.Scoring)]
public class FeedController : ApiControllerBase {
    private readonly IFeedService _feed;
    private readonly IFeedImportService _import;
    private readonly IFeedKeyStore _keys;
    public FeedController(IFeedService feed, IFeedImportService import, IFeedKeyStore keys) { _feed = feed; _import = import; _keys = keys; }

    /// <summary>Create a match from the data feed (teams, players, venue, squads, toss). About 11 requests on the free plan.</summary>
    [HttpPost("import"), Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Import(FeedImportRequest request) => From(await _import.ImportAsync(request));

    /// <summary>Whether the provider's API key is set (the key itself is never sent back).</summary>
    [HttpGet("key")]
    public IActionResult KeyStatus() => Ok(new { hasApiKey = !string.IsNullOrWhiteSpace(_keys.Get()), keyFromConfiguration = _keys.FromConfiguration });

    /// <summary>Saves (or with "" removes) the provider's API key, kept on the server in App_Data.</summary>
    [HttpPut("key")]
    public IActionResult SaveKey(FeedKeyRequest request) {
        if (_keys.FromConfiguration) return Problem(detail: "The API key is set in the server configuration; change it there.", statusCode: 422);
        var key = request.ApiKey?.Trim() ?? "";
        if (key.Length > 200) return Problem(detail: "That does not look like an API key.", statusCode: 400);
        _keys.Save(key.Length == 0 ? null : key);
        return Ok(new { hasApiKey = key.Length > 0, keyFromConfiguration = false });
    }

    [HttpGet("match/{matchId:guid}")]
    public async Task<IActionResult> Get(Guid matchId) { var s = await _feed.GetAsync(matchId); return s is null ? NotFound() : Ok(s); }

    /// <summary>Which provider match to follow, auto-sync on/off, and (optionally) the API key.</summary>
    [HttpPut("match/{matchId:guid}")]
    public async Task<IActionResult> Save(Guid matchId, FeedSettingsRequest request) => From(await _feed.SaveAsync(matchId, request));

    /// <summary>Sync now: the score (1 request on the free plan), or with ?full=true the whole scorecard with batters and bowlers (10 requests).</summary>
    [HttpPost("match/{matchId:guid}/sync")]
    public async Task<IActionResult> Sync(Guid matchId, [FromQuery] bool full = false) => From(await _feed.SyncAsync(matchId, UserId, full));

    /// <summary>The provider's current matches (one request), to pick the one to follow.</summary>
    [HttpGet("current-matches")]
    public async Task<IActionResult> CurrentMatches() => From(await _feed.CurrentMatchesAsync());
}
