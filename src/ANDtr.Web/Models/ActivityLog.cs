namespace ANDtr.Web.Models;

// Audit trail of what people did. Kept even after the review it mentions is deleted.
public class ActivityLog
{
    public int Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public ActivityAction Action { get; set; }

    // the bit the action alone doesn't say, like which organisation or the refresh counts
    public string? Details { get; set; }

    public int? RiskReviewId { get; set; }

    public DateTime CreatedAt { get; set; }

    public ApplicationUser? User { get; set; }

    public RiskReview? RiskReview { get; set; }
}
