using System.Text.Json;

namespace CricketStream.Application.Features.Graphics;

/// <summary>Checks the typed payloads of the audience graphics (super chat, poll, shout-out, sponsors, social handles). Returns the problem, or null.</summary>
public static class AudienceGraphics
{
    public static readonly string[] Platforms = { "youtube", "instagram", "facebook", "x", "whatsapp", "telegram" };

    /// <summary>The optional picks of the data cards: a batter and bowler (head to head), an innings (scorecard), the player of the match (summary).
    /// No payload means "work it out from the match".</summary>
    private static string? CheckPick(string key, JsonElement? payload)
    {
        if (payload is not { ValueKind: JsonValueKind.Object } p) return null;
        string? Pick(string n)
        {
            if (!p.TryGetProperty(n, out var v) || v.ValueKind is JsonValueKind.Null) return null;
            return v.ValueKind == JsonValueKind.String && (v.GetString() is "" || Guid.TryParse(v.GetString(), out _)) ? null : $"{n} must be a player id.";
        }
        switch (key)
        {
            case "HeadToHead": return Pick("batterId") ?? Pick("bowlerId");
            case "MatchSummary": return Pick("playerOfMatchId");
            default:
                if (p.TryGetProperty("inningsNumber", out var n) && n.ValueKind != JsonValueKind.Null && (n.ValueKind != JsonValueKind.Number || !n.TryGetInt32(out var i) || i is < 1 or > 8)) return "Pick an innings from 1 to 8.";
                return null;
        }
    }

    public static string? Check(string key, JsonElement? payload)
    {
        if (key is "HeadToHead" or "ScorecardFow" or "MatchSummary") return CheckPick(key, payload);
        if (key is not ("SuperChat" or "Poll" or "ChatShoutout" or "Sponsors" or "SocialHandles")) return null;
        if (payload is not { ValueKind: JsonValueKind.Object } p) return "Fill in the details to show.";
        string? Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
        string? Text(string n, string what, int max, bool required)
        {
            var v = Str(p, n);
            if (string.IsNullOrEmpty(v)) return required ? $"Type the {what}." : null;
            return v.Length > max ? $"Keep the {what} to {max} characters." : null;
        }
        switch (key)
        {
            case "SuperChat":
            {
                var kind = Str(p, "kind");
                if (kind is not ("superchat" or "member")) return "Pick Super Chat or New member.";
                return Text("name", "viewer's name", 40, true) ?? Text("amount", "amount", 20, kind == "superchat") ?? Text("message", "message", 120, false);
            }
            case "ChatShoutout":
                return Text("name", "viewer's name", 40, true) ?? Text("message", "comment", 140, true);
            case "Poll":
            {
                var q = Text("question", "question", 100, true);
                if (q is not null) return q;
                if (!p.TryGetProperty("options", out var opts) || opts.ValueKind != JsonValueKind.Array) return "Add 2 to 4 options.";
                var items = opts.EnumerateArray().ToList();
                if (items.Count is < 2 or > 4) return "A poll needs 2 to 4 options.";
                foreach (var o in items)
                {
                    var label = o.ValueKind == JsonValueKind.Object ? Str(o, "label") : null;
                    if (string.IsNullOrEmpty(label)) return "Every option needs a label.";
                    if (label.Length > 40) return "Keep each option to 40 characters.";
                    if (o.TryGetProperty("votes", out var v) && (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n) || n is < 0 or > 1_000_000)) return "Votes must be a number from 0 to 1,000,000.";
                }
                return null;
            }
            case "Sponsors":
            {
                if (!p.TryGetProperty("items", out var arr) || arr.ValueKind != JsonValueKind.Array) return "Add at least one sponsor.";
                var items = arr.EnumerateArray().ToList();
                if (items.Count is < 1 or > 6) return "Show 1 to 6 sponsors.";
                foreach (var s in items)
                {
                    var name = s.ValueKind == JsonValueKind.Object ? Str(s, "name") : null;
                    var logo = s.ValueKind == JsonValueKind.Object ? Str(s, "logoUrl") : null;
                    if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(logo)) return "Each sponsor needs a name or a logo.";
                    if (name is { Length: > 40 }) return "Keep each sponsor name to 40 characters.";
                    if (!string.IsNullOrEmpty(logo) && !logo.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase) && !logo.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !logo.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        return "A sponsor logo must be an uploaded image or an http(s) address.";
                }
                return Text("heading", "heading", 40, false);
            }
            case "SocialHandles":
            {
                if (!p.TryGetProperty("items", out var arr) || arr.ValueKind != JsonValueKind.Array) return "Add at least one handle.";
                var items = arr.EnumerateArray().ToList();
                if (items.Count is < 1 or > 5) return "Show 1 to 5 handles.";
                foreach (var s in items)
                {
                    var platform = s.ValueKind == JsonValueKind.Object ? Str(s, "platform") : null;
                    var handle = s.ValueKind == JsonValueKind.Object ? Str(s, "handle") : null;
                    if (platform is null || !Platforms.Contains(platform)) return "Pick a platform for each handle.";
                    if (string.IsNullOrEmpty(handle)) return "Every platform needs its handle.";
                    if (handle.Length > 40) return "Keep each handle to 40 characters.";
                }
                return null;
            }
        }
        return null;
    }
}
