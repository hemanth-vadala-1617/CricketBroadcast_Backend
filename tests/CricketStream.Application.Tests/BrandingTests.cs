using CricketStream.Application.Features.Branding;
using CricketStream.Application.Features.Matches;
using CricketStream.Contracts.Graphics;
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
}
