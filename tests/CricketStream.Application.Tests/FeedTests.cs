using System.Text.Json;
using CricketStream.Application.Features.Feed;
using CricketStream.Application.Features.Matches;
using CricketStream.Application.Features.Scoring;
using CricketStream.Contracts.Feed;
using CricketStream.Contracts.Matches;
using CricketStream.Infrastructure.Feed;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CricketStream.Application.Tests;

sealed class FakeFeedProvider : IFeedProvider
{
    public FeedScorecard Next { get; set; } = new();
    public Exception? Throw { get; set; }
    public int Calls { get; private set; }
    public string Name => "Fake";
    public int FullCalls { get; private set; }
    public Task<FeedScorecard> GetScorecardAsync(string apiKey, string matchId, CancellationToken ct = default)
    {
        Calls++; FullCalls++;
        if (Throw is not null) throw Throw;
        return Task.FromResult(Next);
    }
    /// <summary>Score only, as match_info gives it: the same totals, no batters or bowlers.</summary>
    public Task<FeedScorecard> GetScoreAsync(string apiKey, string matchId, CancellationToken ct = default)
    {
        Calls++;
        if (Throw is not null) throw Throw;
        return Task.FromResult(new FeedScorecard
        {
            HitsToday = Next.HitsToday, HitsLimit = Next.HitsLimit,
            Innings = Next.Innings.Select(i => new FeedInnings { Name = i.Name, Runs = i.Runs, Wickets = i.Wickets, Overs = i.Overs }).ToList(),
        });
    }
    public FeedMatchInfo Info { get; set; } = new();
    public List<FeedSquadTeam> Squads { get; set; } = new();
    public Task<FeedMatchInfo> GetMatchInfoAsync(string apiKey, string matchId, CancellationToken ct = default)
    {
        Calls++;
        if (Throw is not null) throw Throw;
        return Task.FromResult(Info);
    }
    public Task<List<FeedSquadTeam>> GetSquadAsync(string apiKey, string matchId, CancellationToken ct = default) { Calls++; return Task.FromResult(Squads); }
    public Task<(List<FeedMatchSummary> Matches, int? HitsToday, int? HitsLimit)> CurrentMatchesAsync(string apiKey, CancellationToken ct = default) =>
        Task.FromResult((new List<FeedMatchSummary> { new("m1", "India vs Australia, 1st ODI", "Live", new[] { "India", "Australia" }) }, (int?)3, (int?)100));
}

sealed class MemoryKeyStore : IFeedKeyStore
{
    public string? Key { get; set; }
    public string? Get() => Key;
    public void Save(string? key) => Key = key;
    public bool FromConfiguration => false;
}

public class FeedTests
{
    private static (FeedService Feed, FakeFeedProvider Provider, MemoryKeyStore Keys) Build(MatchFixture f)
    {
        var provider = new FakeFeedProvider();
        var keys = new MemoryKeyStore { Key = "test-key" };
        var feed = new FeedService(f.Db, provider, keys, f.Sp.GetRequiredService<IMatchStateService>(), f.Manual, new FeedOptions(3));
        return (feed, provider, keys);
    }

    private static FeedScorecard Card(int runs, int wkts, string overs, params FeedBatter[] batters) => new()
    {
        HitsToday = 12, HitsLimit = 100,
        Innings = { new FeedInnings { Name = "India Inning 1", Runs = runs, Wickets = wkts, Overs = overs, Extras = 4, Batters = batters.ToList(),
            Bowlers = { new FeedBowler("Aus 11", "3.2", 0, 25, 1) } } },
    };

