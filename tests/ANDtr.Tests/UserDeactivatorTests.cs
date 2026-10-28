using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ANDtr.Tests;

// The deactivate and reactivate rules on real Identity over in-memory SQLite: the flag, the new
// security stamp and the one ActivityLog row per change.
public sealed class UserDeactivatorTests : IDisposable
{
    private const string Password = "Test-Passw0rd!";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ServiceProvider _provider;

    public UserDeactivatorTests()
    {
        _connection.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        services.AddScoped<ActivityLogger>();
        services.AddScoped<UserDeactivator>();
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task DeactivateAsync_ActiveUser_SetsInactiveChangesStampAndLogsOneRow()
    {
        var (adminId, userId) = await AdminAndUserAsync();
        var stampBefore = (await UserAsync(userId)).SecurityStamp;

        var result = await RunAsync(d => d.DeactivateAsync(userId, adminId));

        Assert.True(result.Succeeded);
        Assert.Equal("user@test.local", result.Email);
        var user = await UserAsync(userId);
        Assert.False(user.IsActive);
        Assert.NotEqual(stampBefore, user.SecurityStamp);

        var log = Assert.Single(await LogsAsync());
        Assert.Equal(adminId, log.UserId);
        Assert.Equal(ActivityAction.UserDeactivated, log.Action);
        Assert.Equal("user@test.local", log.Details);
        Assert.Null(log.RiskReviewId);
    }

    [Fact]
    public async Task DeactivateAsync_OwnAccount_FailsAndChangesNothing()
    {
        var (adminId, _) = await AdminAndUserAsync();

        var result = await RunAsync(d => d.DeactivateAsync(adminId, adminId));

        Assert.Equal("You can't deactivate your own account.", result.Error);
        Assert.True((await UserAsync(adminId)).IsActive);
        Assert.Empty(await LogsAsync());
    }

    [Fact]
    public async Task DeactivateAsync_UnknownUser_Fails()
    {
        var (adminId, _) = await AdminAndUserAsync();

        var result = await RunAsync(d => d.DeactivateAsync("no-such-user", adminId));

        Assert.Equal("That user doesn't exist.", result.Error);
        Assert.Empty(await LogsAsync());
    }

    [Fact]
    public async Task DeactivateAsync_AlreadyInactive_FailsWithoutLogRow()
    {
        var (adminId, userId) = await AdminAndUserAsync();
        await RunAsync(d => d.DeactivateAsync(userId, adminId));

        var result = await RunAsync(d => d.DeactivateAsync(userId, adminId));

        Assert.Equal("user@test.local is already deactivated.", result.Error);
        Assert.Single(await LogsAsync());
    }

    [Fact]
    public async Task ReactivateAsync_InactiveUser_SetsActiveAndLogsOneRow()
    {
        var (adminId, userId) = await AdminAndUserAsync();
        await RunAsync(d => d.DeactivateAsync(userId, adminId));

        var result = await RunAsync(d => d.ReactivateAsync(userId, adminId));

        Assert.True(result.Succeeded);
        Assert.True((await UserAsync(userId)).IsActive);
        var logs = await LogsAsync();
        Assert.Equal(2, logs.Count);
        Assert.Equal(ActivityAction.UserReactivated, logs[1].Action);
        Assert.Equal("user@test.local", logs[1].Details);
    }

    // each call in its own scope, like a request would get
    private async Task<UserStatusResult> RunAsync(Func<UserDeactivator, Task<UserStatusResult>> action)
    {
        using var scope = _provider.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<UserDeactivator>());
    }

    private async Task<(string AdminId, string UserId)> AdminAndUserAsync()
    {
        using var scope = _provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = new ApplicationUser { UserName = "admin@test.local", Email = "admin@test.local" };
        var user = new ApplicationUser { UserName = "user@test.local", Email = "user@test.local" };
        Assert.True((await userManager.CreateAsync(admin, Password)).Succeeded);
        Assert.True((await userManager.CreateAsync(user, Password)).Succeeded);
        return (admin.Id, user.Id);
    }

    private async Task<ApplicationUser> UserAsync(string id)
    {
        using var scope = _provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.AsNoTracking().SingleAsync(u => u.Id == id);
    }

    private async Task<List<ActivityLog>> LogsAsync()
    {
        using var scope = _provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().ActivityLogs.AsNoTracking().OrderBy(a => a.Id).ToListAsync();
    }
}
