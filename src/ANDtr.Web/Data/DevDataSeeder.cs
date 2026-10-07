using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

// Sets up a usable local database: roles, one test user per role, a test organisation and the dataset.
// Program.cs only calls this in development.
public sealed class DevDataSeeder(
    ApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager,
    NoticeImporter noticeImporter,
    IConfiguration configuration,
    ILogger<DevDataSeeder> logger)
{
    private const string TestOrganisationName = "Test Customer Organisation";

    public async Task SeedAsync()
    {
        // creates app.db on a fresh clone, so nobody has to run dotnet ef first
        await db.Database.MigrateAsync();

        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                LogIfFailed(await roleManager.CreateAsync(new IdentityRole(role)), $"create role '{role}'");
            }
        }

        // the customer needs an organisation to belong to before they can be created
        var organisation = await EnsureTestOrganisationAsync();

        await EnsureTestUserAsync(Roles.Employee, null);
        await EnsureTestUserAsync(Roles.Customer, organisation.Id);
        await EnsureTestUserAsync(Roles.Admin, null);

        await noticeImporter.ImportAsync();
    }

    private async Task<CustomerOrganisation> EnsureTestOrganisationAsync()
    {
        var organisation = await db.CustomerOrganisations.FirstOrDefaultAsync(o => o.Name == TestOrganisationName);
        if (organisation is null)
        {
            organisation = new CustomerOrganisation { Name = TestOrganisationName };
            db.CustomerOrganisations.Add(organisation);
            await db.SaveChangesAsync();
        }

        return organisation;
    }

    private async Task EnsureTestUserAsync(string role, int? organisationId)
    {
        var email = configuration[$"Seed:{role}:Email"];
        var password = configuration[$"Seed:{role}:Password"];

        // skip the user if their email or password is missing, never fail startup over seeding
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "Skipping {Role} test user: Seed:{Role}:Email and Seed:{Role}:Password are missing from appsettings.Development.json (see SETUP.md).",
                role, role, role);
            return;
        }

        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                // RequireConfirmedAccount is on, so without this the test logins can't sign in
                EmailConfirmed = true,
                OrganisationId = organisationId,
            };

            if (!LogIfFailed(await userManager.CreateAsync(user, password), $"create {role} test user"))
            {
                return;
            }
        }
        else if (user.OrganisationId != organisationId)
        {
            // keep an existing user in step if the seeded organisation changed
            user.OrganisationId = organisationId;
            LogIfFailed(await userManager.UpdateAsync(user), $"assign {role} test user to its organisation");
        }

        if (!await userManager.IsInRoleAsync(user, role))
        {
            LogIfFailed(await userManager.AddToRoleAsync(user, role), $"add test user to role '{role}'");
        }
    }

    // warn and carry on, so a seeding problem doesn't stop the app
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