    // ---------- name matching ----------
    [Fact]
    public void Provider_names_are_matched_to_the_squad_by_full_name_surname_or_a_saved_link()
    {
        var squad = new List<PlayerLiteDto>
        {
            new() { Id = Guid.NewGuid(), Name = "Virat Kohli", ShortName = "V Kohli" },
            new() { Id = Guid.NewGuid(), Name = "Rohit Sharma", ShortName = "R Sharma" },
            new() { Id = Guid.NewGuid(), Name = "Ishant Sharma", ShortName = "I Sharma" },
            new() { Id = Guid.NewGuid(), Name = "Rishabh Pant", ShortName = "R Pant" },
        };
        Assert.Equal(squad[0].Id, FeedMapper.MatchPlayer("Virat Kohli (c)", squad));
        Assert.Equal(squad[3].Id, FeedMapper.MatchPlayer("†Rishabh Pant", squad));
        Assert.Equal(squad[1].Id, FeedMapper.MatchPlayer("R Sharma", squad));        // surname shared, first initial decides
        Assert.Equal(squad[0].Id, FeedMapper.MatchPlayer("Kohli", squad));           // only one Kohli
        Assert.Null(FeedMapper.MatchPlayer("Sharma", squad));                        // two Sharmas: not guessed
        Assert.Null(FeedMapper.MatchPlayer("Steve Smith", squad));
        var link = new Dictionary<string, Guid> { [FeedMapper.Normalise("Hitman")] = squad[1].Id };
        Assert.Equal(squad[1].Id, FeedMapper.MatchPlayer("Hitman", squad, link));
    }

    // ---------- the provider's JSON ----------
    [Fact]
    public void A_CricketData_scorecard_response_is_read_into_figures()
    {
        const string json = """
        { "status": "success", "info": { "hitsToday": 37, "hitsLimit": 100 },
          "data": { "name": "India vs Australia, 1st ODI", "status": "India opt to bat", "matchEnded": false,
            "score": [ { "r": 85, "w": 2, "o": 10.2, "inning": "India Inning 1" } ],
            "scorecard": [ { "inning": "India Inning 1", "extras": { "r": 6, "b": 1 },
              "batting": [ { "batsman": { "id": "a", "name": "Rohit Sharma" }, "dismissal-text": "c Smith b Starc", "r": 40, "b": 30, "4s": 5, "6s": 1, "sr": 133.3 },
                           { "batsman": { "id": "b", "name": "Shubman Gill" }, "dismissal-text": "batting", "r": "22", "b": "20", "4s": 2, "6s": 0 } ],
              "bowling": [ { "bowler": { "id": "c", "name": "Mitchell Starc" }, "o": 5.2, "m": 1, "r": 30, "w": 1, "nb": 0, "wd": 1, "eco": 5.6 } ] } ] } }
        """;
        var card = CricketDataProvider.ParseScorecard(JsonDocument.Parse(json));
        Assert.Equal(37, card.HitsToday); Assert.Equal(100, card.HitsLimit);
        var inn = Assert.Single(card.Innings);
        Assert.Equal((85, 2, "10.2", 6), (inn.Runs!.Value, inn.Wickets!.Value, inn.Overs, inn.Extras!.Value));
        Assert.Equal(new FeedBatter("Rohit Sharma", 40, 30, 5, 1, "c Smith b Starc"), inn.Batters[0]);
        Assert.Equal(22, inn.Batters[1].Runs);                                         // numbers sent as text are read too
        Assert.Equal(new FeedBowler("Mitchell Starc", "5.2", 1, 30, 1), inn.Bowlers[0]);
    }

