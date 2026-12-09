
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

// Creates an employee's risk reviews and adds notices to them.
public class RiskReviewService(ApplicationDbContext db)
{
    // Get the employee's own reviews.
    public async Task<List<RiskReview>> GetReviewsAsync(string ownerId)
    {
        return await db.RiskReviews
            .AsNoTracking()
            .Include(r => r.ReviewNotices)
            .Where(r => r.OwnerId == ownerId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync();
    }

    // Get a review with its notices and comments.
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

    // Create a new review.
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

    // Add a notice to an employee's review.
    public async Task<AddNoticeResult> AddNoticeAsync(
        int reviewId, int noticeId, string ownerId)
    {
        var reviewIsTheirs = await db.RiskReviews
            .AnyAsync(r => r.Id == reviewId && r.OwnerId == ownerId);

        var noticeExists = await db.Notices
            .AnyAsync(n => n.Id == noticeId);

        if (!reviewIsTheirs || !noticeExists)
        {
            return AddNoticeResult.NotFound;
        }

        var alreadyInReview = await db.ReviewNotices
            .AnyAsync(rn => rn.RiskReviewId == reviewId
                && rn.NoticeId == noticeId);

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

        // C4: Notify customers when a new notice is added.
        await NotifyReviewUpdateAsync(reviewId);

        await db.SaveChangesAsync();
        return AddNoticeResult.Added;
    }

    // E4: Add a comment to a notice in an employee's review.
    public async Task<bool> AddCommentAsync(
        int reviewId,
        int reviewNoticeId,
        string body,
        bool isInternal,
        string ownerId)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        var allowed = await db.ReviewNotices.AnyAsync(rn =>
            rn.Id == reviewNoticeId &&
            rn.RiskReviewId == reviewId &&
            rn.RiskReview != null &&
            rn.RiskReview.OwnerId == ownerId);

        if (!allowed)
        {
            return false;
        }

        db.Set<Comment>().Add(new Comment
        {
            RiskReviewId = reviewId,
            ReviewNoticeId = reviewNoticeId,
            AuthorId = ownerId,
            Body = body.Trim(),
            IsInternal = isInternal,
            CreatedAt = DateTime.UtcNow
        });

        // C4: Only notify customers about customer-visible comments.
        if (!isInternal)
        {
            await NotifyReviewUpdateAsync(reviewId);
        }

        await db.SaveChangesAsync();
        return true;
    }

    // C4: Notify customers when a shared review is updated.
    private async Task NotifyReviewUpdateAsync(int reviewId)
    {
        var review = await db.RiskReviews
            .FirstOrDefaultAsync(r => r.Id == reviewId);

        if (review is null ||
            review.OrganisationId == null ||
            review.SharedAt == null)
        {
            return;
        }

        var customerIds = await db.Users
            .Where(u => u.OrganisationId == review.OrganisationId
                && u.IsActive)
            .Select(u => u.Id)
            .ToListAsync();

        foreach (var customerId in customerIds)
        {
            db.Notifications.Add(new Notification
            {
                UserId = customerId,
                RiskReviewId = review.Id,
                Message = $"The review '{review.Name}' has been updated.",
                CreatedAt = DateTime.UtcNow,
                IsRead = false
            });
        }
    }

    // A recall is open until it has a termination date.
    public static bool IsOpenRecall(Notice notice)
        => notice.TerminationDate is null;
}
