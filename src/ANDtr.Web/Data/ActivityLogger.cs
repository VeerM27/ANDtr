using ANDtr.Web.Models;

namespace ANDtr.Web.Data;

// The one way to write to the activity log (A5), so every area records things the same way.
public sealed class ActivityLogger(ApplicationDbContext db)
{
    internal const int MaxDetailsLength = 500;

    // Adds the row without saving. For code that saves its own changes, so both go in one save.
    public void Add(string userId, ActivityAction action, int? riskReviewId = null, string? details = null)
    {
        db.ActivityLogs.Add(new ActivityLog
        {
            UserId = userId,
            Action = action,
            RiskReviewId = riskReviewId,
            Details = details is { Length: > MaxDetailsLength } ? details[..MaxDetailsLength] : details,
            CreatedAt = DateTime.UtcNow,
        });
    }

    // Adds and saves. Call it after your own SaveChangesAsync.
    public async Task LogAsync(string userId, ActivityAction action, int? riskReviewId = null, string? details = null)
    {
        Add(userId, action, riskReviewId, details);
        await db.SaveChangesAsync();
    }
}
