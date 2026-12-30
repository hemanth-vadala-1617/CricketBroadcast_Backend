using CricketStream.Application.Features.Reviews;
using CricketStream.Contracts.Master;
using CricketStream.Contracts.Matches;
using CricketStream.Contracts.Players;
using CricketStream.Domain.Entities;
using CricketStream.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CricketStream.Application.Tests;

/// <summary>Decision reviews, Impact / concussion substitutes, mixed-format series and the strengths shown on the player introduction.</summary>
public class ReviewAndSubstitutionTests
{
    private static IReviewService Reviews(MatchFixture f) => f.Sp.GetRequiredService<IReviewService>();

    private static async Task<Player> BenchPlayerAsync(MatchFixture f, string name)
    {
        var p = new Player { DisplayName = name, ShortName = name.Split(' ')[0], FirstName = name.Split(' ')[0], LastName = name.Split(' ')[^1], IsActive = true };
        f.Db.Players.Add(p); await f.Db.SaveChangesAsync();
        return p;
    }

    [Fact]
    public async Task A_review_runs_in_steps_and_is_lost_only_when_the_decision_stands()
    {
        using var f = await MatchFixture.CreateAsync();
        var start = f.Ok(await Reviews(f).StartAsync(f.MatchId, new StartReviewRequest { TeamId = f.Australia.Id, Kind = "LBW", BatterId = f.IndiaXI[0].Id }));
        var cur = start.Reviews.Current!;
        Assert.False(cur.IsDecided);
        Assert.Equal(new[] { "Pitching", "Impact", "Wickets" }, cur.Steps);
        Assert.Equal("AUS", cur.TeamShortName);
        Assert.True(start.Graphics["Review"].IsVisible);                       // the card goes on air by itself
        Assert.False((await Reviews(f).StartAsync(f.MatchId, new StartReviewRequest { TeamId = f.India.Id, Kind = "LBW" })).Succeeded);   // one at a time

        Assert.Equal(1, f.Ok(await Reviews(f).SetStageAsync(f.MatchId, cur.Id, new ReviewStageRequest { Stage = 1 })).Reviews.Current!.Stage);
        Assert.False((await Reviews(f).SetStageAsync(f.MatchId, cur.Id, new ReviewStageRequest { Stage = 5 })).Succeeded);

        // umpire's call: the review is kept
        var kept = f.Ok(await Reviews(f).DecideAsync(f.MatchId, cur.Id, new DecideReviewRequest { FinalCall = "Not out", Outcome = "Umpire's call" }));
        Assert.Equal(2, kept.Reviews.Teams.Single(t => t.ShortName == "AUS").Left);
        Assert.False((await Reviews(f).DecideAsync(f.MatchId, cur.Id, new DecideReviewRequest { FinalCall = "Out", Outcome = "Upheld" })).Succeeded);   // already decided

        // upheld twice: no reviews left
        for (var i = 0; i < 2; i++)
        {
            var s = f.Ok(await Reviews(f).StartAsync(f.MatchId, new StartReviewRequest { TeamId = f.Australia.Id, Kind = "Caught behind" }));
            f.Ok(await Reviews(f).DecideAsync(f.MatchId, s.Reviews.Current!.Id, new DecideReviewRequest { FinalCall = "Not out", Outcome = "Upheld" }));
        }
        var after = (await f.Matches.GetStateAsync(f.MatchId))!;
        Assert.Equal(0, after.Reviews.Teams.Single(t => t.ShortName == "AUS").Left);
        Assert.Equal(2, after.Reviews.Teams.Single(t => t.ShortName == "IND").Left);
        var none = await Reviews(f).StartAsync(f.MatchId, new StartReviewRequest { TeamId = f.Australia.Id, Kind = "LBW" });
        Assert.False(none.Succeeded);
        Assert.Contains("no reviews left", none.Error!.Message);
    }

