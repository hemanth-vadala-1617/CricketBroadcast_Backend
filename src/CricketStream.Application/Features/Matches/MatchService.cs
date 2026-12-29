using CricketStream.Application.Common;
using CricketStream.Application.Features.Scoring;
using CricketStream.Application.Interfaces;
using CricketStream.Contracts.Matches;
using CricketStream.Domain.Entities;
using CricketStream.Domain.Enums;
using CricketStream.Domain.Rules;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace CricketStream.Application.Features.Matches;

public class MatchService : IMatchService {
    private readonly ICricketDbContext _db;
    private readonly MatchCommitter _committer;
    private readonly IMatchStateService _state;
    private readonly IValidator<CreateMatchRequest> _createValidator;
    private readonly IValidator<SetSquadRequest> _squadValidator;
    private readonly IValidator<StartInningsRequest> _inningsValidator;
    private readonly IValidator<WinProbabilityRequest> _probValidator;

    public MatchService(ICricketDbContext db, MatchCommitter committer, IMatchStateService state,
        IValidator<CreateMatchRequest> createValidator, IValidator<SetSquadRequest> squadValidator,
        IValidator<StartInningsRequest> inningsValidator, IValidator<WinProbabilityRequest> probValidator) {
        _db = db; _committer = committer; _state = state; _createValidator = createValidator;
        _squadValidator = squadValidator; _inningsValidator = inningsValidator; _probValidator = probValidator;
    }

    private static Result<MatchStateDto> Fail_(ErrorKind k, string m) => Result<MatchStateDto>.Fail(new Error(k, m));
    private static Result<MatchStateDto> NotFound() => Fail_(ErrorKind.NotFound, "Match not found.");

    private IQueryable<Match> Full() => _db.Matches
        .Include(m => m.HomeTeam).Include(m => m.AwayTeam).Include(m => m.Venue).Include(m => m.Tournament)
        .Include(m => m.MatchRules).Include(m => m.MatchPlayers).Include(m => m.Innings);

    private static MatchResponse Map(Match m) => new() {
        Id = m.Id, Title = m.Title, TournamentId = m.TournamentId, TournamentName = m.Tournament.Name,
        HomeTeamId = m.HomeTeamId, AwayTeamId = m.AwayTeamId, HomeTeamName = m.HomeTeam.Name, AwayTeamName = m.AwayTeam.Name,
        HomeShortName = m.HomeTeam.ShortName, AwayShortName = m.AwayTeam.ShortName,
        VenueId = m.VenueId, VenueName = m.Venue.Name, MatchRulesId = m.MatchRulesId, OverlayThemeId = m.OverlayThemeId,
        MatchFormat = m.MatchFormat.ToString(), Status = m.Status.ToString(), ScheduledStart = m.ScheduledStart,
        TossWinnerTeamId = m.TossWinnerTeamId, TossDecision = m.TossDecision?.ToString(), ResultText = m.ResultText,
        SquadSize = m.MatchPlayers.Count(p => p.IsPlayingXI),
        SeriesMatchNumber = m.SeriesMatchNumber,
        SeriesLabel = m.SeriesMatchNumber is { } n && m.Tournament.Kind == CompetitionKind.Series ? SeriesRules.LabelFor(n, m.MatchFormat, m.Tournament.SeriesTests, m.Tournament.SeriesOdis, m.Tournament.SeriesT20s) : null,
    };

