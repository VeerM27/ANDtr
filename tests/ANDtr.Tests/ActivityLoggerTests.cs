using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Tests;

// Writing to the activity log: when the row is saved, what goes in it, and how it's stored.
public sealed class ActivityLoggerTests : IDisposable
{
    private const string UserId = "user-1";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public ActivityLoggerTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task Add_DoesNotSaveUntilCallerSaves()
    {
        await using var db = await NewDatabaseAsync();

        new ActivityLogger(db).Add(UserId, ActivityAction.DatasetRefreshed, details: "From a.xlsx");

        Assert.Equal(0, await NewContext().ActivityLogs.CountAsync());
        await db.SaveChangesAsync();
        Assert.Equal(1, await NewContext().ActivityLogs.CountAsync());
    }

    [Fact]
    public async Task LogAsync_SavesRowWithUtcTime()
    {
        await using var db = await NewDatabaseAsync();
        var before = DateTime.UtcNow.AddSeconds(-1);

        await new ActivityLogger(db).LogAsync(UserId, ActivityAction.Viewed, details: "Acme Hospitals");

        var log = await NewContext().ActivityLogs.SingleAsync();
        Assert.Equal(ActivityAction.Viewed, log.Action);
        Assert.Equal("Acme Hospitals", log.Details);
        Assert.Equal(UserId, log.UserId);
        Assert.Null(log.RiskReviewId);
        Assert.InRange(log.CreatedAt, before, DateTime.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task LogAsync_LongDetails_CutTo500()
    {
        await using var db = await NewDatabaseAsync();

        await new ActivityLogger(db).LogAsync(UserId, ActivityAction.Shared, details: new string('x', 800));

        Assert.Equal(500, (await NewContext().ActivityLogs.SingleAsync()).Details?.Length);
    }

    [Fact]
    public async Task Action_IsStoredAsItsName()
    {
        // so the column still makes sense when you open app.db
        await using var db = await NewDatabaseAsync();
        await new ActivityLogger(db).LogAsync(UserId, ActivityAction.CommentedCustomerVisible);

        await using var command = _connection.CreateCommand();
        command.CommandText = "SELECT Action FROM ActivityLogs";

        Assert.Equal("CommentedCustomerVisible", await command.ExecuteScalarAsync());
    }

    private async Task<ApplicationDbContext> NewDatabaseAsync()
    {
        var db = NewContext();
        await db.Database.MigrateAsync();

        // ActivityLog.UserId has to point at a real user
        db.Users.Add(new ApplicationUser { Id = UserId, UserName = "user@test.local", Email = "user@test.local" });
        await db.SaveChangesAsync();
        return db;
    }

    private ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);
}
