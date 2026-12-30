using CricketStream.Application.Common;
using CricketStream.Application.Features.Matches;
using CricketStream.Application.Interfaces;
using CricketStream.Contracts.Graphics;
using CricketStream.Contracts.Matches;
using CricketStream.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CricketStream.Application.Features.Graphics;

public interface IGraphicsService {
    Task<Result<MatchStateDto>> SetAsync(Guid matchId, string key, SetGraphicRequest request);
}

public class GraphicsService : IGraphicsService {
    /// <summary>The big cards that fill the middle of the picture. Only one of them is on air at a time: showing one takes the others down,
    /// so two cards never pile up on the stream. The scorebug, bottom cards, strips (banner, sponsors, disclaimer) and alerts are not in this set.</summary>
    public static readonly string[] OneAtATime = {
        "FullScorecard", "TeamLineup", "Photo", "SessionSummary", "PitchReport", "Subscriber", "CareerMilestone", "SuperChat", "Poll", "ChatShoutout",
        "SocialHandles", "Partnership", "OverComparison", "WagonWheel", "PitchMap", "HeadToHead", "WinWorm", "ScorecardFow", "MatchSummary", "Review", "ImpactPlayer", "PlayerIntro",
    };

    private readonly ICricketDbContext _db;
    private readonly MatchCommitter _committer;
    public GraphicsService(ICricketDbContext db, MatchCommitter committer) { _db = db; _committer = committer; }

