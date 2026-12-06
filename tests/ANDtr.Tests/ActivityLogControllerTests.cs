using ANDtr.Web.Areas.Admin.Controllers;
using ANDtr.Web.Areas.Admin.Models;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Tests;

// The Activity log page: the filters reach the reader, and a backwards date range is caught first.
public sealed class ActivityLogControllerTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public ActivityLogControllerTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task Index_FromAfterTo_ShowsErrorAndNoRows()
    {
        await SeedAsync();

        var result = await NewController().Index(null, null, new DateOnly(2026, 10, 20), new DateOnly(2026, 10, 10));

        var model = ModelOf(result);
        Assert.Equal("The From date is after the To date.", model.Error);
        Assert.Empty(model.Page.Rows);
        Assert.Equal(2, model.Options.Users.Count);
    }

    [Fact]
    public async Task Index_PassesFiltersThrough()
    {
        await SeedAsync();

        var result = await NewController().Index("customer-1", null, null, null, page: 1);

        var model = ModelOf(result);
        Assert.Null(model.Error);
        Assert.Equal("customer-1", model.Filter.UserId);
        Assert.True(model.IsFiltered);
        Assert.Equal("customer@test.local", Assert.Single(model.Page.Rows).UserEmail);
    }

    [Fact]
    public async Task Index_NoFilters_ShowsEverything()
    {
        await SeedAsync();

        var model = ModelOf(await NewController().Index(null, null, null, null));

        Assert.False(model.IsFiltered);
        Assert.Equal(2, model.Page.Total);
    }

    // the first and last dates a date box can send, the log rows are from today
    [Theory]
    [InlineData(null, "9999-12-31", 2)]
    [InlineData("0001-01-01", null, 2)]
    [InlineData(null, "0001-01-01", 0)]
    public async Task Index_DateAtEitherEndOfTheCalendar_ShowsTheLogNotAnError(string? from, string? to, int expectedRows)
    {
        await SeedAsync();

        var result = await NewController().Index(null, null, ParseDate(from), ParseDate(to));

        var model = ModelOf(result);
        Assert.Null(model.Error);
        Assert.Equal(expectedRows, model.Page.Rows.Count);
    }

    private static DateOnly? ParseDate(string? date) => date is null ? null : DateOnly.Parse(date);

    // two users with one log row each
    private async Task SeedAsync()
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync();
        db.Users.Add(new ApplicationUser { Id = "admin-1", UserName = "admin@test.local", Email = "admin@test.local" });
        db.Users.Add(new ApplicationUser { Id = "customer-1", UserName = "customer@test.local", Email = "customer@test.local" });
        await db.SaveChangesAsync();

        var activity = new ActivityLogger(db);
        await activity.LogAsync("admin-1", ActivityAction.DatasetRefreshed, details: "From a.xlsx");
        await activity.LogAsync("customer-1", ActivityAction.Viewed);
    }

    private static ActivityLogPageModel ModelOf(IActionResult result) =>
        Assert.IsType<ActivityLogPageModel>(Assert.IsType<ViewResult>(result).Model);

    private ActivityLogController NewController() => new(new ActivityLogReader(NewContext()));

    private ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);
}
