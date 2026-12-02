using ANDtr.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

// Everything about a review once it is shared with a customer organisation (user story C3):
// sharing it, the customer's view of it, comments, and which reviews still need a reply.
public class SharedReviewService(ApplicationDbContext db)
{
    // the customer organisations an employee can share a review with
    public async Task<List<CustomerOrganisation>> GetOrganisationsAsync()
    {
        return await db.CustomerOrganisations
            .AsNoTracking()
            .OrderBy(o => o.Name)
            .ToListAsync();
    }

    // shares one of the employee's own reviews with a customer organisation
    public async Task<bool> ShareAsync(int reviewId, int organisationId, string ownerId)
    {
        var review = await db.RiskReviews.FirstOrDefaultAsync(r => r.Id == reviewId && r.OwnerId == ownerId);
        var organisationExists = await db.CustomerOrganisations.AnyAsync(o => o.Id == organisationId);

        if (review is null || !organisationExists)
        {
            return false;
        }

        review.OrganisationId = organisationId;
        review.SharedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return true;
    }

    // the logged-in customer's organisation (customers have one, employees don't)
    public async Task<int?> GetOrganisationIdAsync(string userId)
    {
        return await db.Users
            .Where(u => u.Id == userId)
            .Select(u => u.OrganisationId)
            .FirstOrDefaultAsync();
    }

    // the reviews shared with an organisation, newest first
    public async Task<List<RiskReview>> GetSharedReviewsAsync(int organisationId)
    {
        return await db.RiskReviews
            .AsNoTracking()
            .Include(r => r.ReviewNotices)
            .Where(r => r.OrganisationId == organisationId && r.SharedAt != null)
            .OrderByDescending(r => r.SharedAt)
            .ToListAsync();
    }

    // one shared review with its notices, who shared it and the comments a customer may see
    // (never internal ones), or null if it isn't shared with this organisation
    public async Task<RiskReview?> GetSharedReviewAsync(int reviewId, int organisationId)
    {
        return await db.RiskReviews
            .AsNoTracking()
            .Include(r => r.ReviewNotices)
                .ThenInclude(rn => rn.Notice)
            .Include(r => r.Owner)
            .Include(r => r.Comments.Where(c => !c.IsInternal))
                .ThenInclude(c => c.Author)
            .FirstOrDefaultAsync(r => r.Id == reviewId && r.OrganisationId == organisationId && r.SharedAt != null);
    }

    // C3 criterion 1: a customer comments on the whole review (no notice) or on one notice in it
    public async Task<bool> AddCustomerCommentAsync(int reviewId, int? reviewNoticeId, string body, string customerId, int organisationId)
    {
        var isShared = await db.RiskReviews.AnyAsync(r => r.Id == reviewId && r.OrganisationId == organisationId && r.SharedAt != null);

        if (!isShared || string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        // a comment on a notice must be about a notice in THIS review
        if (reviewNoticeId is not null
            && !await db.ReviewNotices.AnyAsync(rn => rn.Id == reviewNoticeId && rn.RiskReviewId == reviewId))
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

    // the employee's reply on their own review, visible to the customer
    public async Task<bool> AddEmployeeReplyAsync(int reviewId, string body, string ownerId)
    {
        var isTheirs = await db.RiskReviews.AnyAsync(r => r.Id == reviewId && r.OwnerId == ownerId);

        if (!isTheirs || string.IsNullOrWhiteSpace(body))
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
        await db.SaveChangesAsync();
        return true;
    }

    // C3 criterion 2: the employee's reviews whose newest visible comment is from a customer,
    // meaning nobody at the company has answered yet (customers belong to an organisation, employees don't)
    public async Task<HashSet<int>> GetReviewIdsWithUnansweredQuestionsAsync(string ownerId)
    {
        var comments = await db.Comments
            .Where(c => !c.IsInternal && c.RiskReview!.OwnerId == ownerId)
            .Select(c => new { c.Id, c.RiskReviewId, c.CreatedAt, FromCustomer = c.Author!.OrganisationId != null })
            .ToListAsync();

        return comments
            .GroupBy(c => c.RiskReviewId)
            .Where(g => g.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).Last().FromCustomer)
            .Select(g => g.Key)
            .ToHashSet();
    }
}
