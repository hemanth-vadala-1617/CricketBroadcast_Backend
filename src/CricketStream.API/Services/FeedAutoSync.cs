using CricketStream.Application.Features.Feed;
using CricketStream.Domain.Enums;
using CricketStream.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CricketStream.API.Services;

/// <summary>
/// Auto-sync: for every match with the feed switched on and play in progress, one SCORE sync (1 request; the full scorecard costs 10)
/// every Feed:AutoSyncMinutes (default 3: about 70 requests for a T20, inside the free plan's 100 a day). Batter and bowler figures come
/// from the scorer's "Full scorecard" button or the pad. A failed sync also waits the full interval, so a bad key never burns the quota.
/// Switching auto-sync off (or never on) leaves only the scorer's "Sync now" button.
/// </summary>
public sealed class FeedAutoSync : BackgroundService
{
    private static readonly MatchStatus[] Playing = { MatchStatus.Live, MatchStatus.InningsBreak, MatchStatus.RainDelay, MatchStatus.Paused };
    private readonly IServiceScopeFactory _scopes;
    private readonly FeedOptions _options;
    private readonly ILogger<FeedAutoSync> _log;

    public FeedAutoSync(IServiceScopeFactory scopes, FeedOptions options, ILogger<FeedAutoSync> log) { _scopes = scopes; _options = options; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        do
        {
            try { await TickAsync(stop); }
            catch (Exception e) when (e is not OperationCanceledException) { _log.LogWarning(e, "Feed auto-sync failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    private async Task TickAsync(CancellationToken stop)
    {
        var due = DateTimeOffset.UtcNow.AddMinutes(-Math.Clamp(_options.AutoSyncMinutes, 1, 60));
        List<Guid> ids;
        using (var scope = _scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CricketDbContext>();
            var on = await db.Matches.AsNoTracking()
                .Where(m => m.FeedEnabled && m.FeedMatchId != null && Playing.Contains(m.Status))
                .Select(m => new { m.Id, m.FeedLastSyncAt }).ToListAsync(stop);
            ids = on.Where(m => m.FeedLastSyncAt is null || m.FeedLastSyncAt < due).Select(m => m.Id).ToList();
        }
        foreach (var id in ids)
        {
            using var scope = _scopes.CreateScope();   // one scope per sync, like one request
            var r = await scope.ServiceProvider.GetRequiredService<IFeedService>().SyncAsync(id, "data-feed", full: false);
            if (!r.Succeeded) _log.LogInformation("Feed auto-sync for {Match}: {Why}", id, r.Error!.Message);
        }
    }
}
