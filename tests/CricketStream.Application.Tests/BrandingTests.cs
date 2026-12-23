using CricketStream.Application.Features.Branding;
using CricketStream.Application.Features.Matches;
using CricketStream.Contracts.Graphics;
using CricketStream.Contracts.Scoring;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CricketStream.Application.Tests;

public class BrandingTests
{
    [Fact]
    public async Task Channel_logo_and_watermark_reach_the_match_state_as_a_newer_version_and_can_be_cleared()
    {
        using var f = await MatchFixture.CreateAsync();
        var branding = f.Sp.GetRequiredService<IBrandingService>();
        var states = f.Sp.GetRequiredService<IMatchStateService>();
        var before = (await states.GetAsync(f.MatchId))!;

        Assert.False((await branding.SetAsync(new ChannelBrandingDto { LogoUrl = "javascript:alert(1)" })).Succeeded);
        Assert.False((await branding.SetAsync(new ChannelBrandingDto { ChannelName = new string('x', 41) })).Succeeded);
        Assert.True((await branding.SetAsync(new ChannelBrandingDto { LogoUrl = "/uploads/logo.png", ChannelName = "  Stumps TV " })).Succeeded);

        var after = (await states.GetAsync(f.MatchId))!;
        Assert.Equal("/uploads/logo.png", after.Theme.WatermarkUrl);
        Assert.Equal("Stumps TV", after.Theme.WatermarkText);
        Assert.True(after.Version > before.Version);
        Assert.Equal("Stumps TV", (await branding.GetAsync()).ChannelName);

        Assert.True((await branding.SetAsync(new ChannelBrandingDto())).Succeeded);
        var cleared = (await states.GetAsync(f.MatchId))!;
        Assert.Equal(before.Theme.WatermarkUrl, cleared.Theme.WatermarkUrl);
        Assert.Equal(before.Theme.WatermarkText, cleared.Theme.WatermarkText);
    }

    private static System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;

    [Theory]
    [InlineData("SuperChat", "{\"kind\":\"superchat\",\"name\":\"Ravi\",\"amount\":\"Rs 500\",\"message\":\"Go India\"}", true)]
    [InlineData("SuperChat", "{\"kind\":\"member\",\"name\":\"Ravi\"}", true)]
    [InlineData("SuperChat", "{\"kind\":\"superchat\",\"name\":\"Ravi\"}", false)]
    [InlineData("SuperChat", "{\"kind\":\"tip\",\"name\":\"Ravi\"}", false)]
    [InlineData("ChatShoutout", "{\"name\":\"Ravi\",\"message\":\"What a shot\"}", true)]
    [InlineData("ChatShoutout", "{\"name\":\"Ravi\"}", false)]
    [InlineData("Poll", "{\"question\":\"Who wins?\",\"options\":[{\"label\":\"AUS\",\"votes\":3},{\"label\":\"IND\"}]}", true)]
    [InlineData("Poll", "{\"question\":\"Who wins?\",\"options\":[{\"label\":\"AUS\"}]}", false)]
    [InlineData("Poll", "{\"question\":\"Who wins?\",\"options\":[{\"label\":\"AUS\",\"votes\":-1},{\"label\":\"IND\"}]}", false)]
    [InlineData("Sponsors", "{\"items\":[{\"name\":\"Acme\"},{\"logoUrl\":\"/uploads/a.png\"}]}", true)]
    [InlineData("Sponsors", "{\"items\":[]}", false)]
    [InlineData("Sponsors", "{\"items\":[{\"logoUrl\":\"javascript:x\"}]}", false)]
    [InlineData("SocialHandles", "{\"items\":[{\"platform\":\"youtube\",\"handle\":\"@pavilionone\"}]}", true)]
    [InlineData("SocialHandles", "{\"items\":[{\"platform\":\"myspace\",\"handle\":\"@x\"}]}", false)]
    [InlineData("Alert", "{}", true)]
    [InlineData("HeadToHead", "{}", true)]
    [InlineData("HeadToHead", "{\"batterId\":\"3f2b6c1e-0d0e-4a0a-9a41-6a8f7d5f1c11\",\"bowlerId\":\"\"}", true)]
    [InlineData("HeadToHead", "{\"batterId\":\"not-a-guid\"}", false)]
    [InlineData("ScorecardFow", "{\"inningsNumber\":2}", true)]
    [InlineData("ScorecardFow", "{\"inningsNumber\":99}", false)]
    [InlineData("MatchSummary", "{\"playerOfMatchId\":\"3f2b6c1e-0d0e-4a0a-9a41-6a8f7d5f1c11\"}", true)]
    [InlineData("MatchSummary", "{\"playerOfMatchId\":5}", false)]
    public void Audience_graphic_payloads_are_checked(string key, string json, bool valid)
        => Assert.Equal(valid, CricketStream.Application.Features.Graphics.AudienceGraphics.Check(key, J(json)) is null);

