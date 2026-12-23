namespace CricketStream.Application.Features.Matches;

/// <summary>A simple, explainable estimate of the chasing side's chance in a limited-overs match. Not a DLS or a betting model: it
/// compares the runs the batting side can be expected to score from the balls left (their pace so far, blended with the pace the
/// target was set at, cut down for wickets lost) with the runs still needed, and turns the gap into a percentage.</summary>
public static class WinEstimator
{
    /// <param name="target">Runs the chasing side must reach to win.</param>
    public static int ChasePercent(int target, int runs, int wickets, int ballsUsed, int totalBalls)
    {
        var need = target - runs;
        if (need <= 0) return 100;
        var left = totalBalls - ballsUsed;
        if (wickets >= 10 || left <= 0) return 0;

        var targetPace = Math.Max(0.1, (target - 1.0) / Math.Max(1, totalBalls));            // runs a ball the target was set at
        var weight = Math.Min(1.0, ballsUsed / Math.Max(1.0, totalBalls * 0.5));
        var pace = ballsUsed == 0 ? targetPace : weight * (runs / (double)ballsUsed) + (1 - weight) * targetPace;
        var inHand = Math.Pow((10 - wickets) / 10.0, 0.8);
        var expected = left * pace * inHand;
        var spread = 3 + 1.4 * Math.Sqrt(expected);                                          // the more runs still to come, the more can change
        var p = 1 / (1 + Math.Exp(-(expected - need) / spread));
        return Math.Clamp((int)Math.Round(p * 100), 1, 99);
    }
}
