using CricketStream.Contracts.Graphics;
using Xunit;

namespace CricketStream.Application.Tests;

public class OneCardAtATimeTests
{
    private static SetGraphicRequest On() => new() { IsVisible = true };

    [Fact]
    public async Task Showing_a_big_card_takes_the_other_big_cards_down()
    {
        using var f = await MatchFixture.CreateAsync();
        f.Ok(await f.Graphics.SetAsync(f.MatchId, "WagonWheel", On()));
        var s = f.Ok(await f.Graphics.SetAsync(f.MatchId, "FullScorecard", On()));
        Assert.True(s.Graphics["FullScorecard"].IsVisible);
        Assert.False(s.Graphics["WagonWheel"].IsVisible);
        s = f.Ok(await f.Graphics.SetAsync(f.MatchId, "MatchSummary", On()));
        Assert.Equal(new[] { "MatchSummary" }, s.Graphics.Where(g => g.Value.IsVisible && CricketStream.Application.Features.Graphics.GraphicsService.OneAtATime.Contains(g.Key)).Select(g => g.Key).ToArray());
    }

    [Fact]
    public async Task The_scorebug_strips_and_alerts_stay_on_when_a_big_card_comes_up()
    {
        using var f = await MatchFixture.CreateAsync();
        f.Ok(await f.Graphics.SetAsync(f.MatchId, "Alert", new SetGraphicRequest { IsVisible = true, Payload = System.Text.Json.JsonDocument.Parse("{\"text\":\"Hi\",\"tone\":\"info\"}").RootElement }));
        var s = f.Ok(await f.Graphics.SetAsync(f.MatchId, "FullScorecard", On()));
        Assert.True(s.Graphics["Scorebug"].IsVisible);
        Assert.True(s.Graphics["Alert"].IsVisible);
    }

    [Fact]
    public async Task Hiding_a_card_does_not_touch_the_others()
    {
        using var f = await MatchFixture.CreateAsync();
        f.Ok(await f.Graphics.SetAsync(f.MatchId, "WagonWheel", On()));
        var s = f.Ok(await f.Graphics.SetAsync(f.MatchId, "Timeline", new SetGraphicRequest { IsVisible = false }));
        Assert.True(s.Graphics["WagonWheel"].IsVisible);
    }
}
