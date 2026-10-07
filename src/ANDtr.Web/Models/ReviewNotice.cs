namespace ANDtr.Web.Models;

// A notice picked out for a review. Unique per review, so it can't be added twice.
public class ReviewNotice
{
    public int Id { get; set; }

    public int RiskReviewId { get; set; }

    public int NoticeId { get; set; }

    public DateTime AddedAt { get; set; }

    public RiskReview? RiskReview { get; set; }

    public Notice? Notice { get; set; }

    public ICollection<Comment> Comments { get; set; } = [];
}
