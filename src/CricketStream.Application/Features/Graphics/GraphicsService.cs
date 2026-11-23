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
        if (canonical == "Photo" && request.IsVisible) {
            // a pop-up photo: an uploaded image (served from /uploads) or an http(s) address, and an optional short caption
            var url = request.Payload is { ValueKind: System.Text.Json.JsonValueKind.Object } po && po.TryGetProperty("url", out var u) && u.ValueKind == System.Text.Json.JsonValueKind.String ? u.GetString() : null;
            if (string.IsNullOrWhiteSpace(url)) return Result<MatchStateDto>.Fail(Fail.Validation("Upload or pick a photo to show."));
            if (!url.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                return Result<MatchStateDto>.Fail(Fail.Validation("The photo must be an uploaded image or an http(s) address."));
            var caption = request.Payload!.Value.TryGetProperty("caption", out var cp) && cp.ValueKind == System.Text.Json.JsonValueKind.String ? cp.GetString() : null;
            if (caption is { Length: > 100 }) return Result<MatchStateDto>.Fail(Fail.Validation("Keep the caption to 100 characters."));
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
        row.IsVisible = request.IsVisible;
        if (payload is not null || !request.IsVisible) row.PayloadJson = payload ?? row.PayloadJson;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        return await _committer.CommitAsync(match);
    }
}

