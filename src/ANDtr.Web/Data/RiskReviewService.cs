using ANDtr.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

// What can happen when an employee tries to add a notice to a review.
public enum AddNoticeResult
{
    Added,
    AlreadyInReview,
    NotFound
}

// Creates an employee's risk reviews and adds notices to them (user story E3).
// Every method takes the owner's id, so an employee can only see or change their own reviews.
public class RiskReviewService(ApplicationDbContext db)
{
    // the employee's own reviews, newest first
    public async Task<List<RiskReview>> GetReviewsAsync(string ownerId)
    {
        return await db.RiskReviews
            .AsNoTracking()
            .Include(r => r.ReviewNotices)
            .Where(r => r.OwnerId == ownerId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync();
    }

    // one of the employee's reviews with its notices, who it's shared with and its comments (C3),
    // or null if it doesn't exist or isn't theirs
    public async Task<RiskReview?> GetReviewAsync(int reviewId, string ownerId)
    {
        return await db.RiskReviews
            .AsNoTracking()
            .Include(r => r.ReviewNotices)
                .ThenInclude(rn => rn.Notice)
            .Include(r => r.Organisation)
            .Include(r => r.Comments)
                .ThenInclude(c => c.Author)
            .FirstOrDefaultAsync(r => r.Id == reviewId && r.OwnerId == ownerId);
    }

    // acceptance criterion 1: a review has a name and belongs to the employee who made it
    public async Task<RiskReview> CreateAsync(string name, string ownerId)
    {
        var review = new RiskReview
        {
            Name = name.Trim(),
            OwnerId = ownerId,
            CreatedAt = DateTime.UtcNow
        };

        db.RiskReviews.Add(review);
        await db.SaveChangesAsync();
        return review;
    }

    // acceptance criteria 1 and 2: adds a notice to one of the employee's reviews, but never twice
    public async Task<AddNoticeResult> AddNoticeAsync(int reviewId, int noticeId, string ownerId)
    {
        var reviewIsTheirs = await db.RiskReviews.AnyAsync(r => r.Id == reviewId && r.OwnerId == ownerId);
        var noticeExists = await db.Notices.AnyAsync(n => n.Id == noticeId);

        if (!reviewIsTheirs || !noticeExists)
        {
            return AddNoticeResult.NotFound;
        }

        // the database also refuses duplicates (unique index), this check just lets us show a friendly message
        var alreadyInReview = await db.ReviewNotices.AnyAsync(rn => rn.RiskReviewId == reviewId && rn.NoticeId == noticeId);

        if (alreadyInReview)
        {
            return AddNoticeResult.AlreadyInReview;
        }

        db.ReviewNotices.Add(new ReviewNotice
        {
            RiskReviewId = reviewId,
            NoticeId = noticeId,
            AddedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return AddNoticeResult.Added;
    }

    // acceptance criterion 3: a recall is still open until it has a termination date
    public static bool IsOpenRecall(Notice notice) => notice.TerminationDate is null;
}
