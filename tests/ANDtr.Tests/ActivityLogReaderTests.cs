using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Tests;

// Reading the activity log for the Admin page: order, the three filters, local-day dates and paging.
public sealed class ActivityLogReaderTests : IDisposable
{
    private const string Employee = "employee-1";
    private const string Customer = "customer-1";
    private const string Admin = "admin-1";

    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public ActivityLogReaderTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task GetPageAsync_NoFilter_NewestFirst()
    {
        var reviewId = await SeedAsync();
        await AddLogsAsync(
            Log(Employee, ActivityAction.Shared, Utc(2026, 10, 20, 9), reviewId, "Acme Hospitals"),
            Log(Admin, ActivityAction.DatasetRefreshed, Utc(2026, 10, 22, 9), null, "From a.xlsx: 1 added"),
            Log(Customer, ActivityAction.Viewed, Utc(2026, 10, 21, 9), reviewId));

        var page = await Reader().GetPageAsync(new ActivityLogFilter(), London);

        Assert.Equal(3, page.Total);
        Assert.Equal(
        [
            ("admin@test.local", "Refreshed the dataset", "From a.xlsx: 1 added", null),
            ("customer@test.local", "Viewed", null, "Pumps review"),
            ("employee@test.local", "Shared", "Acme Hospitals", "Pumps review"),
        ], page.Rows.Select(r => (r.UserEmail, r.Label, r.Details, r.ReviewName)));
        Assert.Equal(DateTimeKind.Utc, page.Rows[0].When.Kind);
    }

    [Fact]
    public async Task GetPageAsync_ByUser_OnlyTheirRows()
    {
        var reviewId = await SeedAsync();
        await AddLogsAsync(
            Log(Employee, ActivityAction.CommentedInternal, Utc(2026, 10, 20, 9), reviewId),
            Log(Customer, ActivityAction.CommentedCustomerVisible, Utc(2026, 10, 21, 9), reviewId));

        var page = await Reader().GetPageAsync(new ActivityLogFilter(UserId: Customer), London);

        var row = Assert.Single(page.Rows);
        Assert.Equal("customer@test.local", row.UserEmail);
    }

    [Fact]
    public async Task GetPageAsync_ByReview_HidesRowsWithNoReview()
    {
        var reviewId = await SeedAsync();
        await AddLogsAsync(
            Log(Employee, ActivityAction.Shared, Utc(2026, 10, 20, 9), reviewId),
            Log(Admin, ActivityAction.DatasetRefreshed, Utc(2026, 10, 21, 9), null));

        var page = await Reader().GetPageAsync(new ActivityLogFilter(ReviewId: reviewId), London);

        Assert.Equal("Shared", Assert.Single(page.Rows).Label);
    }

    [Fact]
    public async Task GetPageAsync_DateRange_IncludesTheWholeToDay()
    {
        // 15 Oct 2026 is BST, so the UK day runs from 23:00 UTC on the 14th to 23:00 UTC on the 15th
        await SeedAsync();
        await AddLogsAsync(
            Log(Admin, ActivityAction.Other, Utc(2026, 10, 14, 22, 59), null, "23:59 on the 14th"),
            Log(Admin, ActivityAction.Other, Utc(2026, 10, 14, 23, 30), null, "00:30 on the 15th"),
            Log(Admin, ActivityAction.Other, Utc(2026, 10, 15, 22, 59), null, "23:59 on the 15th"),
            Log(Admin, ActivityAction.Other, Utc(2026, 10, 15, 23, 0), null, "00:00 on the 16th"));

        var day = new DateOnly(2026, 10, 15);
        var page = await Reader().GetPageAsync(new ActivityLogFilter(From: day, To: day), London);

        Assert.Equal(["23:59 on the 15th", "00:30 on the 15th"], page.Rows.Select(r => r.Details));
    }

