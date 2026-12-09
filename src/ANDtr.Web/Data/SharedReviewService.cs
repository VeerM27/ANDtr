
using ANDtr.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

public class SharedReviewService(ApplicationDbContext db)
{
    // Get customer organisations.
    public async Task<List<CustomerOrganisation>> GetOrganisationsAsync()
    {
        return await db.CustomerOrganisations
            .AsNoTracking()
            .OrderBy(o => o.Name)
            .ToListAsync();
    }

    // Share a review with a customer organisation.
    public async Task<bool> ShareAsync(
        int reviewId, int organisationId, string ownerId)
    {
        var review = await db.RiskReviews
            .FirstOrDefaultAsync(r =>
                r.Id == reviewId && r.OwnerId == ownerId);

        var organisationExists = await db.CustomerOrganisations
            .AnyAsync(o => o.Id == organisationId);

        if (review is null || !organisationExists)
        {
            return false;
        }

        review.OrganisationId = organisationId;
        review.SharedAt = DateTime.UtcNow;

        // C4: Notify customers when a review is shared.
        var customerIds = await db.Users
            .Where(u => u.OrganisationId == organisationId
                && u.IsActive)
            .Select(u => u.Id)
            .ToListAsync();

        foreach (var customerId in customerIds)
        {
            db.Notifications.Add(new Notification
            {
                UserId = customerId,
                RiskReviewId = review.Id,
                Message = $"A new review '{review.Name}' has been shared with you.",
                CreatedAt = DateTime.UtcNow,
                IsRead = false
            });
        }

        await db.SaveChangesAsync();
        return true;
    }

    // Get the logged-in customer's organisation.
    public async Task<int?> GetOrganisationIdAsync(string userId)
    {
        return await db.Users
            .Where(u => u.Id == userId)
            .Select(u => u.OrganisationId)
            .FirstOrDefaultAsync();
    }

    // Get shared reviews, newest first.
    public async Task<List<RiskReview>> GetSharedReviewsAsync(
        int organisationId)
    {
        return await db.RiskReviews
            .AsNoTracking()
            .Include(r => r.ReviewNotices)
            .Where(r => r.OrganisationId == organisationId
                && r.SharedAt != null)
            .OrderByDescending(r => r.SharedAt)
            .ToListAsync();
    }

    // Get a shared review without exposing internal comments.
    public async Task<RiskReview?> GetSharedReviewAsync(
        int reviewId, int organisationId)
    {
        return await db.RiskReviews
            .AsNoTracking()
            .Include(r => r.ReviewNotices)
                .ThenInclude(rn => rn.Notice)
            .Include(r => r.Owner)
            .Include(r => r.Comments.Where(c => !c.IsInternal))
                .ThenInclude(c => c.Author)
            .FirstOrDefaultAsync(r =>
                r.Id == reviewId
                && r.OrganisationId == organisationId
                && r.SharedAt != null);
    }

    // C3: Add a customer comment.
    public async Task<bool> AddCustomerCommentAsync(
        int reviewId,
        int? reviewNoticeId,
        string body,
        string customerId,
        int organisationId)
    {
        var isShared = await db.RiskReviews.AnyAsync(r =>
            r.Id == reviewId
            && r.OrganisationId == organisationId
            && r.SharedAt != null);

        if (!isShared || string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        if (reviewNoticeId is not null
            && !await db.ReviewNotices.AnyAsync(rn =>
                rn.Id == reviewNoticeId
                && rn.RiskReviewId == reviewId))
        {
            return false;
        }

        db.Comments.Add(new Comment
        {
            RiskReviewId = reviewId,
            ReviewNoticeId = reviewNoticeId,
            AuthorId = customerId,
            Body = body.Trim(),
            IsInternal = false,
            CreatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();
        return true;
    }

    // C3 and C4: Employee reply and customer notification.
    public async Task<bool> AddEmployeeReplyAsync(
        int reviewId, string body, string ownerId)
    {
        var review = await db.RiskReviews
            .FirstOrDefaultAsync(r =>
                r.Id == reviewId && r.OwnerId == ownerId);

        if (review is null || string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        db.Comments.Add(new Comment
        {
            RiskReviewId = reviewId,
            AuthorId = ownerId,
            Body = body.Trim(),
            IsInternal = false,
            CreatedAt = DateTime.UtcNow
        });

        // C4: Notify customers when an employee replies.
        if (review.OrganisationId != null
            && review.SharedAt != null)
        {
            var customerIds = await db.Users
                .Where(u =>
                    u.OrganisationId == review.OrganisationId
                    && u.IsActive)
                .Select(u => u.Id)
                .ToListAsync();

            foreach (var customerId in customerIds)
            {
                db.Notifications.Add(new Notification
                {
                    UserId = customerId,
                    RiskReviewId = review.Id,
                    Message = $"An employee has replied to the review '{review.Name}'.",
                    CreatedAt = DateTime.UtcNow,
                    IsRead = false
                });
            }
        }

        await db.SaveChangesAsync();
        return true;
    }

    // C3: Identify reviews with unanswered customer questions.
    public async Task<HashSet<int>> GetReviewIdsWithUnansweredQuestionsAsync(
        string ownerId)
    {
        var comments = await db.Comments
            .Where(c =>
                !c.IsInternal
                && c.RiskReview!.OwnerId == ownerId)
            .Select(c => new
            {
                c.Id,
                c.RiskReviewId,
                c.CreatedAt,
                FromCustomer = c.Author!.OrganisationId != null
            })
            .ToListAsync();

        return comments
            .GroupBy(c => c.RiskReviewId)
            .Where(g => g.OrderBy(c => c.CreatedAt)
                .ThenBy(c => c.Id)
                .Last().FromCustomer)
            .Select(g => g.Key)
            .ToHashSet();
    }
}
