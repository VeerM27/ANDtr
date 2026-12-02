using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ANDtr.Tests;

// The ActivityLogFixedActions migration turns old free-text rows into the fixed set, and back again.
public sealed class ActivityLogMigrationTests : IDisposable
{
    private const string BeforeFixedActions = "20261013105746_MakeWebAddressOptional";

    // what A4, A3 and someone typing by hand left in Action before the fixed set
    private static readonly string[] OldActions =
    [
        "Dataset refreshed from FDAdataset.xlsx: 0 added, 0 updated, 616 unchanged, 0 not in file",
        "User deactivated: employee@andtr.local",
        "User reactivated: employee@andtr.local",
        "Something someone typed by hand",
    ];

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public ActivityLogMigrationTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task ActivityLogFixedActions_OldFreeTextRows_AreConverted()
    {
        await using var db = NewContext();
        await MigrateToAsync(db, BeforeFixedActions);
        await InsertOldRowsAsync();

        await db.Database.MigrateAsync();

        var logs = await NewContext().ActivityLogs.OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(
        [
            (ActivityAction.DatasetRefreshed, "From FDAdataset.xlsx: 0 added, 0 updated, 616 unchanged, 0 not in file"),
            (ActivityAction.UserDeactivated, "employee@andtr.local"),
            (ActivityAction.UserReactivated, "employee@andtr.local"),
            (ActivityAction.Other, "Something someone typed by hand"),
        ], logs.Select(a => (a.Action, a.Details)));
    }

    [Fact]
    public async Task ActivityLogFixedActions_Down_PutsTheTextBack()
    {
        await using var db = NewContext();
        await MigrateToAsync(db, BeforeFixedActions);
        await InsertOldRowsAsync();
        await db.Database.MigrateAsync();

        await MigrateToAsync(db, BeforeFixedActions);

        Assert.Equal(OldActions, await ReadActionsAsync());
    }

    private static Task MigrateToAsync(ApplicationDbContext db, string migration) =>
        db.GetService<IMigrator>().MigrateAsync(migration);

    // straight SQL, because the model in the code is already past this point
    private async Task InsertOldRowsAsync()
    {
        await ExecuteAsync("""
            INSERT INTO AspNetUsers (Id, AccessFailedCount, EmailConfirmed, LockoutEnabled, PhoneNumberConfirmed, TwoFactorEnabled)
            VALUES ('admin-1', 0, 1, 0, 0, 0)
            """);

        foreach (var action in OldActions)
        {
            await using var command = _connection.CreateCommand();
            command.CommandText = "INSERT INTO ActivityLogs (UserId, Action, CreatedAt) VALUES ('admin-1', $action, '2026-10-25 20:42:00')";
            command.Parameters.AddWithValue("$action", action);
            await command.ExecuteNonQueryAsync();
        }
    }

    private async Task<List<string>> ReadActionsAsync()
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = "SELECT Action FROM ActivityLogs ORDER BY Id";
        await using var reader = await command.ExecuteReaderAsync();

        var actions = new List<string>();
        while (await reader.ReadAsync())
        {
            actions.Add(reader.GetString(0));
        }

        return actions;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);
}
