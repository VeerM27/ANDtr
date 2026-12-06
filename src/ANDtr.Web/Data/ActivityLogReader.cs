using ANDtr.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

// Reads the activity log for the Admin page (A5): filtered by user, review and dates, newest first,
// 20 at a time.
public sealed class ActivityLogReader(ApplicationDbContext db)
{
    internal const int PageSize = 20;

    public async Task<ActivityLogPage> GetPageAsync(ActivityLogFilter filter, TimeZoneInfo zone)
    {
        var query = db.ActivityLogs.AsNoTracking();

        if (!string.IsNullOrEmpty(filter.UserId))
        {
            query = query.Where(a => a.UserId == filter.UserId);
        }

        if (filter.ReviewId is { } reviewId)
        {
            query = query.Where(a => a.RiskReviewId == reviewId);
        }

        // The dates are days as the admin sees them, and times are stored in UTC.
        // To counts the whole day, so it's up to the start of the next one.
        if (filter.From is { } from)
        {
            var fromUtc = StartOfDayUtc(from, zone);
            query = query.Where(a => a.CreatedAt >= fromUtc);
        }

        // the very last date has no next day to stop at, so it's the same as no To at all
        if (filter.To is { } to && to < DateOnly.MaxValue)
        {
            var toUtc = StartOfDayUtc(to.AddDays(1), zone);
            query = query.Where(a => a.CreatedAt < toUtc);
        }

        // a page number off either end just shows the nearest real page
        var total = await query.CountAsync();
        var lastPage = Math.Max(1, (total + PageSize - 1) / PageSize);
        var page = Math.Clamp(filter.Page, 1, lastPage);

        var rows = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .Select(a => new
            {
                a.CreatedAt,
                Email = a.User!.Email ?? a.UserId,
                a.Action,
                a.Details,
                ReviewName = a.RiskReview == null ? null : a.RiskReview.Name,
            })
            .ToListAsync();

        // SQLite hands dates back without a kind, and we always store UTC
        return new ActivityLogPage(
            rows.Select(r => new ActivityLogRow(
                DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc), r.Email, Label(r.Action), r.Details, r.ReviewName)).ToList(),
            total,
            page);
    }

    // Everything for the two dropdowns. Fine while there are a handful of users and reviews.
    public async Task<ActivityLogFilterOptions> GetFilterOptionsAsync()
    {
        var users = await db.Users
            .AsNoTracking()
            .OrderBy(u => u.Email)
            .Select(u => new FilterOption(u.Id, u.Email ?? u.Id))
            .ToListAsync();

        var reviews = await db.RiskReviews
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => new FilterOption(r.Id.ToString(), r.Name))
            .ToListAsync();

        return new ActivityLogFilterOptions(users, reviews);
    }

    // the words on the page, from the wireframe
    internal static string Label(ActivityAction action) => action switch
    {
        ActivityAction.Shared => "Shared",
        ActivityAction.Viewed => "Viewed",
        ActivityAction.CommentedInternal => "Commented (internal)",
        ActivityAction.CommentedCustomerVisible => "Commented (customer can see)",
        ActivityAction.Reassigned => "Reassigned a review",
        ActivityAction.DatasetRefreshed => "Refreshed the dataset",
        ActivityAction.UserDeactivated => "Deactivated a user",
        ActivityAction.UserReactivated => "Reactivated a user",
        _ => "Other",
    };

    private static DateTime StartOfDayUtc(DateOnly day, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), zone);
}

// The filters straight from the query string. Anything left null isn't filtered on.
public sealed record ActivityLogFilter(string? UserId = null, int? ReviewId = null, DateOnly? From = null, DateOnly? To = null, int Page = 1);

// One line of the table. ReviewName is null when there was no review, or it's been deleted since.
public sealed record ActivityLogRow(DateTime When, string UserEmail, string Label, string? Details, string? ReviewName);

// One page of the log. Page is the one actually shown, after a page number off either end was moved back.
public sealed record ActivityLogPage(IReadOnlyList<ActivityLogRow> Rows, int Total, int Page)
{
    public int FirstShown => Rows.Count == 0 ? 0 : (Page - 1) * ActivityLogReader.PageSize + 1;

    public int LastShown => (Page - 1) * ActivityLogReader.PageSize + Rows.Count;

    public bool HasPrevious => Page > 1;

    public bool HasNext => Page * ActivityLogReader.PageSize < Total;
}

// one choice in a dropdown
public sealed record FilterOption(string Value, string Text);

// Everyone and every review, for the User and Review dropdowns.
public sealed record ActivityLogFilterOptions(IReadOnlyList<FilterOption> Users, IReadOnlyList<FilterOption> Reviews);