    public async Task<Result<MatchStateDto>> SetAsync(Guid matchId, string key, SetGraphicRequest request) {
        var canonical = MatchStateBuilder.GraphicKeys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        if (canonical is null)
            return Result<MatchStateDto>.Fail(Fail.Validation($"Unknown graphic '{key}'. Valid: {string.Join(", ", MatchStateBuilder.GraphicKeys)}."));

        var match = await _db.Matches.FirstOrDefaultAsync(m => m.Id == matchId);
        if (match is null) return Result<MatchStateDto>.Fail(Fail.NotFound("Match not found."));

        var payload = request.Payload is { ValueKind: not System.Text.Json.JsonValueKind.Null and not System.Text.Json.JsonValueKind.Undefined } p ? p.GetRawText() : null;
        if (canonical == "Banner" && request.IsVisible) {
            var hasContent = request.Payload is { ValueKind: System.Text.Json.JsonValueKind.Object } o &&
                ((o.TryGetProperty("text", out var t) && !string.IsNullOrWhiteSpace(t.GetString())) ||
                 (o.TryGetProperty("imageUrl", out var i) && !string.IsNullOrWhiteSpace(i.GetString())));
            if (!hasContent) return Result<MatchStateDto>.Fail(Fail.Validation("A banner needs text or an image."));
        }
        // typed-text graphics: the overlay needs the words; keep them short enough to fit the picture
        var textLimits = new Dictionary<string, (int Max, string What)> { ["Disclaimer"] = (240, "disclaimer"), ["PitchReport"] = (160, "pitch report"), ["Subscriber"] = (60, "subscriber name"), ["Alert"] = (60, "alert") };
        if (textLimits.TryGetValue(canonical, out var limit) && request.IsVisible) {
            var typed = request.Payload is { ValueKind: System.Text.Json.JsonValueKind.Object } tp && tp.TryGetProperty("text", out var tt) && tt.ValueKind == System.Text.Json.JsonValueKind.String ? tt.GetString() : null;
            if (string.IsNullOrWhiteSpace(typed)) return Result<MatchStateDto>.Fail(Fail.Validation($"Type the {limit.What} to show."));
            if (typed.Trim().Length > limit.Max) return Result<MatchStateDto>.Fail(Fail.Validation($"Keep the {limit.What} to {limit.Max} characters."));
        }
        if (canonical == "CareerMilestone" && request.IsVisible) {
            // "49 centuries, 1 more to 50": who, what is being counted, the count so far and the milestone he is heading for
            if (request.Payload is not { ValueKind: System.Text.Json.JsonValueKind.Object } cm) return Result<MatchStateDto>.Fail(Fail.Validation("Pick the player, what is counted, the count so far and the milestone."));
            string? Str(string n) => cm.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString()?.Trim() : null;
            int? Num(string n) => cm.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
            var who = Str("name"); var stat = Str("stat"); var current = Num("current"); var target = Num("target");
            if (string.IsNullOrEmpty(who)) return Result<MatchStateDto>.Fail(Fail.Validation("Type or pick the player's name."));
            if (who.Length > 60) return Result<MatchStateDto>.Fail(Fail.Validation("Keep the name to 60 characters."));
            if (string.IsNullOrEmpty(stat)) return Result<MatchStateDto>.Fail(Fail.Validation("Say what is counted (centuries, sixes, wickets...)."));
            if (stat.Length > 30) return Result<MatchStateDto>.Fail(Fail.Validation("Keep what is counted to 30 characters."));
            if (current is null or < 0 or > 100000) return Result<MatchStateDto>.Fail(Fail.Validation("The count so far must be a number from 0 to 100000."));
            if (target is null or < 1 or > 100000) return Result<MatchStateDto>.Fail(Fail.Validation("The milestone must be a number from 1 to 100000."));
        }
        if (request.IsVisible && AudienceGraphics.Check(canonical, request.Payload) is { } audienceError)
            return Result<MatchStateDto>.Fail(Fail.Validation(audienceError));
        if (canonical == "Photo" && request.IsVisible) {
            // a pop-up photo: an uploaded image (served from /uploads) or an http(s) address, and an optional short caption
            var url = request.Payload is { ValueKind: System.Text.Json.JsonValueKind.Object } po && po.TryGetProperty("url", out var u) && u.ValueKind == System.Text.Json.JsonValueKind.String ? u.GetString() : null;
            if (string.IsNullOrWhiteSpace(url)) return Result<MatchStateDto>.Fail(Fail.Validation("Upload or pick a photo to show."));
            if (!url.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                return Result<MatchStateDto>.Fail(Fail.Validation("The photo must be an uploaded image or an http(s) address."));
            var caption = request.Payload!.Value.TryGetProperty("caption", out var cp) && cp.ValueKind == System.Text.Json.JsonValueKind.String ? cp.GetString() : null;
            if (caption is { Length: > 100 }) return Result<MatchStateDto>.Fail(Fail.Validation("Keep the caption to 100 characters."));
            // how big: the whole picture, three quarters of it, or the small frame (nothing sent = small, as before)
            var size = request.Payload!.Value.TryGetProperty("size", out var sz) && sz.ValueKind == System.Text.Json.JsonValueKind.String ? sz.GetString() : null;
            if (size is not null && size is not ("full" or "large" or "small")) return Result<MatchStateDto>.Fail(Fail.Validation("Photo size must be full, large or small."));
        }
        if (canonical == "PlayerIntro" && request.IsVisible) {
            // the player to introduce: someone in the playing XI of either team
            var raw = request.Payload is { ValueKind: System.Text.Json.JsonValueKind.Object } ip && ip.TryGetProperty("playerId", out var pid) && pid.ValueKind == System.Text.Json.JsonValueKind.String ? pid.GetString() : null;
            if (!Guid.TryParse(raw, out var playerId)) return Result<MatchStateDto>.Fail(Fail.Validation("Pick which player to introduce (payload.playerId)."));
            if (await _db.MatchPlayers.CountAsync(mp => mp.MatchId == matchId && mp.PlayerId == playerId && mp.IsPlayingXI) == 0)
                return Result<MatchStateDto>.Fail(Fail.Unprocessable("That player is not in the playing XI of this match."));
        }
        if (canonical == "TeamLineup" && request.IsVisible) {
            // the overlay needs to know WHICH team's playing XI to roll out: one of the two teams, or "both" side by side
            var raw = request.Payload is { ValueKind: System.Text.Json.JsonValueKind.Object } lp && lp.TryGetProperty("teamId", out var tid) ? tid.GetString() : null;
            if (string.Equals(raw, "both", StringComparison.OrdinalIgnoreCase)) {
                foreach (var team in new[] { match.HomeTeamId, match.AwayTeamId })
                    if (await _db.MatchPlayers.CountAsync(mp => mp.MatchId == matchId && mp.TeamId == team && mp.IsPlayingXI) == 0)
                        return Result<MatchStateDto>.Fail(Fail.Unprocessable("Both teams need a playing XI to show them together. Set the squads first."));
            } else {
                var teamId = Guid.TryParse(raw, out var parsed) ? parsed : (Guid?)null;
                if (teamId is null || (teamId != match.HomeTeamId && teamId != match.AwayTeamId))
                    return Result<MatchStateDto>.Fail(Fail.Validation("Pick which team's playing XI to show (payload.teamId must be one of the two teams, or \"both\")."));
                var xi = await _db.MatchPlayers.CountAsync(mp => mp.MatchId == matchId && mp.TeamId == teamId && mp.IsPlayingXI);
                if (xi == 0) return Result<MatchStateDto>.Fail(Fail.Unprocessable("That team has no playing XI yet. Set the squads first."));
            }
        }

        var row = await _db.OverlayGraphicStates.FirstOrDefaultAsync(g => g.MatchId == matchId && g.GraphicKey == canonical);
        if (row is null) {
            row = new OverlayGraphicState { MatchId = matchId, GraphicKey = canonical };
            _db.OverlayGraphicStates.Add(row);
        }
        if (request.IsVisible && OneAtATime.Contains(canonical)) {
            var others = await _db.OverlayGraphicStates.Where(g => g.MatchId == matchId && g.IsVisible && g.GraphicKey != canonical && OneAtATime.Contains(g.GraphicKey)).ToListAsync();
            foreach (var o in others) { o.IsVisible = false; o.UpdatedAt = DateTimeOffset.UtcNow; }
        }
        row.IsVisible = request.IsVisible;
        if (payload is not null || !request.IsVisible) row.PayloadJson = payload ?? row.PayloadJson;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        return await _committer.CommitAsync(match);
    }
}