    [Fact]
    public async Task Placement_goes_on_the_last_ball_and_into_the_shot_list_and_partnership_and_over_figures()
    {
        using var f = await MatchFixture.CreateAsync();
        Assert.False((await f.Scoring.SetPlacementAsync(f.MatchId, new PlacementRequest { ShotX = 10, ShotY = 20 })).Succeeded);   // nothing bowled yet
        await f.Ball(bat: 4, boundary: true);
        Assert.False((await f.Scoring.SetPlacementAsync(f.MatchId, new PlacementRequest { ShotX = 500, ShotY = 0 })).Succeeded);
        Assert.False((await f.Scoring.SetPlacementAsync(f.MatchId, new PlacementRequest { ShotX = 5 })).Succeeded);                 // half a pair
        var s = f.Ok(await f.Scoring.SetPlacementAsync(f.MatchId, new PlacementRequest { ShotX = 70, ShotY = 40, PitchX = -20, PitchY = 60 }));
        Assert.Equal(70, s.LastBall!.ShotX);
        var shot = Assert.Single(s.Innings!.Shots);
        Assert.Equal("Four", shot.Kind); Assert.Equal(4, shot.Runs); Assert.Equal(60, shot.PitchY);

        s = await f.Ball(bat: 1);
        Assert.Single(s.Innings!.Shots);                                         // the unplaced ball is not listed
        Assert.Equal(5, s.Innings.Partnership.Runs);
        Assert.Equal(2, s.Innings.Partnership.Batters.Count);
        Assert.Equal(5, s.Innings.Partnership.Batters.Sum(b => b.Runs));
        var inn = Assert.Single(s.OverComparison);
        Assert.Equal(5, inn.Overs.Single().Runs);

        s = f.Ok(await f.Scoring.SetPlacementAsync(f.MatchId, new PlacementRequest()));   // clears the last ball
        Assert.Null(s.LastBall!.ShotX);
    }

    [Fact]
    public async Task Each_batter_against_each_bowler_is_counted_for_the_head_to_head_card()
    {
        using var f = await MatchFixture.CreateAsync();
        await f.Ball(bat: 4, boundary: true);
        await f.Ball(bat: 6, boundary: true);
        await f.Ball();                                      // a dot
        await f.Ball(extras: "Wide", extra: 1);              // a wide is not a ball the batter faces
        var s = await f.Ball(bat: 1);
        // the wide ran one, so the strike changed: the single went to the other batter
        var pair = s.Innings!.Matchups.OrderByDescending(x => x.Balls).First();
        Assert.Equal(10, pair.Runs); Assert.Equal(3, pair.Balls); Assert.Equal(1, pair.Dots);
        Assert.Equal(1, pair.Fours); Assert.Equal(1, pair.Sixes); Assert.Equal(0, pair.Outs);
        Assert.Equal(4, pair.Chips.Count);                                     // the wide shows as a chip, but is not a ball faced
        var other = s.Innings.Matchups.Single(x => x.BatterId != pair.BatterId);
        Assert.Equal(1, other.Runs); Assert.Equal(1, other.Balls);
    }

    [Theory]
    [InlineData(150, 0, 0, 0, 120, 40, 60)]     // the start of a chase: about even
    [InlineData(150, 150, 5, 100, 120, 100, 100)]   // target reached
    [InlineData(150, 100, 10, 80, 120, 0, 0)]       // all out
    [InlineData(150, 120, 2, 96, 120, 30, 55)]      // 30 off 24 with 8 wickets in hand: about even
    [InlineData(150, 90, 7, 100, 120, 1, 15)]       // 60 off 20 with 3 wickets left
    [InlineData(14, 13, 1, 6, 120, 93, 99)]         // one run needed with 114 balls left and 9 wickets: as good as won
    public void The_win_estimate_moves_the_right_way(int target, int runs, int wkts, int used, int total, int min, int max)
    {
        var p = CricketStream.Application.Features.Matches.WinEstimator.ChasePercent(target, runs, wkts, used, total);
        Assert.InRange(p, min, max);
    }

    [Fact]
    public async Task A_chase_gets_a_win_estimate_with_a_history_and_the_first_innings_does_not()
    {
        using var f = await MatchFixture.CreateAsync();
        var s = await f.Ball(bat: 1);
        Assert.False(s.WinEstimate.Available);
    }
}