    // ---------- a whole sync through the real services ----------
    [Fact]
    public async Task Sync_now_writes_the_feed_figures_and_ball_by_ball_carries_on_from_them()
    {
        using var f = await MatchFixture.CreateAsync();
        var (feed, provider, _) = Build(f);
        Assert.True((await feed.SaveAsync(f.MatchId, new FeedSettingsRequest { FeedMatchId = "m1" })).Succeeded);
        provider.Next = Card(85, 1, "10.2",
            new FeedBatter("Ind 1", 40, 30, 5, 1, "c Aus 3 b Aus 11"),
            new FeedBatter("Ind 2", 30, 25, 3, 0, "batting"),
            new FeedBatter("Ind 3", 11, 7, 1, 0, "batting"),
            new FeedBatter("Somebody Else", 0, 0, 0, 0, "did not bat"));

        var r = await feed.SyncAsync(f.MatchId, MatchFixture.User, full: true);
        Assert.True(r.Succeeded, r.Error?.Message);
        var s = r.Value!.State;
        Assert.Equal(85, s.Innings!.Runs); Assert.Equal(1, s.Innings.Wickets); Assert.Equal("10.2", s.Innings.Overs);
        Assert.Contains("Somebody Else", r.Value.AddedPlayers);   // a name no squad had is added, not skipped
        Assert.Contains("12/100 requests today", r.Value.Feed.Status);
        var line = s.Scorecard[0].Batting.Single(b => b.PlayerId == f.IndiaXI[0].Id);
        Assert.Equal("out", line.Status); Assert.Equal("c Aus 3 b Aus 11", line.DismissalText);
        // the man who replaced the dismissed opener is at the crease, the other opener kept his place
        Assert.Equal(new[] { f.IndiaXI[1].Id, f.IndiaXI[2].Id }.OrderBy(x => x), new[] { s.Innings.Striker!.PlayerId, s.Innings.NonStriker!.PlayerId }.OrderBy(x => x));
        Assert.Equal(f.IndiaXI[1].Id, s.Innings.NonStriker!.PlayerId);

        // the scorer carries on by hand in the middle: one four on the pad
        var after = await f.Ball(4, boundary: true);
        Assert.Equal(89, after.Innings!.Runs);
        Assert.Equal("10.3", after.Innings.Overs);

        // the next sync sets the figures to the feed's again (the feed has caught up with that four, and one more ball)
        provider.Next = Card(89, 1, "10.4",
            new FeedBatter("Ind 1", 40, 30, 5, 1, "c Aus 3 b Aus 11"),
            new FeedBatter("Ind 2", 30, 25, 3, 0, "batting"),
            new FeedBatter("Ind 3", 15, 9, 2, 0, "batting"));
        s = (await feed.SyncAsync(f.MatchId, MatchFixture.User, full: true)).Value!.State;
        Assert.Equal(89, s.Innings!.Runs); Assert.Equal("10.4", s.Innings.Overs);
        Assert.Equal(15, s.Innings.Striker!.PlayerId == f.IndiaXI[2].Id ? s.Innings.Striker.Runs : s.Innings.NonStriker!.Runs);
    }

    [Fact]
    public async Task A_failed_sync_changes_nothing_and_says_why()
    {
        using var f = await MatchFixture.CreateAsync();
        var (feed, provider, keys) = Build(f);
        await f.Ball(1);

        Assert.False((await feed.SyncAsync(f.MatchId, MatchFixture.User)).Succeeded);         // no feed match picked yet
        await feed.SaveAsync(f.MatchId, new FeedSettingsRequest { FeedMatchId = "m1" });
        provider.Throw = new FeedException("Data feed: Invalid API Key");
        var r = await feed.SyncAsync(f.MatchId, MatchFixture.User);
        Assert.False(r.Succeeded);
        Assert.Contains("Invalid API Key", r.Error!.Message);
        Assert.Contains("Invalid API Key", (await feed.GetAsync(f.MatchId))!.Status);
        Assert.Equal(1, (await f.Matches.GetStateAsync(f.MatchId))!.Innings!.Runs);

        // figures the server would refuse (more overs than the innings has) are not half-written
        provider.Throw = null;
        provider.Next = Card(300, 1, "25.0", new FeedBatter("Ind 1", 100, 60, 10, 5, "batting"));
        Assert.False((await feed.SyncAsync(f.MatchId, MatchFixture.User, full: true)).Succeeded);
        var st = (await f.Matches.GetStateAsync(f.MatchId))!;
        Assert.Equal(1, st.Innings!.Runs);
        Assert.False(st.Innings.HasManualFigures);

        keys.Key = null;
        Assert.False((await feed.SyncAsync(f.MatchId, MatchFixture.User)).Succeeded);
    }