    [Fact]
    public async Task A_review_taken_back_costs_nothing_and_bad_requests_are_refused()
    {
        using var f = await MatchFixture.CreateAsync();
        var s = f.Ok(await Reviews(f).StartAsync(f.MatchId, new StartReviewRequest { TeamId = f.India.Id, Kind = "run out" }));
        Assert.Equal("Run out", s.Reviews.Current!.Kind);
        var back = f.Ok(await Reviews(f).CancelAsync(f.MatchId, s.Reviews.Current.Id));
        Assert.Null(back.Reviews.Current);
        Assert.False(back.Graphics["Review"].IsVisible);
        Assert.Equal(2, back.Reviews.Teams.Single(t => t.ShortName == "IND").Left);
        Assert.False((await Reviews(f).StartAsync(f.MatchId, new StartReviewRequest { TeamId = Guid.NewGuid(), Kind = "LBW" })).Succeeded);
        Assert.False((await Reviews(f).StartAsync(f.MatchId, new StartReviewRequest { TeamId = f.India.Id, Kind = "Nonsense" })).Succeeded);
        var one = f.Ok(await Reviews(f).StartAsync(f.MatchId, new StartReviewRequest { TeamId = f.India.Id, Kind = "LBW" }));
        Assert.False((await Reviews(f).DecideAsync(f.MatchId, one.Reviews.Current!.Id, new DecideReviewRequest { FinalCall = "Maybe", Outcome = "Upheld" })).Succeeded);
        var done = f.Ok(await Reviews(f).DecideAsync(f.MatchId, one.Reviews.Current.Id, new DecideReviewRequest { FinalCall = "Out", Outcome = "Overturned" }));
        Assert.False((await Reviews(f).CancelAsync(f.MatchId, done.Reviews.Current!.Id)).Succeeded);   // a decided review stays
        Assert.False(done.Reviews.Current.ReviewLost);
    }

    [Fact]
    public async Task The_review_count_starts_again_each_innings()
    {
        Assert.Equal(2, ReviewRules.ReviewsLeft(new[] { new DecisionReview { TeamId = Guid.Empty, InningsNumber = 1, IsDecided = true, ReviewLost = true } }, Guid.NewGuid(), 1));
        var team = Guid.NewGuid();
        var lost = new[] { new DecisionReview { TeamId = team, InningsNumber = 1, IsDecided = true, ReviewLost = true }, new DecisionReview { TeamId = team, InningsNumber = 1, IsDecided = true, ReviewLost = true } };
        Assert.Equal(0, ReviewRules.ReviewsLeft(lost, team, 1));
        Assert.Equal(2, ReviewRules.ReviewsLeft(lost, team, 2));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task An_Impact_player_replaces_one_player_and_each_team_has_one()
    {
        using var f = await MatchFixture.CreateAsync();   // India batting 0 and 1 at the crease, Australia's XI[10] bowling
        var bench = await BenchPlayerAsync(f, "Shivam Dube");
        var outP = f.IndiaXI[6];
        var s = f.Ok(await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.India.Id, Kind = "Impact", OutPlayerId = outP.Id, InPlayerId = bench.Id }));
        Assert.Contains(s.Lineups.Home.Players.Concat(s.Lineups.Away.Players), p => p.PlayerId == bench.Id);
        Assert.DoesNotContain(s.Lineups.Home.Players.Concat(s.Lineups.Away.Players), p => p.PlayerId == outP.Id);
        var item = s.Substitutions.Items.Single();
        Assert.Equal("Impact", item.Kind); Assert.Equal("Shivam Dube", item.In.Name); Assert.Equal(outP.DisplayName, item.Out!.Name);
        Assert.Equal(0, s.Substitutions.Impact.Single(t => t.ShortName == "IND").Left);
        Assert.Equal(1, s.Substitutions.Impact.Single(t => t.ShortName == "AUS").Left);
        Assert.True(s.Graphics["ImpactPlayer"].IsVisible);
        Assert.Equal(11, s.Lineups.Home.Players.Count);                        // still eleven

