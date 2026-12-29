using CricketStream.Domain.Entities;
namespace CricketStream.Application.Features.Reviews;

/// <summary>Pure rules for decision reviews and substitutions (no database, no HTTP).</summary>
public static class ReviewRules
{
    public const int ReviewsPerInnings = 2;          // unsuccessful reviews each side may lose in an innings
    public const int ImpactPlayersPerTeam = 1;
    public const int ImpactLastOver = 14;            // the Impact player may come on until the 14th over has been bowled

    public static readonly string[] Kinds = { "LBW", "Caught behind", "Run out", "Stumping", "Other" };

    /// <summary>The checks the third umpire makes for each kind of review, in order.</summary>
    public static List<string> Steps(string kind) => kind switch
    {
        "LBW" => new() { "Pitching", "Impact", "Wickets" },
        "Caught behind" => new() { "UltraEdge", "Ball tracking" },
        "Run out" or "Stumping" => new() { "Replays", "Crease line" },
        _ => new() { "Replays" },
    };

    /// <summary>A review is lost when the decision stands; an overturned decision or an umpire's call keeps it.</summary>
    public static bool IsLost(string outcome) => string.Equals(outcome, "Upheld", StringComparison.OrdinalIgnoreCase);

    public static string? CanonicalKind(string? kind) => Kinds.FirstOrDefault(k => string.Equals(k, kind?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string? CanonicalOutcome(string? outcome) => outcome?.Trim().Replace('’', '\'').ToLowerInvariant() switch
    {
        "overturned" => "Overturned", "upheld" => "Upheld", "umpire's call" or "umpires call" or "umpire call" => "Umpire's call", _ => null,
    };

    public static string? CanonicalFinalCall(string? call) => call?.Trim().ToLowerInvariant() switch { "out" => "Out", "not out" or "notout" => "Not out", _ => null };

    /// <summary>Reviews a side has left in one innings.</summary>
    public static int ReviewsLeft(IEnumerable<DecisionReview> reviews, Guid teamId, int inningsNumber) =>
        Math.Max(0, ReviewsPerInnings - reviews.Count(r => r.TeamId == teamId && r.InningsNumber == inningsNumber && r.IsDecided && r.ReviewLost));

    public static int ImpactLeft(IEnumerable<Substitution> subs, Guid teamId) =>
        Math.Max(0, ImpactPlayersPerTeam - subs.Count(s => s.TeamId == teamId && s.Kind == "Impact"));
}
