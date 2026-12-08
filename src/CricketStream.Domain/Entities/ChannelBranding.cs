namespace CricketStream.Domain.Entities;

/// <summary>The YouTube channel's own logo and watermark text, used by every match's overlay. One row.</summary>
public class ChannelBranding {
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? LogoUrl { get; set; }
    public string? ChannelName { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
