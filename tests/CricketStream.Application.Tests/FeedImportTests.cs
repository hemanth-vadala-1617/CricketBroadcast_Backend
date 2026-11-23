using CricketStream.Application.Features.Feed;
using CricketStream.Application.Features.Matches;
using CricketStream.Contracts.Feed;
using CricketStream.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CricketStream.Application.Tests;

/// <summary>"Import from data feed": a match built from the provider (teams, players, venue, squads, toss) instead of typed squads.</summary>
public class FeedImportTests
{
    private static (FeedImportService Import, FeedService Feed, FakeFeedProvider Provider) Build(MatchFixture f)
    {
        var provider = new FakeFeedProvider();
        var keys = new MemoryKeyStore { Key = "test-key" };
        var feed = new FeedService(f.Db, provider, keys, f.Sp.GetRequiredService<IMatchStateService>(), f.Manual, new FeedOptions(3));
        return (new FeedImportService(f.Db, provider, keys, f.Matches, feed), feed, provider);
    }

    private static FeedSquadTeam Side(string name, string shortName, IEnumerable<string> players, string role = "Batsman") =>
        new(name, shortName, players.Select(p => new FeedSquadPlayer(p, role, "Right Handed Bat", "")).ToList());

    private static FeedMatchInfo Info(bool started = true, string? toss = "india") => new()
    {
        Id = "feed-1", Name = "Australia vs India, 1st Test, India tour of Australia 2026", MatchType = "test", Venue = "Adelaide Oval, Adelaide",
        StartsAt = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), Teams = { new FeedTeam("India", "IND"), new FeedTeam("Australia", "AUS") },
        TossWinner = toss, TossChoice = toss is null ? null : "bowl", Started = started,
    };

    [Fact]
    public async Task A_match_is_built_from_the_feed_reusing_known_players_and_creating_the_rest()
    {
        using var f = await MatchFixture.CreateAsync(startInnings: false);
        var (import, _, provider) = Build(f);
        provider.Info = Info();
        provider.Squads = new()
        {
            Side("Australia", "AUS", Enumerable.Range(1, 10).Select(i => $"Aus {i}").Append("Sam Konstas")),
            Side("India", "IND", Enumerable.Range(1, 11).Select(i => $"Ind {i}")),
        };
        var tournament = await f.Db.Tournaments.FirstAsync();

        var r = await import.ImportAsync(new FeedImportRequest { FeedMatchId = "feed-1", TournamentId = tournament.Id, MatchRulesId = (await f.Db.MatchRules.FirstAsync()).Id });
        Assert.True(r.Succeeded, r.Error?.Message);
        var res = r.Value!;
        Assert.Equal(new[] { "Sam Konstas" }, res.CreatedPlayers);                         // the other 21 already existed
        Assert.Equal(21, res.ReusedPlayers);
        Assert.Empty(res.CreatedTeams);
        Assert.True(res.PlayingXiKnown);
        Assert.Equal("Australia vs India, 1st Test", res.Match.Title);
        Assert.Equal(f.Australia.Id, res.Match.HomeTeamId);                                // home side named first
        Assert.Equal("TEST", res.Match.MatchFormat);
        Assert.Equal("Live", res.Match.Status);                                            // toss recorded and started, as on the feed
        Assert.Equal(f.India.Id, res.Match.TossWinnerTeamId);
        Assert.Equal("Adelaide Oval", res.Match.VenueName);
        Assert.Equal(22, res.Match.SquadSize);                                            // both playing XIs

        var konstas = await f.Db.Players.SingleAsync(p => p.DisplayName == "Sam Konstas");
        Assert.Equal(("S Konstas", f.Australia.Id, PlayerRole.Batter), (konstas.ShortName, konstas.CurrentTeamId!.Value, konstas.PlayerRole));
        Assert.Equal("feed-1", (await f.Db.Matches.SingleAsync(m => m.Id == res.Match.Id)).FeedMatchId);  // linked: Sync works at once

        // importing the same feed match twice is refused
        Assert.False((await import.ImportAsync(new FeedImportRequest { FeedMatchId = "feed-1", TournamentId = tournament.Id })).Succeeded);
    }

    [Fact]
    public async Task A_touring_squad_larger_than_eleven_leaves_the_XI_to_pick_and_new_teams_are_created()
    {
        using var f = await MatchFixture.CreateAsync(startInnings: false);
        var (import, _, provider) = Build(f);
        provider.Info = new FeedMatchInfo { Id = "feed-2", Name = "England vs South Africa, 2nd ODI, South Africa tour of England 2026", MatchType = "odi",
            Venue = "Lord's, London", Teams = { new FeedTeam("England", "ENG"), new FeedTeam("South Africa", "SA") } };
        provider.Squads = new()
        {
            Side("England", "ENG", Enumerable.Range(1, 15).Select(i => $"Eng Player {i}"), "Bowler"),
            Side("South Africa", "SA", Enumerable.Range(1, 15).Select(i => $"Sa Player {i}"), "WK-Batsman"),
        };
        var r = await import.ImportAsync(new FeedImportRequest { FeedMatchId = "feed-2", TournamentId = (await f.Db.Tournaments.FirstAsync()).Id, MatchRulesId = (await f.Db.MatchRules.FirstAsync()).Id });
        Assert.True(r.Succeeded, r.Error?.Message);
        var res = r.Value!;
        Assert.Equal(new[] { "England", "South Africa" }, res.CreatedTeams);
        Assert.Equal(30, res.CreatedPlayers.Count);
        Assert.False(res.PlayingXiKnown);
        Assert.Equal("Scheduled", res.Match.Status);
        Assert.Contains(res.Notes, n => n.Contains("Pick England's playing XI"));
        Assert.Equal(PlayerRole.WicketKeeper, (await f.Db.Players.FirstAsync(p => p.DisplayName == "Sa Player 1")).PlayerRole);
        var squads = (await f.Matches.GetSquadsAsync(res.Match.Id)).Value!;
        Assert.All(squads, s => Assert.Equal(15, s.Players.Count));
    }

    [Fact]
    public async Task Without_a_squad_the_players_come_from_the_scorecard()
    {
        using var f = await MatchFixture.CreateAsync(startInnings: false);
        var (import, _, provider) = Build(f);
        provider.Info = Info();
        provider.Next = new FeedScorecard { Innings =
        {
            new FeedInnings { Name = "India Inning 1", Batters = { new FeedBatter("Ind 1", 10, 12, 1, 0, "b Aus 11"), new FeedBatter("Ind 2", 4, 6, 0, 0, "batting") },
                Bowlers = { new FeedBowler("Aus 11", "3", 0, 14, 1), new FeedBowler("Mitch Owen", "2", 0, 9, 0) } },
        } };
        var r = await import.ImportAsync(new FeedImportRequest { FeedMatchId = "feed-1", TournamentId = (await f.Db.Tournaments.FirstAsync()).Id, MatchRulesId = (await f.Db.MatchRules.FirstAsync()).Id });
        Assert.True(r.Succeeded, r.Error?.Message);
        Assert.Equal(new[] { "Mitch Owen" }, r.Value!.CreatedPlayers);
        Assert.True(r.Value.PlayingXiKnown);
        var squads = (await f.Matches.GetSquadsAsync(r.Value.Match.Id)).Value!;
        Assert.Equal(new[] { "Ind 1", "Ind 2" }, squads.Single(s => s.TeamId == f.India.Id).Players.Select(p => p.Name));
        Assert.Equal(2, squads.Single(s => s.TeamId == f.Australia.Id).Players.Count);
    }

    [Fact]
    public async Task A_sync_adds_a_player_no_squad_has_and_writes_his_figures()
    {
        using var f = await MatchFixture.CreateAsync();
        var (_, feed, provider) = Build(f);
        await feed.SaveAsync(f.MatchId, new FeedSettingsRequest { FeedMatchId = "m1" });
        provider.Next = new FeedScorecard { Innings = { new FeedInnings { Name = "India Inning 1", Runs = 20, Wickets = 0, Overs = "3.0",
            Batters = { new FeedBatter("Ind 1", 12, 10, 2, 0, "batting"), new FeedBatter("Ind 2", 8, 8, 1, 0, "batting") },
            Bowlers = { new FeedBowler("Aus 11", "2", 0, 12, 0), new FeedBowler("Substitute Bowler", "1", 0, 8, 0) } } } };

        var r = await feed.SyncAsync(f.MatchId, MatchFixture.User, full: true);
        Assert.True(r.Succeeded, r.Error?.Message);
        Assert.Equal(new[] { "Substitute Bowler" }, r.Value!.AddedPlayers);
        Assert.Empty(r.Value.Unmatched);
        Assert.Contains(r.Value.State.Scorecard[0].Bowling, b => b.Name == "Substitute Bowler" && b.Runs == 8);
        Assert.Contains("added to the squad: Substitute Bowler", r.Value.Feed.Status);
    }

    [Fact]
    public async Task At_the_daily_limit_auto_sync_switches_itself_off()
    {
        using var f = await MatchFixture.CreateAsync();
        var (_, feed, provider) = Build(f);
        await feed.SaveAsync(f.MatchId, new FeedSettingsRequest { FeedMatchId = "m1", AutoSync = true });
        provider.Throw = new FeedException("Data feed: Blocking since hits today exceeded hits limit");
        Assert.False((await feed.SyncAsync(f.MatchId, "data-feed")).Succeeded);
        var s = (await feed.GetAsync(f.MatchId))!;
        Assert.False(s.AutoSync);
        Assert.Contains("Auto-sync switched off", s.Status);
    }

    [Theory]
    [InlineData("Data feed: Blocking since hits today exceeded hits limit", true)]
    [InlineData("Data feed: Blocked for 15 minutes", true)]          // seen from the live API after calls past the limit
    [InlineData("Data feed: Invalid API Key", false)]
    [InlineData("Cannot reach the data feed. Check the internet connection.", false)]
    public void Refusals_that_should_stop_auto_sync_are_recognised(string message, bool stop) => Assert.Equal(stop, FeedService.IsDailyLimit(message));

    [Theory]
    [InlineData("WK-Batsman", PlayerRole.WicketKeeper)]
    [InlineData("Batting Allrounder", PlayerRole.AllRounder)]
    [InlineData("Bowling Allrounder", PlayerRole.AllRounder)]
    [InlineData("Bowler", PlayerRole.Bowler)]
    [InlineData("Batsman", PlayerRole.Batter)]
    [InlineData("", PlayerRole.Batter)]
    public void Provider_roles_map_to_ours(string role, PlayerRole expected) => Assert.Equal(expected, FeedImportService.RoleFor(role));

    [Fact]
    public void Sides_and_format_come_from_the_match_name()
    {
        Assert.Equal(("New Zealand", "India"), FeedImportService.SidesFrom("New Zealand vs India, 1st Test, India tour of New Zealand 2026"));
        Assert.Null(FeedImportService.SidesFrom("North West"));
        Assert.Equal(MatchFormat.TEST, FeedImportService.FormatFor("", "Otago vs Canterbury, 3rd Match, Plunket Shield 2026-27"));
        Assert.Equal(MatchFormat.T20, FeedImportService.FormatFor("t20", "x"));
        Assert.Equal(MatchFormat.ODI, FeedImportService.FormatFor("odi", "x"));
        Assert.Equal("R Pant", FeedImportService.ShortNameFor("Rishabh Pant"));
    }
}
