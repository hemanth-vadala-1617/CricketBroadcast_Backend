using CricketStream.Domain.Common;
namespace CricketStream.Domain.Entities;
/// <summary>A player replaced during a match: Impact player, concussion substitute, or a substitute fielder.</summary>
public class Substitution : BaseEntity {
    public Guid MatchId { get; set; }
    public Guid TeamId { get; set; }
    public string Kind { get; set; } = "Impact";       // Impact, Concussion, Fielder
    public Guid? OutPlayerId { get; set; }             // null for a substitute fielder
    public Guid InPlayerId { get; set; }
    public int InningsNumber { get; set; }
    public string OverText { get; set; } = string.Empty;
    public Match Match { get; set; } = null!;
}
