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
}