    [Fact]
    public async Task GetPageAsync_45Rows_ThirdPageHasFive()
    {
        await SeedAsync();
        await AddLogsAsync(Enumerable.Range(0, 45)
            .Select(i => Log(Admin, ActivityAction.Other, Utc(2026, 10, 1, 9).AddMinutes(i), null, $"row {i}"))
            .ToArray());

        var page = await Reader().GetPageAsync(new ActivityLogFilter(Page: 3), London);

        Assert.Equal(45, page.Total);
        Assert.Equal(5, page.Rows.Count);
        Assert.Equal((41, 45), (page.FirstShown, page.LastShown));
        Assert.True(page.HasPrevious);
        Assert.False(page.HasNext);
        Assert.Equal("row 4", page.Rows[0].Details);
    }

    [Theory]
    [InlineData(99, 3)]
    [InlineData(-1, 1)]
    [InlineData(0, 1)]
    public async Task GetPageAsync_PageTooHighOrLow_Clamped(int asked, int shown)
    {
        await SeedAsync();
        await AddLogsAsync(Enumerable.Range(0, 45)
            .Select(i => Log(Admin, ActivityAction.Other, Utc(2026, 10, 1, 9).AddMinutes(i), null))
            .ToArray());

        var page = await Reader().GetPageAsync(new ActivityLogFilter(Page: asked), London);

        Assert.Equal(shown, page.Page);
        Assert.NotEmpty(page.Rows);
    }

    [Fact]
    public async Task GetPageAsync_Empty_ShowsNothingOnPageOne()
    {
        await SeedAsync();

        var page = await Reader().GetPageAsync(new ActivityLogFilter(Page: 4), London);

        Assert.Equal((0, 1, 0), (page.Total, page.Page, page.FirstShown));
        Assert.False(page.HasNext);
    }

    [Fact]
    public async Task GetPageAsync_DeletedReview_RowKeptWithNoReview()
    {
        // the log outlives the review, but it no longer knows which review it was. A known limit for now
        var reviewId = await SeedAsync();
        await AddLogsAsync(Log(Employee, ActivityAction.Shared, Utc(2026, 10, 20, 9), reviewId));

        await NewContext().Database.ExecuteSqlRawAsync("DELETE FROM RiskReviews");
        var page = await Reader().GetPageAsync(new ActivityLogFilter(), London);

        Assert.Null(Assert.Single(page.Rows).ReviewName);
    }

    [Fact]
    public async Task GetFilterOptionsAsync_SortedUsersAndReviews()
    {
        await SeedAsync();

        var options = await Reader().GetFilterOptionsAsync();

        Assert.Equal(["admin@test.local", "customer@test.local", "employee@test.local"], options.Users.Select(u => u.Text));
        Assert.Equal(Admin, options.Users[0].Value);
        Assert.Equal(["Pumps review"], options.Reviews.Select(r => r.Text));
    }

    // three users and one review owned by the employee, returns the review's id
    private async Task<int> SeedAsync()
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync();

        foreach (var (id, email) in new[] { (Employee, "employee@test.local"), (Customer, "customer@test.local"), (Admin, "admin@test.local") })
        {
            db.Users.Add(new ApplicationUser { Id = id, UserName = email, Email = email });
        }

        var review = new RiskReview { Name = "Pumps review", OwnerId = Employee, CreatedAt = Utc(2026, 10, 1, 9) };
        db.RiskReviews.Add(review);
        await db.SaveChangesAsync();
        return review.Id;
    }

    private async Task AddLogsAsync(params ActivityLog[] logs)
    {
        await using var db = NewContext();
        db.ActivityLogs.AddRange(logs);
        await db.SaveChangesAsync();
    }

    private static ActivityLog Log(string userId, ActivityAction action, DateTime createdAt, int? reviewId, string? details = null) =>
        new() { UserId = userId, Action = action, CreatedAt = createdAt, RiskReviewId = reviewId, Details = details };

    private static DateTime Utc(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private ActivityLogReader Reader() => new(NewContext());

    private ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);
}
