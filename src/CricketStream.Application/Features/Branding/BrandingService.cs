using CricketStream.Application.Common;
using CricketStream.Application.Features.Matches;
using CricketStream.Application.Interfaces;
using CricketStream.Contracts.Graphics;
using CricketStream.Domain.Entities;
using CricketStream.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CricketStream.Application.Features.Branding;

public interface IBrandingService {
    Task<ChannelBrandingDto> GetAsync();
    Task<Result<ChannelBrandingDto>> SetAsync(ChannelBrandingDto request);
}

public class BrandingService : IBrandingService {
    private readonly ICricketDbContext _db;
    private readonly MatchCommitter _committer;
    public BrandingService(ICricketDbContext db, MatchCommitter committer) { _db = db; _committer = committer; }

    public async Task<ChannelBrandingDto> GetAsync() {
        var row = await _db.ChannelBrandings.AsNoTracking().FirstOrDefaultAsync();
        return new ChannelBrandingDto { LogoUrl = row?.LogoUrl, ChannelName = row?.ChannelName };
    }

    public async Task<Result<ChannelBrandingDto>> SetAsync(ChannelBrandingDto request) {
        var logo = string.IsNullOrWhiteSpace(request.LogoUrl) ? null : request.LogoUrl.Trim();
        var name = string.IsNullOrWhiteSpace(request.ChannelName) ? null : request.ChannelName.Trim();
        if (logo is not null && !logo.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase) && !logo.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !logo.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return Result<ChannelBrandingDto>.Fail(Fail.Validation("The logo must be an uploaded image or an http(s) address."));
        if (name is { Length: > 40 }) return Result<ChannelBrandingDto>.Fail(Fail.Validation("Keep the watermark text to 40 characters."));

        var row = await _db.ChannelBrandings.FirstOrDefaultAsync();
        if (row is null) { row = new ChannelBranding(); _db.ChannelBrandings.Add(row); }
        row.LogoUrl = logo; row.ChannelName = name; row.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();

        // overlays only take a newer version, so every match still to be played or in play gets one and is re-sent
        var open = await _db.Matches.Where(m => m.Status != MatchStatus.Completed).ToListAsync();
        foreach (var match in open) await _committer.CommitAsync(match);
        return Result<ChannelBrandingDto>.Ok(new ChannelBrandingDto { LogoUrl = logo, ChannelName = name });
    }
}
