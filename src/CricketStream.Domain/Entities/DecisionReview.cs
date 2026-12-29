using CricketStream.Domain.Common;
namespace CricketStream.Domain.Entities;
/// <summary>A decision review (DRS): taken by one side, checked step by step, then decided. A review is lost when the decision stands.</summary>
public class DecisionReview : BaseEntity {
    public Guid MatchId { get; set; }
    public Guid TeamId { get; set; }                  // the side that asked for the review
    public int InningsNumber { get; set; }
    public string Kind { get; set; } = "LBW";          // LBW, Caught behind, Run out, Stumping, Other
    public Guid? BatterId { get; set; }
    public string OverText { get; set; } = string.Empty;   // "18.3"
    public int Stage { get; set; }                     // index of the check being looked at now
    public bool IsDecided { get; set; }
    public string? FinalCall { get; set; }             // "Out" / "Not out"
    public string? Outcome { get; set; }               // "Overturned" / "Upheld" / "Umpire's call"
    public bool ReviewLost { get; set; }
    public Match Match { get; set; } = null!;
}