    /// <summary>For a series: the match must be between its two teams, and gets a free match number (the next one unless one is asked for).
    /// Returns the number to store (null outside a series).</summary>
    private async Task<Result<int?>> SeriesNumberAsync(CreateMatchRequest r, Guid? matchId) {
        var t = await _db.Tournaments.AsNoTracking().FirstAsync(x => x.Id == r.TournamentId);
        if (t.Kind != CompetitionKind.Series || t.SeriesTeamAId is not { } a || t.SeriesTeamBId is not { } b) return Result<int?>.Ok(null);
        var pair = new[] { a, b };
        if (!pair.Contains(r.HomeTeamId) || !pair.Contains(r.AwayTeamId))
            return Result<int?>.Fail(Fail.Validation($"{t.Name} is a series between two teams; a match in it must be between those two teams."));
        var taken = await _db.Matches.Where(m => m.TournamentId == t.Id && m.Id != matchId && m.Status != MatchStatus.Cancelled && m.SeriesMatchNumber != null)
            .Select(m => m.SeriesMatchNumber!.Value).ToListAsync();
        var total = t.SeriesMatches ?? 0;
        var format = Enum.Parse<MatchFormat>(r.MatchFormat, true);
        var plan = SeriesRules.Plan(t.SeriesTests, t.SeriesOdis, t.SeriesT20s);   // empty = a series of one format
        string Label(int n) => SeriesRules.LabelFor(n, format, t.SeriesTests, t.SeriesOdis, t.SeriesT20s);
        if (r.SeriesMatchNumber is { } want) {
            if (want < 1 || want > total) return Result<int?>.Fail(Fail.Validation($"{t.Name} has {total} matches; pick a match number from 1 to {total}."));
            if (plan.Count > 0 && plan[want - 1] != format) return Result<int?>.Fail(Fail.Validation($"Match {want} of {t.Name} is the {Label(want)}; choose {plan[want - 1]} as the format."));
            if (taken.Contains(want)) return Result<int?>.Fail(Fail.Validation($"The {Label(want)} of this series already exists."));
            return Result<int?>.Ok(want);
        }
        for (var n = 1; n <= total; n++) if (!taken.Contains(n) && (plan.Count == 0 || plan[n - 1] == format)) return Result<int?>.Ok(n);
        if (plan.Count > 0) return Result<int?>.Fail(Fail.Validation($"All the {format} matches of {t.Name} already exist. Change the number of {format} matches to add another."));
        return Result<int?>.Fail(Fail.Validation($"All {total} matches of {t.Name} already exist. Make the series longer to add another."));
    }