        var second = await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.India.Id, Kind = "Impact", OutPlayerId = f.IndiaXI[7].Id, InPlayerId = (await BenchPlayerAsync(f, "Another Bench")).Id });
        Assert.False(second.Succeeded); Assert.Contains("already used", second.Error!.Message);
        // the replaced player cannot come back, even as a concussion substitute
        var back = await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.India.Id, Kind = "Concussion", OutPlayerId = f.IndiaXI[2].Id, InPlayerId = outP.Id });
        Assert.False(back.Succeeded);
    }

    [Fact]
    public async Task A_substitute_can_come_on_mid_over_for_the_batter_at_the_crease_or_the_bowler()
    {
        using var f = await MatchFixture.CreateAsync();   // India batting (XI[0] and XI[1] at the crease), Australia's XI[10] bowling
        var batBench = await BenchPlayerAsync(f, "Bench Batter");
        var bowlBench = await BenchPlayerAsync(f, "Bench Bowler");
        var s = f.Ok(await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.India.Id, Kind = "Impact", OutPlayerId = f.IndiaXI[0].Id, InPlayerId = batBench.Id }));
        Assert.Equal(batBench.Id, s.Innings!.Striker!.PlayerId);                       // the newcomer takes the end
        Assert.Equal(f.IndiaXI[1].Id, s.Innings.NonStriker!.PlayerId);
        Assert.Equal("replaced", s.Scorecard[0].Batting.Single(b => b.PlayerId == f.IndiaXI[0].Id).Status);   // the replaced batter stays on the card
        Assert.DoesNotContain(s.Lineups.Home.Players.Concat(s.Lineups.Away.Players), p => p.PlayerId == f.IndiaXI[0].Id);
        var bowling = f.Ok(await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.Australia.Id, Kind = "Impact", OutPlayerId = f.AusXI[10].Id, InPlayerId = bowlBench.Id }));
        Assert.Equal(bowlBench.Id, bowling.Innings!.Bowler!.PlayerId);               // the newcomer bowls the rest of the over
        var bench = await BenchPlayerAsync(f, "Bench Man");
        // a player of the other side, or one already in the XI, cannot come in
        Assert.False((await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.India.Id, Kind = "Impact", OutPlayerId = f.IndiaXI[5].Id, InPlayerId = f.AusXI[3].Id })).Succeeded);
        Assert.False((await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.India.Id, Kind = "Impact", OutPlayerId = f.IndiaXI[5].Id, InPlayerId = f.IndiaXI[4].Id })).Succeeded);
        Assert.False((await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.India.Id, Kind = "Magic", OutPlayerId = f.IndiaXI[5].Id, InPlayerId = bench.Id })).Succeeded);
    }

    [Fact]
    public async Task The_Impact_player_has_a_time_limit_and_is_not_used_in_a_Test()
    {
        using (var f = await MatchFixture.CreateAsync())
        {
            var bench = await BenchPlayerAsync(f, "Late Sub");
            var inn = await f.Db.Innings.FirstAsync(i => i.MatchId == f.MatchId);
            inn.LegalBalls = 15 * 6;                                           // the 15th over is under way
            await f.Db.SaveChangesAsync();
            var late = await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.India.Id, Kind = "Impact", OutPlayerId = f.IndiaXI[5].Id, InPlayerId = bench.Id });
            Assert.False(late.Succeeded); Assert.Contains("over 14", late.Error!.Message);
            // a concussion substitute has no time limit
            Assert.True((await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.India.Id, Kind = "Concussion", OutPlayerId = f.IndiaXI[5].Id, InPlayerId = bench.Id })).Succeeded);
        }
        using var t = await MatchFixture.CreateAsync(MatchFixture.TestRules());
        var b2 = await BenchPlayerAsync(t, "Test Sub");
        var test = await Reviews(t).SubstituteAsync(t.MatchId, new SubstitutionRequest { TeamId = t.India.Id, Kind = "Impact", OutPlayerId = t.IndiaXI[5].Id, InPlayerId = b2.Id });
        Assert.False(test.Succeeded); Assert.Contains("limited-overs", test.Error!.Message);
    }

    [Fact]
    public async Task A_substitute_fielder_changes_nothing_in_the_XI()
    {
        using var f = await MatchFixture.CreateAsync();
        var bench = await BenchPlayerAsync(f, "Fielder Only");
        var s = f.Ok(await Reviews(f).SubstituteAsync(f.MatchId, new SubstitutionRequest { TeamId = f.Australia.Id, Kind = "Fielder", InPlayerId = bench.Id }));
        Assert.Equal(11, s.Lineups.Away.Players.Count);
        Assert.DoesNotContain(s.Lineups.Away.Players, p => p.PlayerId == bench.Id);
        Assert.Contains(s.Lineups.Away.Bench, p => p.PlayerId == bench.Id);
        Assert.Null(s.Substitutions.Items.Single().Out);
        Assert.Equal(1, s.Substitutions.Impact.Single(t => t.ShortName == "AUS").Left);   // a fielder does not use the Impact player
    }

    [Fact]
    public async Task Strengths_and_weaknesses_are_tidied_and_reach_the_player_introduction()
    {
        using var f = await MatchFixture.CreateAsync();
        var p = await f.MasterData.GetPlayerAsync(f.IndiaXI[0].Id);
        p!.Strengths = " Chasing targets ,, Drives through the covers;Running between wickets\nStrong against spin, a, b, c, d ";
        p.Weaknesses = "Outswing outside off";
        var saved = await f.MasterData.SavePlayerAsync(p.Id, p);
        Assert.True(saved.Succeeded, saved.Error?.Message);
        Assert.Equal("Chasing targets, Drives through the covers, Running between wickets, Strong against spin, a, b", saved.Value!.Strengths);   // at most 6
        var line = (await f.Matches.GetStateAsync(f.MatchId))!.Lineups.Home.Players.Concat((await f.Matches.GetStateAsync(f.MatchId))!.Lineups.Away.Players).Single(x => x.PlayerId == p.Id);
        Assert.Equal(6, line.Strengths.Count); Assert.Equal("Chasing targets", line.Strengths[0]);
        Assert.Equal(new[] { "Outswing outside off" }, line.Weaknesses);
        p.Strengths = new string('x', 301);
        Assert.False((await f.MasterData.SavePlayerAsync(p.Id, p)).Succeeded);
    }

    // ---------------- series with Tests, ODIs and T20s ----------------
    private static async Task<(MatchFixture f, TournamentDto series, CreateMatchRequest t)> MixedAsync(int tests, int odis, int t20s)
    {
        var f = await MatchFixture.CreateAsync(startInnings: false);
        var existing = await f.Db.Matches.AsNoTracking().FirstAsync(m => m.Id == f.MatchId);
        var saved = await f.MasterData.SaveTournamentAsync(null, new TournamentDto
        {
            Name = "Australia tour of India", ShortName = "AUS in IND", Format = "ODI", StartDate = DateTimeOffset.UtcNow, EndDate = DateTimeOffset.UtcNow.AddDays(30),
            Kind = "Series", SeriesMatches = 99, SeriesTests = tests, SeriesOdis = odis, SeriesT20s = t20s, SeriesTeamAId = f.India.Id, SeriesTeamBId = f.Australia.Id,
        });
        Assert.True(saved.Succeeded, saved.Error?.Message);
        return (f, saved.Value!, new CreateMatchRequest { TournamentId = saved.Value!.Id, HomeTeamId = f.India.Id, AwayTeamId = f.Australia.Id, VenueId = existing.VenueId, MatchRulesId = existing.MatchRulesId });
    }

    [Fact]
    public async Task A_series_total_follows_the_number_of_each_format_and_labels_count_each_format_on_its_own()
    {
        var (f, series, t) = await MixedAsync(2, 3, 1);
        using var _ = f;
        Assert.Equal(6, series.SeriesMatches);                                 // the typed 99 is replaced by 2 + 3 + 1
        Assert.Equal((2, 3, 1), (series.SeriesTests, series.SeriesOdis, series.SeriesT20s));
        Assert.Equal("1st Test", CricketStream.Domain.Rules.SeriesRules.LabelFor(1, MatchFormat.TEST, 2, 3, 1));
        Assert.Equal("1st ODI", CricketStream.Domain.Rules.SeriesRules.LabelFor(3, MatchFormat.ODI, 2, 3, 1));   // match 3 is the first ODI
        Assert.Equal("3rd ODI", CricketStream.Domain.Rules.SeriesRules.LabelFor(5, MatchFormat.ODI, 2, 3, 1));
        Assert.Equal("1st T20", CricketStream.Domain.Rules.SeriesRules.LabelFor(6, MatchFormat.T20, 2, 3, 1));

        t.MatchFormat = "ODI";                                               // the next free ODI is match 3
        var odi = (await f.Matches.CreateAsync(t)).Value!;
        Assert.Equal(3, odi.SeriesMatchNumber); Assert.Equal("1st ODI", odi.SeriesLabel);
        t.MatchFormat = "T20";
        Assert.Equal(6, (await f.Matches.CreateAsync(t)).Value!.SeriesMatchNumber);
        Assert.False((await f.Matches.CreateAsync(t)).Succeeded);               // the only T20 exists
        t.MatchFormat = "TEST"; t.SeriesMatchNumber = 4;                        // match 4 is an ODI
        var wrong = await f.Matches.CreateAsync(t);
        Assert.False(wrong.Succeeded); Assert.Contains("ODI", wrong.Error!.Message);
    }

    [Fact]
    public async Task All_the_matches_of_a_series_can_be_created_at_once_and_only_the_missing_ones_after_that()
    {
        var (f, series, t) = await MixedAsync(1, 2, 2);
        using var _ = f;
        t.MatchFormat = "ODI";
        await f.Matches.CreateAsync(t);                                         // the 1st ODI is already there
        var made = (await f.Matches.CreateSeriesMatchesAsync(series.Id, new CreateSeriesMatchesRequest())).Value!;
        Assert.Equal(4, made.Count);
        Assert.Equal(new[] { "1st Test", "2nd ODI", "1st T20", "2nd T20" }, made.Select(m => m.SeriesLabel!).ToArray());
        Assert.Equal(new[] { "TEST", "ODI", "T20", "T20" }, made.Select(m => m.MatchFormat).ToArray());
        Assert.Equal(2, made.Select(m => m.HomeTeamId).Distinct().Count());     // the teams take turns at home
        Assert.Empty((await f.Matches.CreateSeriesMatchesAsync(series.Id, new CreateSeriesMatchesRequest())).Value!);
        // a plain tournament has nothing to create
        var plain = await f.MasterData.SaveTournamentAsync(null, new TournamentDto { Name = "Cup", ShortName = "C", Format = "T20", StartDate = DateTimeOffset.UtcNow, EndDate = DateTimeOffset.UtcNow });
        Assert.False((await f.Matches.CreateSeriesMatchesAsync(plain.Value!.Id, new CreateSeriesMatchesRequest())).Succeeded);
    }

    [Fact]
    public async Task A_series_with_no_counts_still_works_as_before()
    {
        using var f = await MatchFixture.CreateAsync(startInnings: false);
        var s = await f.MasterData.SaveTournamentAsync(null, new TournamentDto { Name = "Old", ShortName = "O", Format = "T20", StartDate = DateTimeOffset.UtcNow, EndDate = DateTimeOffset.UtcNow, Kind = "Series", SeriesMatches = 3, SeriesTeamAId = f.India.Id, SeriesTeamBId = f.Australia.Id });
        Assert.True(s.Succeeded);
        Assert.Null(s.Value!.SeriesTests); Assert.Equal(3, s.Value.SeriesMatches);
        Assert.False((await f.MasterData.SaveTournamentAsync(null, new TournamentDto { Name = "Bad", ShortName = "B", Format = "T20", StartDate = DateTimeOffset.UtcNow, EndDate = DateTimeOffset.UtcNow, Kind = "Series", SeriesTests = 9, SeriesOdis = 9, SeriesT20s = 0, SeriesTeamAId = f.India.Id, SeriesTeamBId = f.Australia.Id })).Succeeded);   // 18 matches is too many
    }
}
