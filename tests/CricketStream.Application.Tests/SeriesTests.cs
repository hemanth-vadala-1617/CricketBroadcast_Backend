using CricketStream.Contracts.Master;
using CricketStream.Contracts.Matches;
using CricketStream.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CricketStream.Application.Tests;

/// <summary>A bilateral series: two teams, numbered matches, and a series score that follows the results.</summary>
public class SeriesTests
{
    private static async Task<(MatchFixture f, TournamentDto series, CreateMatchRequest template)> SeriesAsync(int matches = 3)
    {
        var f = await MatchFixture.CreateAsync(startInnings: false);
        var existing = await f.Db.Matches.AsNoTracking().FirstAsync(m => m.Id == f.MatchId);
        var saved = await f.MasterData.SaveTournamentAsync(null, new TournamentDto
        {
            Name = "India tour of Australia", ShortName = "IND v AUS", Season = "2026", Format = "T20",
            StartDate = DateTimeOffset.UtcNow, EndDate = DateTimeOffset.UtcNow.AddDays(10),
            Kind = "Series", SeriesMatches = matches, SeriesTeamAId = f.India.Id, SeriesTeamBId = f.Australia.Id,
        });
        Assert.True(saved.Succeeded, saved.Error?.Message);
        var template = new CreateMatchRequest
        {
            TournamentId = saved.Value!.Id, HomeTeamId = f.Australia.Id, AwayTeamId = f.India.Id,
            VenueId = existing.VenueId, MatchRulesId = existing.MatchRulesId, MatchFormat = "T20",
        };
        return (f, saved.Value!, template);
    }

    private static async Task Finish(MatchFixture f, Guid matchId, Guid? winner, MatchResultType type = MatchResultType.Win)
    {
        var m = await f.Db.Matches.FirstAsync(x => x.Id == matchId);
        m.Status = MatchStatus.Completed; m.ResultType = type; m.WinnerTeamId = winner;
        await f.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_series_needs_two_different_teams_and_a_sensible_length()
    {
        using var f = await MatchFixture.CreateAsync(startInnings: false);
        var dto = new TournamentDto { Name = "S", ShortName = "S", Format = "ODI", StartDate = DateTimeOffset.UtcNow, EndDate = DateTimeOffset.UtcNow, Kind = "Series", SeriesMatches = 3 };
        Assert.False((await f.MasterData.SaveTournamentAsync(null, dto)).Succeeded);
        dto.SeriesTeamAId = f.India.Id; dto.SeriesTeamBId = f.India.Id;
        Assert.False((await f.MasterData.SaveTournamentAsync(null, dto)).Succeeded);
        dto.SeriesTeamBId = f.Australia.Id; dto.SeriesMatches = 0;
        Assert.False((await f.MasterData.SaveTournamentAsync(null, dto)).Succeeded);
        dto.SeriesMatches = 3;
        var ok = await f.MasterData.SaveTournamentAsync(null, dto);
        Assert.True(ok.Succeeded, ok.Error?.Message);
        Assert.Equal("Series", ok.Value!.Kind);
        Assert.Equal("3-match series", ok.Value.Standing!.Text);
        // both teams are filed under the series on the Teams page
        Assert.Equal(2, await f.Db.TournamentTeams.CountAsync(x => x.TournamentId == ok.Value.Id));
    }

    [Fact]
    public async Task Matches_are_numbered_in_turn_and_only_between_the_two_teams()
    {
        var (f, series, t) = await SeriesAsync();
        using var _ = f;
        var first = await f.Matches.CreateAsync(t);
        Assert.True(first.Succeeded, first.Error?.Message);
        Assert.Equal(1, first.Value!.SeriesMatchNumber);
        Assert.Equal("1st T20", first.Value.SeriesLabel);
        Assert.EndsWith(", 1st T20", first.Value.Title);

        var third = await f.Matches.CreateAsync(new CreateMatchRequest { TournamentId = t.TournamentId, HomeTeamId = t.AwayTeamId, AwayTeamId = t.HomeTeamId, VenueId = t.VenueId, MatchRulesId = t.MatchRulesId, MatchFormat = "T20", SeriesMatchNumber = 3 });
        Assert.Equal("3rd T20", third.Value!.SeriesLabel);
        var second = await f.Matches.CreateAsync(t);                 // the next free number is 2
        Assert.Equal(2, second.Value!.SeriesMatchNumber);

        Assert.False((await f.Matches.CreateAsync(t)).Succeeded);   // all three exist
        var taken = new CreateMatchRequest { TournamentId = t.TournamentId, HomeTeamId = t.HomeTeamId, AwayTeamId = t.AwayTeamId, VenueId = t.VenueId, MatchRulesId = t.MatchRulesId, MatchFormat = "T20", SeriesMatchNumber = 2 };
        Assert.False((await f.Matches.CreateAsync(taken)).Succeeded);

        var other = new Domain.Entities.Team { Name = "England", ShortName = "ENG" };
        f.Db.Teams.Add(other); await f.Db.SaveChangesAsync();
        var wrong = new CreateMatchRequest { TournamentId = series.Id, HomeTeamId = other.Id, AwayTeamId = f.India.Id, VenueId = t.VenueId, MatchRulesId = t.MatchRulesId, MatchFormat = "T20" };
        var r = await f.Matches.CreateAsync(wrong);
        Assert.False(r.Succeeded);
        Assert.Contains("between those two teams", r.Error!.Message);
    }

    [Fact]
    public async Task The_series_score_follows_the_results_and_reaches_the_overlay()
    {
        var (f, series, t) = await SeriesAsync();
        using var _ = f;
        var m1 = (await f.Matches.CreateAsync(t)).Value!;
        var m2 = (await f.Matches.CreateAsync(t)).Value!;

        var s = (await f.Matches.GetStateAsync(m2.Id))!;
        Assert.Equal("2nd T20", s.Series!.MatchLabel);
        Assert.Equal("3-match series", s.Series.ScoreText);

        await Finish(f, m1.Id, f.India.Id);
        s = (await f.Matches.GetStateAsync(m2.Id))!;
        Assert.Equal("IND lead 1-0", s.Series!.ScoreText);
        Assert.Equal(0, s.Series.HomeWins);                          // Australia are at home
        Assert.Equal(1, s.Series.AwayWins);

        await Finish(f, m2.Id, f.India.Id);
        var list = await f.MasterData.ListTournamentsAsync(null);
        var st = list.Single(x => x.Id == series.Id).Standing!;
        Assert.True(st.Decided);
        Assert.Equal("IND win the series 2-0", st.Text);

        // the plain tournament of the fixture has no series score
        Assert.Null(list.Single(x => x.Id != series.Id).Standing);
        Assert.Null((await f.Matches.GetStateAsync(f.MatchId))!.Series);
    }

    [Fact]
    public async Task A_series_cannot_be_shortened_below_its_numbered_matches()
    {
        var (f, series, t) = await SeriesAsync(5);
        using var _ = f;
        await f.Matches.CreateAsync(new CreateMatchRequest { TournamentId = t.TournamentId, HomeTeamId = t.HomeTeamId, AwayTeamId = t.AwayTeamId, VenueId = t.VenueId, MatchRulesId = t.MatchRulesId, MatchFormat = "T20", SeriesMatchNumber = 4 });
        series.SeriesMatches = 3;
        Assert.False((await f.MasterData.SaveTournamentAsync(series.Id, series)).Succeeded);
        series.SeriesMatches = 4;
        Assert.True((await f.MasterData.SaveTournamentAsync(series.Id, series)).Succeeded);
    }
}