    [Fact]
    public async Task Auto_sync_needs_a_feed_match_and_a_key_and_can_be_switched_off()
    {
        using var f = await MatchFixture.CreateAsync();
        var (feed, _, keys) = Build(f);
        Assert.False((await feed.SaveAsync(f.MatchId, new FeedSettingsRequest { AutoSync = true })).Succeeded);
        var on = await feed.SaveAsync(f.MatchId, new FeedSettingsRequest { FeedMatchId = "m1", AutoSync = true });
        Assert.True(on.Value!.AutoSync);
        Assert.True(on.Value.HasApiKey);
        var off = await feed.SaveAsync(f.MatchId, new FeedSettingsRequest { FeedMatchId = "m1", AutoSync = false, ApiKey = "" });
        Assert.False(off.Value!.AutoSync);
        Assert.Null(keys.Key);
        Assert.False(off.Value.HasApiKey);
    }

    // ---------- the provider's REAL responses (saved from api.cricapi.com, key removed) ----------
    private static FeedScorecard Real(string file) =>
        CricketDataProvider.ParseScorecard(JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", file))));

    [Fact]
    public void A_real_full_scorecard_is_read_with_every_batter_and_bowler()
    {
        var card = Real("cricketdata_match_scorecard.json");
        Assert.Equal((11, 100), (card.HitsToday!.Value, card.HitsLimit!.Value));
        Assert.True(card.Ended);
        Assert.Equal(2, card.Innings.Count);
        var first = card.Innings[0];
        Assert.Equal("pakistan women Inning 1", first.Name);
        Assert.Equal((107, 10, "18.4"), (first.Runs!.Value, first.Wickets!.Value, first.Overs));
        Assert.Equal(new FeedBatter("Sadaf Shamas", 7, 7, 1, 0, "c Alana Dalzell b Georgina Dempsey"), first.Batters[0]);
        Assert.Equal(new FeedBowler("Georgina Dempsey", "3", 0, 22, 1), first.Bowlers[0]);
        Assert.All(card.Innings, i => Assert.NotEmpty(i.Batters));
        Assert.Equal("not out", card.Innings[1].Batters[0].DismissalText);
        Assert.True(FeedMapper.IsNotOut(card.Innings[1].Batters[0].DismissalText));
        Assert.Equal((111, 1, "13.2"), (card.Innings[1].Runs!.Value, card.Innings[1].Wickets!.Value, card.Innings[1].Overs));
    }

    [Fact]
    public void A_real_match_info_gives_the_score_of_each_innings()
    {
        var info = Real("cricketdata_match_info.json");
        Assert.Equal(2, info.Innings.Count);
        Assert.Equal((107, 10, "18.4"), (info.Innings[0].Runs!.Value, info.Innings[0].Wickets!.Value, info.Innings[0].Overs));
        Assert.Empty(info.Innings[0].Batters);
    }

    [Fact]
    public async Task An_innings_labelled_with_both_teams_is_found_by_its_place()
    {
        // CricketData.org labels the chase "Pakistan Women,Ireland Women Inning 1": here "India,Australia Inning 1" is Australia's innings
        using var f = await MatchFixture.CreateAsync();
        f.Ok(await f.Manual.SetAsync(f.MatchId, new CricketStream.Contracts.Scoring.ManualScorecardRequest { Runs = 150, Wickets = 10, Overs = "19.0" }, MatchFixture.User));
        var st = await f.StartInningsAsync();
        Assert.Equal(f.Australia.Id, st.Innings!.BattingTeam.Id);
        var feed = new FeedScorecard { Innings =
        {
            new FeedInnings { Name = "india Inning 1", Runs = 150, Wickets = 10, Overs = "19" },
            new FeedInnings { Name = "India,Australia Inning 1", Runs = 40, Wickets = 1, Overs = "5.2" },
        } };
        Assert.Equal("India,Australia Inning 1", FeedMapper.PickInnings(feed, st)!.Name);
        // and an innings named only after the other side is never taken for ours
        var wrong = new FeedScorecard { Innings = { new FeedInnings { Name = "india Inning 1" }, new FeedInnings { Name = "India Inning 2" } } };
        Assert.Null(FeedMapper.PickInnings(wrong, st));
    }

    [Fact]
    public async Task A_synced_scorecard_keeps_the_feed_batting_order_and_works_out_missing_extras()
    {
        using var f = await MatchFixture.CreateAsync(MatchFixture.TestRules(), startInnings: false);   // a Test, like NZ v India
        // India's innings joined late: the two batters now at the crease (Ind 4, Ind 5) are put in first, as on the live scorecard
        f.Ok(await f.Matches.StartInningsAsync(f.MatchId, new StartInningsRequest
            { BattingTeamId = f.India.Id, StrikerId = f.IndiaXI[4].Id, NonStrikerId = f.IndiaXI[3].Id, BowlerId = f.AusXI[10].Id }));
        var (feed, provider, _) = Build(f);
        await feed.SaveAsync(f.MatchId, new FeedSettingsRequest { FeedMatchId = "m1" });
        provider.Next = new FeedScorecard { Innings = { new FeedInnings { Name = "India Inning 1", Runs = 300, Wickets = 3, Overs = "70.2", Extras = null,   // "extras": {}
            Batters =
            {
                new FeedBatter("Ind 1", 85, 89, 16, 0, "c Aus 5 b Aus 10"), new FeedBatter("Ind 2", 100, 200, 9, 2, "b Aus 9"),
                new FeedBatter("Ind 3", 50, 100, 5, 0, "b Aus 8"), new FeedBatter("Ind 4", 30, 40, 3, 0, "batting"), new FeedBatter("Ind 5", 20, 15, 2, 1, "batting"),
            },
            Bowlers = { new FeedBowler("Aus 11", "20", 2, 90, 1), new FeedBowler("Aus 9", "25", 5, 100, 1), new FeedBowler("Aus 10", "25.2", 3, 85, 1) } } } };

        var s = (await feed.SyncAsync(f.MatchId, MatchFixture.User, full: true)).Value!.State;
        var card = s.Scorecard.Single();
        Assert.Equal(new[] { "Ind 1", "Ind 2", "Ind 3", "Ind 4", "Ind 5" }, card.Batting.Select(b => b.Name));
        Assert.Equal(new[] { "Aus 11", "Aus 9", "Aus 10" }, card.Bowling.Select(b => b.Name));
        Assert.Equal(15, card.Extras);                                         // 300 - (85 + 100 + 50 + 30 + 20)
        Assert.Equal(300, s.Innings!.Runs);
    }

    [Fact]
    public async Task A_score_sync_moves_the_total_only_and_costs_one_request()
    {
        using var f = await MatchFixture.CreateAsync();
        var (feed, provider, _) = Build(f);
        await feed.SaveAsync(f.MatchId, new FeedSettingsRequest { FeedMatchId = "m1" });
        await f.Ball(4, boundary: true);
        provider.Next = Card(57, 1, "8.3", new FeedBatter("Ind 1", 30, 20, 3, 1, "c Aus 3 b Aus 11"));

        var r = await feed.SyncAsync(f.MatchId, MatchFixture.User);          // the default: score only
        Assert.True(r.Succeeded, r.Error?.Message);
        Assert.Equal(0, provider.FullCalls);
        var s = r.Value!.State;
        Assert.Equal((57, 1, "8.3"), (s.Innings!.Runs, s.Innings.Wickets, s.Innings.Overs));
        Assert.Equal(4, s.Innings.Striker!.Runs);                            // batter figures wait for a full scorecard (or the pad)
        Assert.Equal(f.IndiaXI[0].Id, s.Innings.Striker.PlayerId);           // nobody is taken off by a score sync
        Assert.Contains("Synced score", r.Value.Feed.Status);
    }
}
