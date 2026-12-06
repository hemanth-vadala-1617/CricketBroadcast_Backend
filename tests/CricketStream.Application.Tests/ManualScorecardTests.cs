using CricketStream.Contracts.Scoring;
using CricketStream.Contracts.Graphics;
using Xunit;

namespace CricketStream.Application.Tests;

/// <summary>Figures typed in by hand ("Edit scorecard") mixed with ball-by-ball scoring, in any order, mid-over included.</summary>
public class ManualScorecardTests
{
    [Fact]
    public async Task Typed_totals_show_at_once_and_later_balls_add_on_top_with_the_over_ending_at_the_right_ball()
    {
        using var f = await MatchFixture.CreateAsync();
        await f.Ball(1); await f.Ball();                                       // 1/0 (0.2) from balls

        var s = f.Ok(await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest { Runs = 85, Wickets = 0, Overs = "10.2", Extras = 6 }, MatchFixture.User));
        Assert.Equal(85, s.Innings!.Runs);
        Assert.Equal("10.2", s.Innings.Overs);
        Assert.Equal(85, s.Scorecard[0].Runs);
        Assert.Contains("other", s.Scorecard[0].ExtrasText);
        Assert.False(s.Actions.AwaitingNewBowler);                            // still mid-over: 10.2

        await f.Ball(4, boundary: true); await f.Dots(2);
        Assert.Equal("10.5", f.Last.Innings!.Overs);
        Assert.False(f.Last.Actions.AwaitingNewBowler);
        s = await f.Ball(1);                                                    // 11.0: the over ends here, not after 6 balls of the Over row
        Assert.Equal("11.0", s.Innings!.Overs);
        Assert.Equal(90, s.Innings.Runs);
        Assert.True(s.Actions.AwaitingNewBowler);
        Assert.Equal(11, s.Timeline.Last().OverNumber);                         // over numbers follow the typed overs
    }

    [Fact]
    public async Task Batter_and_bowler_figures_can_be_typed_and_balls_carry_on_from_them()
    {
        using var f = await MatchFixture.CreateAsync();
        var striker = f.IndiaXI[0]; var bowler = f.AusXI[10];
        var s = f.Ok(await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest
        {
            Batters = { new ManualBatterLine { PlayerId = striker.Id, Runs = 30, Balls = 20, Fours = 3, Sixes = 1 } },
            Bowlers = { new ManualBowlerLine { PlayerId = bowler.Id, Overs = "2.3", Runs = 14, Wickets = 1, Maidens = 0 } },
        }, MatchFixture.User));
        Assert.Equal(30, s.Innings!.Striker!.Runs);
        Assert.Equal(30, s.Innings.Runs);                                       // the total follows the batter when it is not typed
        Assert.Equal("2.3", s.Innings.Overs);                                   // ...and the overs follow the bowler
        Assert.Equal("2.3", s.Innings.Bowler!.Overs);
        Assert.Equal(1, s.Innings.Bowler.Wickets);

        s = await f.Ball(4, boundary: true);
        Assert.Equal(34, s.Innings!.Striker!.Runs);
        Assert.Equal(21, s.Innings.Striker.Balls);
        Assert.Equal(4, s.Innings.Striker.Fours);
        Assert.Equal("2.4", s.Innings.Bowler!.Overs);
        Assert.Equal(18, s.Innings.Bowler.Runs);
    }

    [Fact]
    public async Task Marking_a_batter_out_by_hand_frees_his_place_counts_the_wicket_and_shows_the_out_card()
    {
        using var f = await MatchFixture.CreateAsync();
        await f.Ball(2);
        var striker = f.IndiaXI[0];
        var s = f.Ok(await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest
        {
            Batters = { new ManualBatterLine { PlayerId = striker.Id, Runs = 12, Balls = 9, Fours = 1, Out = true, DismissalText = "c Aus 3 b Aus 11" } },
        }, MatchFixture.User));
        Assert.Equal(1, s.Innings!.Wickets);
        Assert.Equal(12, s.Innings.Runs);
        Assert.True(s.Actions.AwaitingNewBatter);
        Assert.DoesNotContain(s.Actions.AvailableBatters, p => p.Id == striker.Id);
        var line = s.Scorecard[0].Batting.Single(b => b.PlayerId == striker.Id);
        Assert.Equal("out", line.Status);
        Assert.Equal("c Aus 3 b Aus 11", line.DismissalText);
        Assert.NotNull(s.LastDismissal);
        Assert.Equal(striker.Id, s.LastDismissal!.PlayerId);
        Assert.Equal(12, s.LastDismissal.Runs);

        // the next batter walks in and play goes on
        s = f.Ok(await f.Scoring.NewBatterAsync(f.MatchId, new NewBatterRequest { PlayerId = f.IndiaXI[2].Id }));
        s = await f.Ball(1);
        Assert.Equal(13, s.Innings!.Runs);
        Assert.Null(s.LastDismissal);                                           // the OUT card belongs to the moment of the wicket

        // and he can be brought back if it was a mistake
        s = f.Ok(await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest
        {
            Batters = { new ManualBatterLine { PlayerId = striker.Id, Runs = 12, Balls = 9, Fours = 1, Out = false } },
        }, MatchFixture.User));
        Assert.Equal(0, s.Innings!.Wickets);
        Assert.NotEqual("out", s.Scorecard[0].Batting.Single(b => b.PlayerId == striker.Id).Status);
    }

    [Fact]
    public async Task A_ball_wicket_cannot_be_cleared_from_the_scorecard_screen()
    {
        using var f = await MatchFixture.CreateAsync();
        await f.Ball(wicket: f.Wkt("Bowled"));
        var r = await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest
        {
            Batters = { new ManualBatterLine { PlayerId = f.IndiaXI[0].Id, Out = false } },
        }, MatchFixture.User);
        Assert.False(r.Succeeded);
    }

    [Fact]
    public async Task Typed_wickets_can_end_the_innings_all_out()
    {
        using var f = await MatchFixture.CreateAsync();
        await f.Ball(1);
        var s = f.Ok(await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest { Runs = 120, Wickets = 10, Overs = "17.4" }, MatchFixture.User));
        Assert.Equal("Completed", s.Innings!.Status);
        Assert.Equal("InningsBreak", s.Status);
        Assert.Equal(120, s.Scorecard[0].Runs);

        // the chase target comes from the typed total
        s = await f.StartInningsAsync();
        Assert.Equal(121, s.Innings!.Target);
    }

    [Fact]
    public async Task Reaching_the_target_by_hand_finishes_the_match()
    {
        using var f = await MatchFixture.CreateAsync();
        f.Ok(await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest { Runs = 150, Wickets = 10, Overs = "19.0" }, MatchFixture.User));
        await f.StartInningsAsync();
        var s = f.Ok(await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest { Runs = 151, Wickets = 4, Overs = "18.3" }, MatchFixture.User));
        Assert.Equal("Completed", s.Status);
        Assert.Contains("won by 6 wickets", s.ResultText);
    }

    [Fact]
    public async Task Typed_bowler_overs_count_towards_his_quota()
    {
        using var f = await MatchFixture.CreateAsync();
        var bowler = f.AusXI[9];
        var s = f.Ok(await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest
        {
            Bowlers = { new ManualBowlerLine { PlayerId = bowler.Id, Overs = "4.0", Runs = 30, Wickets = 2 } },
        }, MatchFixture.User));
        Assert.Equal("4.0", s.Innings!.Overs);
        Assert.True(s.Actions.AwaitingNewBowler);                               // 4.0 is the end of an over
        var r = await f.Scoring.NewBowlerAsync(f.MatchId, new NewBowlerRequest { PlayerId = bowler.Id });
        Assert.False(r.Succeeded);
        Assert.Contains("maximum", r.Error!.Message);
        Assert.DoesNotContain(f.Last.Actions.EligibleBowlers, p => p.Id == bowler.Id);
    }

    [Fact]
    public async Task Typing_a_whole_number_of_overs_mid_over_closes_that_over()
    {
        using var f = await MatchFixture.CreateAsync();
        await f.Dots(3);
        var s = f.Ok(await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest { Overs = "5.0" }, MatchFixture.User));
        Assert.Equal("5.0", s.Innings!.Overs);
        Assert.True(s.Actions.AwaitingNewBowler);
        s = await f.NewBowler(f.AusXI[9]);
        s = await f.Ball(1);
        Assert.Equal("5.1", s.Innings!.Overs);
    }

    [Fact]
    public async Task Undo_takes_back_the_ball_and_keeps_the_typed_figures_and_clear_goes_back_to_the_balls()
    {
        using var f = await MatchFixture.CreateAsync();
        f.Ok(await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest { Runs = 40, Overs = "6.0", Wickets = 1 }, MatchFixture.User));
        await f.NewBowler(f.AusXI[9]);
        await f.Ball(4, boundary: true);
        var s = await f.Undo();
        Assert.Equal(40, s.Innings!.Runs);
        Assert.Equal("6.0", s.Innings.Overs);

        s = f.Ok(await f.Manual.ClearAsync(f.MatchId, MatchFixture.User));
        Assert.Equal(0, s.Innings!.Runs);
        Assert.Equal("0.0", s.Innings.Overs);
        Assert.Equal(0, s.Innings.Wickets);
    }

    [Fact]
    public async Task Bad_figures_are_refused()
    {
        using var f = await MatchFixture.CreateAsync();
        Assert.False((await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest { Overs = "3.7" }, MatchFixture.User)).Succeeded);
        Assert.False((await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest { Overs = "21.0" }, MatchFixture.User)).Succeeded);
        Assert.False((await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest
            { Batters = { new ManualBatterLine { PlayerId = f.AusXI[0].Id, Runs = 5 } } }, MatchFixture.User)).Succeeded);
        Assert.False((await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest
            { Batters = { new ManualBatterLine { PlayerId = f.IndiaXI[0].Id, Runs = 5, Sixes = 1 } } }, MatchFixture.User)).Succeeded);
        Assert.False((await f.Manual.SetAsync(f.MatchId, new ManualScorecardRequest
            { Bowlers = { new ManualBowlerLine { PlayerId = f.AusXI[9].Id, Overs = "5.0" } } }, MatchFixture.User)).Succeeded);
    }

    [Fact]
    public async Task A_ball_wicket_gives_the_out_card_with_final_figures_and_fall_of_wicket()
    {
        using var f = await MatchFixture.CreateAsync();
        await f.Ball(4, boundary: true); await f.Ball(2);
        var s = await f.Ball(wicket: f.Wkt("Caught", fielder: f.AusXI[2].Id));
        var d = s.LastDismissal!;
        Assert.Equal(f.IndiaXI[0].Id, d.PlayerId);
        Assert.Equal(6, d.Runs); Assert.Equal(3, d.Balls); Assert.Equal(1, d.Fours);
        Assert.Equal("c Aus 3 b Aus 11", d.DismissalText);
        Assert.Equal("6-1 (0.3)", d.FallOfWicket);
        s = await f.Undo();
        Assert.Null(s.LastDismissal);
    }

    [Fact]
    public async Task Last_five_overs_counts_the_runs_and_wickets_of_the_latest_five_overs_including_the_current_one()
    {
        using var f = await MatchFixture.CreateAsync();
        var bowlers = new[] { f.AusXI[9], f.AusXI[8], f.AusXI[10], f.AusXI[9], f.AusXI[8] };
        await f.Ball(4, boundary: true); await f.Dots(5);              // over 1: 4 runs (drops out later)
        foreach (var b in bowlers) { await f.NewBowler(b); await f.Ball(1); await f.Dots(5); }   // overs 2-6: 1 run each
        var s = await f.NewBowler(f.AusXI[10]);
        s = await f.Ball(wicket: f.Wkt("Bowled"));                      // over 7 in progress: a wicket
        Assert.Equal(5, s.Innings!.LastFiveOvers.Overs);
        Assert.Equal(4, s.Innings.LastFiveOvers.Runs);                  // overs 3-7: 1+1+1+1+0
        Assert.Equal(1, s.Innings.LastFiveOvers.Wickets);
    }

    [Fact]
    public async Task A_photo_needs_an_uploaded_image_and_goes_on_and_off_air()
    {
        using var f = await MatchFixture.CreateAsync();
        var none = await f.Graphics.SetAsync(f.MatchId, "Photo", new SetGraphicRequest { IsVisible = true, Payload = System.Text.Json.JsonDocument.Parse("{\"caption\":\"x\"}").RootElement });
        Assert.False(none.Succeeded);
        var bad = await f.Graphics.SetAsync(f.MatchId, "Photo", new SetGraphicRequest { IsVisible = true, Payload = System.Text.Json.JsonDocument.Parse("{\"url\":\"javascript:alert(1)\"}").RootElement });
        Assert.False(bad.Succeeded);
        var s = f.Ok(await f.Graphics.SetAsync(f.MatchId, "Photo", new SetGraphicRequest { IsVisible = true, Payload = System.Text.Json.JsonDocument.Parse("{\"url\":\"/uploads/a.jpg\",\"caption\":\"Fans\"}").RootElement }));
        Assert.True(s.Graphics["Photo"].IsVisible);
        var badSize = await f.Graphics.SetAsync(f.MatchId, "Photo", new SetGraphicRequest { IsVisible = true, Payload = System.Text.Json.JsonDocument.Parse("{\"url\":\"/uploads/a.jpg\",\"size\":\"huge\"}").RootElement });
        Assert.False(badSize.Succeeded);
        foreach (var size in new[] { "full", "large", "small" })
        {
            s = f.Ok(await f.Graphics.SetAsync(f.MatchId, "Photo", new SetGraphicRequest { IsVisible = true, Payload = System.Text.Json.JsonDocument.Parse("{\"url\":\"/uploads/a.jpg\",\"size\":\"" + size + "\"}").RootElement }));
            Assert.Equal(size, s.Graphics["Photo"].Payload!.Value.GetProperty("size").GetString());
        }
        s = f.Ok(await f.Graphics.SetAsync(f.MatchId, "Photo", new SetGraphicRequest { IsVisible = false }));
        Assert.False(s.Graphics["Photo"].IsVisible);
    }

    [Fact]
    public async Task Career_milestone_needs_player_stat_count_and_target_and_goes_on_and_off_air()
    {
        using var f = await MatchFixture.CreateAsync();
        Assert.False(f.Last.Graphics["CareerMilestone"].IsVisible);
        Task<CricketStream.Application.Common.Result<CricketStream.Contracts.Matches.MatchStateDto>> Send(string json) =>
            f.Graphics.SetAsync(f.MatchId, "CareerMilestone", new SetGraphicRequest { IsVisible = true, Payload = System.Text.Json.JsonDocument.Parse(json).RootElement });
        Assert.False((await f.Graphics.SetAsync(f.MatchId, "CareerMilestone", new SetGraphicRequest { IsVisible = true })).Succeeded);
        Assert.False((await Send("{\"stat\":\"Centuries\",\"current\":49,\"target\":50}")).Succeeded);                     // no name
        Assert.False((await Send("{\"name\":\"V Kohli\",\"current\":49,\"target\":50}")).Succeeded);                       // nothing counted
        Assert.False((await Send("{\"name\":\"V Kohli\",\"stat\":\"Centuries\",\"target\":50}")).Succeeded);               // no count
        Assert.False((await Send("{\"name\":\"V Kohli\",\"stat\":\"Centuries\",\"current\":-1,\"target\":50}")).Succeeded);
        Assert.False((await Send("{\"name\":\"V Kohli\",\"stat\":\"Centuries\",\"current\":49,\"target\":0}")).Succeeded);
        var s = f.Ok(await Send("{\"name\":\"V Kohli\",\"stat\":\"Centuries\",\"current\":49,\"target\":50}"));
        Assert.True(s.Graphics["CareerMilestone"].IsVisible);
        Assert.Equal(49, s.Graphics["CareerMilestone"].Payload!.Value.GetProperty("current").GetInt32());
        s = f.Ok(await f.Graphics.SetAsync(f.MatchId, "CareerMilestone", new SetGraphicRequest { IsVisible = false }));
        Assert.False(s.Graphics["CareerMilestone"].IsVisible);
    }

    [Theory]
    [InlineData("Disclaimer", 240)]
    [InlineData("PitchReport", 160)]
    [InlineData("Subscriber", 60)]
    [InlineData("Alert", 60)]
    public async Task Typed_text_graphics_need_words_within_their_limit_and_go_on_and_off_air(string key, int max)
    {
        using var f = await MatchFixture.CreateAsync();
        Assert.False(f.Last.Graphics[key].IsVisible);
        Assert.False((await f.Graphics.SetAsync(f.MatchId, key, new SetGraphicRequest { IsVisible = true })).Succeeded);
        Assert.False((await f.Graphics.SetAsync(f.MatchId, key, new SetGraphicRequest { IsVisible = true, Payload = System.Text.Json.JsonDocument.Parse("{\"text\":\"   \"}").RootElement })).Succeeded);
        var tooLong = System.Text.Json.JsonSerializer.Serialize(new { text = new string('x', max + 1) });
        Assert.False((await f.Graphics.SetAsync(f.MatchId, key, new SetGraphicRequest { IsVisible = true, Payload = System.Text.Json.JsonDocument.Parse(tooLong).RootElement })).Succeeded);

        var s = f.Ok(await f.Graphics.SetAsync(f.MatchId, key, new SetGraphicRequest { IsVisible = true, Payload = System.Text.Json.JsonDocument.Parse("{\"text\":\"Hello\"}").RootElement }));
        Assert.True(s.Graphics[key].IsVisible);
        Assert.Equal("Hello", s.Graphics[key].Payload!.Value.GetProperty("text").GetString());
        s = f.Ok(await f.Graphics.SetAsync(f.MatchId, key, new SetGraphicRequest { IsVisible = false }));
        Assert.False(s.Graphics[key].IsVisible);
    }
}
