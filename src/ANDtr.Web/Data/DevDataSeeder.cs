using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

/// <summary>
/// Development-only seeding: applies migrations, creates the application roles and
/// one test user per role. Test user credentials come from configuration
/// (dotnet user-secrets), never from code. Missing credentials are logged and skipped.
/// </summary>
public sealed class DevDataSeeder(
    ApplicationDbContext db,
    UserManager<IdentityUser> userManager,
    RoleManager<IdentityRole> roleManager,
    IConfiguration configuration,
    ILogger<DevDataSeeder> logger)
{
    public async Task SeedAsync()
    {
        await db.Database.MigrateAsync();

        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                LogIfFailed(await roleManager.CreateAsync(new IdentityRole(role)), $"create role '{role}'");
            }
        }

        await EnsureTestUserAsync(Roles.Employee);
        await EnsureTestUserAsync(Roles.Customer);
    }

    private async Task EnsureTestUserAsync(string role)
    {
        var email = configuration[$"Seed:{role}:Email"];
        var password = configuration[$"Seed:{role}:Password"];

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "Skipping {Role} test user: set Seed:{Role}:Email and Seed:{Role}:Password with dotnet user-secrets (see SETUP.md).",
                role, role, role);
            return;
        }

        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            // RequireConfirmedAccount is on, so seeded users are pre-confirmed to allow login.
            user = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true };
            if (!LogIfFailed(await userManager.CreateAsync(user, password), $"create {role} test user"))
            {
                return;
            }
        }

        if (!await userManager.IsInRoleAsync(user, role))
        {
            LogIfFailed(await userManager.AddToRoleAsync(user, role), $"add test user to role '{role}'");
        }
    }

    private bool LogIfFailed(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            logger.LogWarning("Dev seeding could not {Action}: {Errors}", action,
                string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        return result.Succeeded;
    }
}