    // ---------------- queries ----------------
    public async Task<List<MatchResponse>> ListAsync(string? status, Guid? tournamentId, string? search) {
        var q = _db.Matches.AsNoTracking()
            .Include(m => m.HomeTeam).Include(m => m.AwayTeam).Include(m => m.Venue).Include(m => m.Tournament).Include(m => m.MatchPlayers)
            .AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) {
            if (status.Equals("live", StringComparison.OrdinalIgnoreCase)) {
                var live = new[] { MatchStatus.Live, MatchStatus.InningsBreak, MatchStatus.RainDelay, MatchStatus.Paused };
                q = q.Where(m => live.Contains(m.Status));
            } else if (Enum.TryParse<MatchStatus>(status, true, out var s)) q = q.Where(m => m.Status == s);
        }
        if (tournamentId is { } t) q = q.Where(m => m.TournamentId == t);
        if (!string.IsNullOrWhiteSpace(search)) {
            var like = search.Trim().ToLower();
            q = q.Where(m => m.Title.ToLower().Contains(like) || m.HomeTeam.Name.ToLower().Contains(like) || m.AwayTeam.Name.ToLower().Contains(like));
        }
        var rows = await q.OrderByDescending(m => m.ScheduledStart ?? m.CreatedAt).Take(200).ToListAsync();
        return rows.Select(Map).ToList();
    }

    public async Task<MatchResponse?> GetAsync(Guid id) {
        var m = await Full().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return m is null ? null : Map(m);
    }

    public Task<MatchStateDto?> GetStateAsync(Guid id) => _state.GetAsync(id);

    // ---------------- CRUD ----------------
    private async Task<Error?> CheckRefsAsync(CreateMatchRequest r) {
        if (!await _db.Tournaments.AnyAsync(x => x.Id == r.TournamentId)) return Fail.Validation("Tournament not found.");
        if (!await _db.Teams.AnyAsync(x => x.Id == r.HomeTeamId && x.IsActive)) return Fail.Validation("Home team not found or inactive.");
        if (!await _db.Teams.AnyAsync(x => x.Id == r.AwayTeamId && x.IsActive)) return Fail.Validation("Away team not found or inactive.");
        if (!await _db.Venues.AnyAsync(x => x.Id == r.VenueId)) return Fail.Validation("Venue not found.");
        if (!await _db.MatchRules.AnyAsync(x => x.Id == r.MatchRulesId)) return Fail.Validation("Match rules not found.");
        if (r.OverlayThemeId is { } th && !await _db.OverlayThemes.AnyAsync(x => x.Id == th)) return Fail.Validation("Overlay theme not found.");
        return null;
    }

    public async Task<Result<MatchResponse>> CreateAsync(CreateMatchRequest request) {
        var bad = await _createValidator.FirstErrorAsync(request);
        if (bad is not null) return Result<MatchResponse>.Fail(Fail.Validation(bad));
        var refs = await CheckRefsAsync(request);
        if (refs is not null) return Result<MatchResponse>.Fail(refs);

        var series = await SeriesNumberAsync(request, null);
        if (!series.Succeeded) return Result<MatchResponse>.Fail(series.Error!);

        var home = await _db.Teams.FindAsync(request.HomeTeamId);
        var away = await _db.Teams.FindAsync(request.AwayTeamId);
        var format = Enum.Parse<MatchFormat>(request.MatchFormat, true);
        var tour = await _db.Tournaments.AsNoTracking().FirstAsync(x => x.Id == request.TournamentId);
        var label = series.Value is { } num ? $", {SeriesRules.LabelFor(num, format, tour.SeriesTests, tour.SeriesOdis, tour.SeriesT20s)}" : "";
        var match = new Match {
            TournamentId = request.TournamentId, HomeTeamId = request.HomeTeamId, AwayTeamId = request.AwayTeamId,
            VenueId = request.VenueId, MatchRulesId = request.MatchRulesId, OverlayThemeId = request.OverlayThemeId,
            Title = string.IsNullOrWhiteSpace(request.Title) ? $"{home!.Name} vs {away!.Name}{label}" : request.Title.Trim(),
            MatchFormat = format, ScheduledStart = request.ScheduledStart, SeriesMatchNumber = series.Value,
            Version = 1,
        };
        _db.Matches.Add(match);
        await _db.SaveChangesAsync();
        return Result<MatchResponse>.Ok((await GetAsync(match.Id))!);
    }

    /// <summary>Creates the matches a series is planned to have that do not exist yet: Tests, then ODIs, then T20s (or the series' one format),
    /// the two teams taking turns as the home side, each with the match rules that fit its format. Date and venue can be changed on each match afterwards.</summary>
    public async Task<Result<List<MatchResponse>>> CreateSeriesMatchesAsync(Guid tournamentId, CreateSeriesMatchesRequest request) {
        var t = await _db.Tournaments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == tournamentId);
        if (t is null) return Result<List<MatchResponse>>.Fail(Fail.NotFound("Series not found."));
        if (t.Kind != CompetitionKind.Series || t.SeriesTeamAId is not { } a || t.SeriesTeamBId is not { } b)
            return Result<List<MatchResponse>>.Fail(Fail.Unprocessable("This competition is not a series between two teams."));
        var venueId = request.VenueId ?? (await _db.Venues.AsNoTracking().OrderBy(v => v.Name).Select(v => (Guid?)v.Id).FirstOrDefaultAsync());
        if (venueId is null) return Result<List<MatchResponse>>.Fail(Fail.Unprocessable("Add a venue first."));
        var rules = await _db.MatchRules.AsNoTracking().ToListAsync();
        var plan = SeriesRules.Plan(t.SeriesTests, t.SeriesOdis, t.SeriesT20s);
        if (plan.Count == 0) for (var i = 0; i < (t.SeriesMatches ?? 0); i++) plan.Add(t.Format);
        var taken = (await _db.Matches.AsNoTracking().Where(m => m.TournamentId == t.Id && m.Status != MatchStatus.Cancelled && m.SeriesMatchNumber != null)
            .Select(m => m.SeriesMatchNumber!.Value).ToListAsync()).ToHashSet();
        var created = new List<MatchResponse>();
        for (var n = 1; n <= plan.Count; n++) {
            if (taken.Contains(n)) continue;
            var format = plan[n - 1];
            var rule = (format == MatchFormat.TEST ? rules.FirstOrDefault(r => r.IsTest)
                : format == MatchFormat.ODI ? rules.FirstOrDefault(r => !r.IsTest && r.OversPerInnings == 50)
                : rules.FirstOrDefault(r => !r.IsTest && r.OversPerInnings == 20 && r.Name.Contains("T20", StringComparison.OrdinalIgnoreCase)) ?? rules.FirstOrDefault(r => !r.IsTest && r.OversPerInnings == 20))
                ?? (t.DefaultMatchRulesId is { } d ? rules.FirstOrDefault(r => r.Id == d) : null) ?? rules.FirstOrDefault();
            if (rule is null) return Result<List<MatchResponse>>.Fail(Fail.Unprocessable("Add match rules first."));
            var made = await CreateAsync(new CreateMatchRequest {
                TournamentId = t.Id, HomeTeamId = n % 2 == 1 ? a : b, AwayTeamId = n % 2 == 1 ? b : a, VenueId = venueId.Value, MatchRulesId = rule.Id,
                MatchFormat = format.ToString(), SeriesMatchNumber = n,
            });
            if (!made.Succeeded) return Result<List<MatchResponse>>.Fail(made.Error!);
            created.Add(made.Value!);
        }
        return Result<List<MatchResponse>>.Ok(created);
    }

    public async Task<Result<MatchResponse>> UpdateAsync(Guid id, CreateMatchRequest request) {
        var bad = await _createValidator.FirstErrorAsync(request);
        if (bad is not null) return Result<MatchResponse>.Fail(Fail.Validation(bad));
        var match = await _db.Matches.FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return Result<MatchResponse>.Fail(Fail.NotFound("Match not found."));
        if (match.Status != MatchStatus.Scheduled) return Result<MatchResponse>.Fail(Fail.Unprocessable("Only a scheduled match can be edited."));
        var refs = await CheckRefsAsync(request);
        if (refs is not null) return Result<MatchResponse>.Fail(refs);
        // keep its number unless another is asked for or it moved to another competition
        if (request.SeriesMatchNumber is null && request.TournamentId == match.TournamentId) request.SeriesMatchNumber = match.SeriesMatchNumber;
        var series = await SeriesNumberAsync(request, id);
        if (!series.Succeeded) return Result<MatchResponse>.Fail(series.Error!);
        match.SeriesMatchNumber = series.Value;

        if (match.HomeTeamId != request.HomeTeamId || match.AwayTeamId != request.AwayTeamId) {
            var old = await _db.MatchPlayers.Where(p => p.MatchId == id).ToListAsync();
            _db.MatchPlayers.RemoveRange(old); // squads belonged to the old teams
            _db.MatchStaff.RemoveRange(await _db.MatchStaff.Where(s => s.MatchId == id).ToListAsync());
        }
        match.TournamentId = request.TournamentId; match.HomeTeamId = request.HomeTeamId; match.AwayTeamId = request.AwayTeamId;
        match.VenueId = request.VenueId; match.MatchRulesId = request.MatchRulesId; match.OverlayThemeId = request.OverlayThemeId;
        match.MatchFormat = Enum.Parse<MatchFormat>(request.MatchFormat, true); match.ScheduledStart = request.ScheduledStart;
        if (!string.IsNullOrWhiteSpace(request.Title)) match.Title = request.Title.Trim();
        match.Version++; match.UpdatedAt = DateTimeOffset.UtcNow;
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Result<MatchResponse>.Fail(Fail.Conflict("The match changed; refresh and try again.")); }
        return Result<MatchResponse>.Ok((await GetAsync(id))!);
    }

    public async Task<Result<bool>> DeleteAsync(Guid id) {
        var match = await _db.Matches.Include(m => m.Innings).FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return Result<bool>.Fail(Fail.NotFound("Match not found."));
        if (match.Status != MatchStatus.Scheduled || match.Innings.Count > 0)
            return Result<bool>.Fail(Fail.Unprocessable("Only a match that has not started can be deleted."));
        var gfx = await _db.OverlayGraphicStates.Where(g => g.MatchId == id).ToListAsync();
        _db.OverlayGraphicStates.RemoveRange(gfx);
        _db.Matches.Remove(match);
        await _db.SaveChangesAsync();
        return Result<bool>.Ok(true);
    }

    // ---------------- squads ----------------
    public async Task<Result<List<SquadDto>>> GetSquadsAsync(Guid id) {
        var match = await _db.Matches.AsNoTracking().Include(m => m.MatchPlayers).ThenInclude(p => p.Player).Include(m => m.MatchStaff).FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return Result<List<SquadDto>>.Fail(Fail.NotFound("Match not found."));
        SquadDto Squad(Guid team) => new() {
            TeamId = team,
            Players = match.MatchPlayers.Where(p => p.TeamId == team).OrderBy(p => p.IsPlayingXI ? 0 : 1).ThenBy(p => p.BattingOrder)
                .Select(p => new SquadMemberDto {
                    PlayerId = p.PlayerId, Name = p.Player.DisplayName, PhotoUrl = p.Player.PhotoUrl, Role = p.Player.PlayerRole.ToString(), IsPlayingXI = p.IsPlayingXI,
                    IsCaptain = p.IsCaptain, IsWicketKeeper = p.IsWicketKeeper, BattingOrder = p.BattingOrder,
                }).ToList(),
            Staff = match.MatchStaff.Where(s => s.TeamId == team).OrderBy(s => s.SortOrder).Select(s => new SquadStaffRequest { Name = s.Name, Role = s.Role }).ToList(),
        };
        return Result<List<SquadDto>>.Ok(new() { Squad(match.HomeTeamId), Squad(match.AwayTeamId) });
    }

    public async Task<Result<MatchStateDto>> SetSquadAsync(Guid id, SetSquadRequest request) {
        var bad = await _squadValidator.FirstErrorAsync(request);
        if (bad is not null) return Fail_(ErrorKind.Validation, bad);
        var match = await _db.Matches.Include(m => m.MatchPlayers).Include(m => m.MatchStaff).FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        if (match.Status is not (MatchStatus.Scheduled or MatchStatus.TossCompleted))
            return Fail_(ErrorKind.Unprocessable, "The squad is locked once the match has started.");
        if (request.TeamId != match.HomeTeamId && request.TeamId != match.AwayTeamId)
            return Fail_(ErrorKind.Validation, "The team is not playing in this match.");

        var ids = request.Players.Select(p => p.PlayerId).ToList();
        var found = await _db.Players.Where(p => ids.Contains(p.Id) && p.IsActive).Select(p => p.Id).ToListAsync();
        if (found.Count != ids.Count) return Fail_(ErrorKind.Validation, "One or more players were not found or are inactive.");
        var otherTeam = match.MatchPlayers.Where(p => p.TeamId != request.TeamId).Select(p => p.PlayerId).ToHashSet();
        if (ids.Any(otherTeam.Contains)) return Fail_(ErrorKind.Validation, "A player cannot be in both squads.");

        _db.MatchPlayers.RemoveRange(match.MatchPlayers.Where(p => p.TeamId == request.TeamId).ToList());
        var order = 1;
        foreach (var p in request.Players)
            _db.MatchPlayers.Add(new MatchPlayer {
                MatchId = id, TeamId = request.TeamId, PlayerId = p.PlayerId, IsPlayingXI = p.IsPlayingXI,
                IsSubstitute = !p.IsPlayingXI, IsCaptain = p.IsCaptain, IsWicketKeeper = p.IsWicketKeeper,
                BattingOrder = p.IsPlayingXI ? (p.BattingOrder > 0 ? p.BattingOrder : order++) : 0,
            });
        _db.MatchStaff.RemoveRange(match.MatchStaff.Where(s => s.TeamId == request.TeamId).ToList());
        var staffOrder = 0;
        foreach (var s in request.Staff)
            _db.MatchStaff.Add(new MatchStaff { MatchId = id, TeamId = request.TeamId, Name = s.Name.Trim(), Role = s.Role.Trim(), SortOrder = staffOrder++ });
        return await _committer.CommitAsync(match);
    }

    // ---------------- lifecycle ----------------
    public async Task<Result<MatchStateDto>> RecordTossAsync(Guid id, TossRequest request) {
        var match = await _db.Matches.Include(m => m.MatchPlayers).FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        if (match.Status != MatchStatus.Scheduled) return Fail_(ErrorKind.Unprocessable, "The toss can only be recorded while the match is scheduled.");
        if (request.TossWinnerTeamId != match.HomeTeamId && request.TossWinnerTeamId != match.AwayTeamId)
            return Fail_(ErrorKind.Validation, "The toss winner must be one of the two teams.");
        if (!Enum.TryParse<TossDecision>(request.TossDecision, true, out var decision))
            return Fail_(ErrorKind.Validation, "Toss decision must be Bat or Bowl.");
        foreach (var team in new[] { match.HomeTeamId, match.AwayTeamId })
            if (match.MatchPlayers.Count(p => p.TeamId == team && p.IsPlayingXI) < 2)
                return Fail_(ErrorKind.Unprocessable, "Both teams need a playing XI (at least 2 players) before the toss.");
        match.TossWinnerTeamId = request.TossWinnerTeamId; match.TossDecision = decision; match.Status = MatchStatus.TossCompleted;
        return await _committer.CommitAsync(match);
    }

    public async Task<Result<MatchStateDto>> StartMatchAsync(Guid id) {
        var match = await _db.Matches.FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        if (match.Status != MatchStatus.TossCompleted) return Fail_(ErrorKind.Unprocessable, "The match can only start after the toss.");
        match.Status = MatchStatus.Live; match.ActualStart = DateTimeOffset.UtcNow; match.CurrentDay = 1; match.CurrentSession = 1;
        return await _committer.CommitAsync(match);
    }

    public async Task<Result<MatchStateDto>> StartInningsAsync(Guid id, StartInningsRequest request) {
        var bad = await _inningsValidator.FirstErrorAsync(request);
        if (bad is not null) return Fail_(ErrorKind.Validation, bad);
        var match = await Full().FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        var rules = match.MatchRules;
        var all = match.Innings.OrderBy(i => i.InningsNumber).ToList();
        var last = all.LastOrDefault();
        var mainCount = Math.Max(1, rules.InningsPerSide) * 2;

        // A Super Over: a tied limited-overs match gets one-over innings in pairs (the side that batted second bats first) until one side wins.
        var tied = match.Status == MatchStatus.Completed && match.ResultType == MatchResultType.Tie;
        var superInnings = all.Count(i => i.IsSuperOver);
        var superOver = request.SuperOver || (last is { IsSuperOver: true } && superInnings % 2 == 1);
        if (superOver) {
            if (rules.IsTest) return Fail_(ErrorKind.Unprocessable, "A Test match has no Super Over.");
            if (all.Count < mainCount) return Fail_(ErrorKind.Unprocessable, "A Super Over can only be played after the match is tied.");
            if (superInnings % 2 == 0 && !tied) return Fail_(ErrorKind.Unprocessable, "A Super Over can only be played when the match is tied.");
        }
        if (match.Status is not (MatchStatus.Live or MatchStatus.InningsBreak) && !(superOver && tied))
            return Fail_(ErrorKind.Unprocessable, "Start the match first.");

        if (last is not null && last.Status != InningsStatus.Completed) return Fail_(ErrorKind.Unprocessable, "The current innings is still in progress.");
        if (!superOver && all.Count >= mainCount) return Fail_(ErrorKind.Unprocessable, "All innings have been played. Complete the match.");

        var expected = MatchStateBuilder.NextBattingTeamId(match, all);
        var batting = request.BattingTeamId ?? expected;
        if (batting is null) return Fail_(ErrorKind.Unprocessable, "Record the toss first.");
        if (batting != match.HomeTeamId && batting != match.AwayTeamId) return Fail_(ErrorKind.Validation, "The batting team is not playing in this match.");
        if (superOver && batting != expected) return Fail_(ErrorKind.Validation, "In a Super Over the side that batted second bats first, then the other side chases.");

        var followOn = false;
        if (!superOver && batting != expected) {
            var fo = rules.IsTest && all.Count == 2 && last!.BattingTeamId == batting &&
                     CricketRules.FollowOnAvailable(rules, all[0].TotalRuns, all[1].TotalRuns);
            if (!fo) return Fail_(ErrorKind.Validation, "That batting order is not allowed (follow-on is only possible when enabled and the lead is large enough).");
            followOn = true;
        }
        var bowling = batting == match.HomeTeamId ? match.AwayTeamId : match.HomeTeamId;

        bool InXi(Guid team, Guid player) => match.MatchPlayers.Any(p => p.TeamId == team && p.PlayerId == player && p.IsPlayingXI);
        if (!InXi(batting.Value, request.StrikerId) || !InXi(batting.Value, request.NonStrikerId))
            return Fail_(ErrorKind.Validation, "The openers must be in the batting team's playing XI.");
        if (!InXi(bowling, request.BowlerId)) return Fail_(ErrorKind.Validation, "The opening bowler must be in the fielding team's playing XI.");

        var number = all.Count + 1;
        var mine = all.Where(i => i.BattingTeamId == batting).ToList();
        var theirs = all.Where(i => i.BattingTeamId != batting).ToList();
        var target = CricketRules.ComputeTarget(rules, number, mine.Sum(i => i.TotalRuns), mine.Count,
            theirs.Sum(i => i.TotalRuns), theirs.Count(i => i.Status == InningsStatus.Completed), all.Count > 0 ? all[0].TotalRuns : 0);

        // Super Over: the second innings chases the first one's total; neither is a normal innings
        if (superOver) target = superInnings % 2 == 1 ? last!.TotalRuns + 1 : null;

        // If rain cut the first innings short, the chase is over the same reduced overs (the scorer then enters the revised target)
        int? carriedOvers = !superOver && !rules.IsTest && number == 2 && all[0].IsDls ? all[0].OversLimit : null;

        // Penalty runs awarded to this side before it batted are added now
        var pending = 0;
        if (!superOver) {
            if (batting == match.HomeTeamId) { pending = match.PendingPenaltyHome; match.PendingPenaltyHome = 0; }
            else { pending = match.PendingPenaltyAway; match.PendingPenaltyAway = 0; }
        }

        var innings = new Innings {
            MatchId = id, BattingTeamId = batting.Value, BowlingTeamId = bowling, InningsNumber = number,
            Status = InningsStatus.InProgress, IsFollowOn = followOn, Target = target,
            IsSuperOver = superOver, OversLimit = superOver ? 1 : carriedOvers, WicketLimit = superOver ? 2 : null, IsDls = !superOver && carriedOvers is not null,
            PenaltyRuns = pending, TotalRuns = pending, TotalExtras = pending,
            CurrentStrikerId = request.StrikerId, CurrentNonStrikerId = request.NonStrikerId, CurrentBowlerId = request.BowlerId,
        };
        _db.Innings.Add(innings);
        match.CurrentInningsId = innings.Id;
        if (superOver && tied) { match.ResultType = MatchResultType.None; match.ResultText = null; match.WinnerTeamId = null; match.ActualEnd = null; }
        match.Status = MatchStatus.Live;
        return await _committer.CommitAsync(match);
    }

    public async Task<Result<MatchStateDto>> EndInningsAsync(Guid id, EndInningsRequest request) {
        var load = await InningsWork.LoadAsync(_db, id);
        if (!load.Succeeded) return Result<MatchStateDto>.Fail(load.Error!);
        var w = load.Value!;
        if (request.Declared && !w.Rules.IsTest) return Fail_(ErrorKind.Validation, "Only Test innings can be declared.");
        w.RecomputeTotals();
        MatchCompletion.EndInnings(w, request.Declared);
        return await _committer.CommitAsync(w.Match);
    }

    public async Task<Result<MatchStateDto>> CompleteAsync(Guid id, CompleteMatchRequest request) {
        if (!Enum.TryParse<MatchResultType>(request.ResultType, true, out var type) || type == MatchResultType.None)
            return Fail_(ErrorKind.Validation, "Result type must be Win, Tie, Draw, NoResult or Abandoned.");
        var match = await Full().FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        var started = match.Status is MatchStatus.Live or MatchStatus.InningsBreak or MatchStatus.RainDelay or MatchStatus.Paused or MatchStatus.Completed;
        if (!started && type is not (MatchResultType.Abandoned or MatchResultType.NoResult))
            return Fail_(ErrorKind.Unprocessable, "The match has not started; it can only be abandoned.");
        if (type == MatchResultType.Win && request.WinnerTeamId is null)
            return Fail_(ErrorKind.Validation, "Pick the winning team.");
        if (request.WinnerTeamId is { } wt && wt != match.HomeTeamId && wt != match.AwayTeamId)
            return Fail_(ErrorKind.Validation, "The winner must be one of the two teams.");

        foreach (var i in match.Innings.Where(i => i.Status == InningsStatus.InProgress)) i.Status = InningsStatus.Completed;
        match.ResultType = type;
        match.WinnerTeamId = type == MatchResultType.Win ? request.WinnerTeamId : null;
        var winnerName = match.WinnerTeamId is { } wid ? (wid == match.HomeTeamId ? match.HomeTeam.Name : match.AwayTeam.Name) : null;
        match.ResultText = !string.IsNullOrWhiteSpace(request.ResultText) ? request.ResultText.Trim() : type switch {
            MatchResultType.Win => $"{winnerName} won",
            MatchResultType.Tie => "Match tied",
            MatchResultType.Draw => "Match drawn",
            MatchResultType.NoResult => "No result",
            _ => "Match abandoned",
        };
        match.Status = type == MatchResultType.Abandoned ? MatchStatus.Abandoned : MatchStatus.Completed;
        match.ActualEnd = DateTimeOffset.UtcNow;
        return await _committer.CommitAsync(match);
    }

    public async Task<Result<MatchStateDto>> SetWinProbabilityAsync(Guid id, WinProbabilityRequest request) {
        var bad = await _probValidator.FirstErrorAsync(request);
        if (bad is not null) return Fail_(ErrorKind.Validation, bad);
        var match = await _db.Matches.FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        match.WinProbHome = request.Home; match.WinProbDraw = request.Draw; match.WinProbAway = request.Away;
        return await _committer.CommitAsync(match);
    }

    public async Task<Result<MatchStateDto>> AdvanceSessionAsync(Guid id) {
        var match = await _db.Matches.Include(m => m.MatchRules).FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        var r = match.MatchRules;
        if (!r.IsTest) return Fail_(ErrorKind.Unprocessable, "Days and sessions only apply to Test matches.");
        if (match.Status is not (MatchStatus.Live or MatchStatus.InningsBreak or MatchStatus.RainDelay or MatchStatus.Paused))
            return Fail_(ErrorKind.Unprocessable, "The match is not in play.");
        if (match.CurrentSession < r.SessionsPerDay) match.CurrentSession++;
        else if (match.CurrentDay < r.Days) { match.CurrentDay++; match.CurrentSession = 1; match.OversLostToday = 0; }
        else return Fail_(ErrorKind.Unprocessable, "This is the last session of the last day.");
        return await _committer.CommitAsync(match);
    }

    public async Task<Result<MatchStateDto>> SetOversLostAsync(Guid id, OversLostRequest request) {
        var match = await _db.Matches.Include(m => m.MatchRules).FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        if (!match.MatchRules.IsTest) return Fail_(ErrorKind.Unprocessable, "Overs-lost only applies to Test matches.");
        if (request.Overs < 0 || request.Overs > match.MatchRules.OversPerDay) return Fail_(ErrorKind.Validation, "Overs lost must be between 0 and the day's overs.");
        match.OversLostToday = request.Overs;
        return await _committer.CommitAsync(match);
    }

    public async Task<Result<MatchStateDto>> PauseAsync(Guid id, bool rain) {
        var match = await _db.Matches.FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        if (match.Status is not (MatchStatus.Live or MatchStatus.InningsBreak)) return Fail_(ErrorKind.Unprocessable, "Only a live match can be paused.");
        match.Status = rain ? MatchStatus.RainDelay : MatchStatus.Paused;
        match.BreakKind = rain ? BreakKind.RainDelay : BreakKind.Other; match.BreakStartedAt = DateTimeOffset.UtcNow; match.BreakPlannedSeconds = 0;
        return await _committer.CommitAsync(match);
    }

    /// <summary>The usual length of each kind of break, in minutes (0 = no fixed length).</summary>
    public static int UsualMinutes(BreakKind k) => k switch {
        BreakKind.StrategicTimeout => 3, BreakKind.DrinksBreak => 5, BreakKind.InjuryBreak => 0, BreakKind.Lunch => 40, BreakKind.Tea => 20, _ => 0,
    };

    public async Task<Result<MatchStateDto>> StartBreakAsync(Guid id, BreakRequest request) {
        if (!Enum.TryParse<BreakKind>(request.Kind, true, out var kind)) return Fail_(ErrorKind.Validation, "Unknown kind of break.");
        if (request.Minutes is < 0 or > 600) return Fail_(ErrorKind.Validation, "The break length must be between 0 and 600 minutes.");
        var match = await _db.Matches.Include(m => m.MatchRules).FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        if (match.Status is not (MatchStatus.Live or MatchStatus.InningsBreak)) return Fail_(ErrorKind.Unprocessable, "Only a live match can be paused.");
        var test = match.MatchRules.IsTest;
        if (BreakKinds.TestOnly(kind) && !test) return Fail_(ErrorKind.Unprocessable, $"{BreakKinds.Label(kind)} is a Test-match break.");
        if (BreakKinds.LimitedOversOnly(kind) && test) return Fail_(ErrorKind.Unprocessable, $"{BreakKinds.Label(kind)} is not used in a Test match.");
        match.Status = kind == BreakKind.RainDelay ? MatchStatus.RainDelay : MatchStatus.Paused;
        match.BreakKind = kind; match.BreakStartedAt = DateTimeOffset.UtcNow;
        match.BreakPlannedSeconds = (request.Minutes ?? UsualMinutes(kind)) * 60;
        return await _committer.CommitAsync(match);
    }

    public async Task<Result<MatchStateDto>> ResumeAsync(Guid id) {
        var match = await _db.Matches.Include(m => m.Innings).FirstOrDefaultAsync(m => m.Id == id);
        if (match is null) return NotFound();
        if (match.Status is not (MatchStatus.RainDelay or MatchStatus.Paused)) return Fail_(ErrorKind.Unprocessable, "The match is not paused.");
        var latest = match.Innings.OrderBy(i => i.InningsNumber).LastOrDefault();
        match.Status = latest is { Status: InningsStatus.Completed } ? MatchStatus.InningsBreak : MatchStatus.Live;
        match.BreakKind = null; match.BreakStartedAt = null; match.BreakPlannedSeconds = 0;
        return await _committer.CommitAsync(match);
    }
}


