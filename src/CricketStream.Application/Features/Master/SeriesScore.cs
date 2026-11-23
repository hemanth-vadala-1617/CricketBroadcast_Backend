using CricketStream.Application.Interfaces;
using CricketStream.Contracts.Master;
using CricketStream.Domain.Entities;
using CricketStream.Domain.Enums;
using CricketStream.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace CricketStream.Application.Features.Master;

/// <summary>The series score of a series, read from the results of its finished matches (always recomputed, never stored).</summary>
public static class SeriesScore
{
    public static bool IsSeries(Tournament t) => t.Kind == CompetitionKind.Series && t.SeriesTeamAId is not null && t.SeriesTeamBId is not null;

    public static async Task<SeriesStandingDto?> StandingAsync(ICricketDbContext db, Tournament t)
    {
        if (!IsSeries(t)) return null;
        var a = t.SeriesTeamAId!.Value; var b = t.SeriesTeamBId!.Value;
        var names = await db.Teams.AsNoTracking().Where(x => x.Id == a || x.Id == b).ToDictionaryAsync(x => x.Id, x => x.ShortName);
        var results = await db.Matches.AsNoTracking()
            .Where(m => m.TournamentId == t.Id && m.ResultType != MatchResultType.None && m.Status != MatchStatus.Cancelled)
            .Select(m => new SeriesResult(m.WinnerTeamId, m.ResultType)).ToListAsync();
        var s = SeriesRules.Standing(t.SeriesMatches ?? 0, a, names.GetValueOrDefault(a, "A"), b, names.GetValueOrDefault(b, "B"), results);
        return new SeriesStandingDto
        {
            TeamAShortName = names.GetValueOrDefault(a, ""), TeamBShortName = names.GetValueOrDefault(b, ""),
            TeamAWins = s.AWins, TeamBWins = s.BWins, Ties = s.Ties, Draws = s.Draws, NoResults = s.NoResults,
            Played = s.Played, Remaining = s.Remaining, Decided = s.Decided, Text = s.Text,
        };
    }
}
