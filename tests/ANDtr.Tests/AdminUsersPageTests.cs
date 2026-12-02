using System.Net;
using System.Text.RegularExpressions;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ANDtr.Tests;

// The admin's Users list through the real pipeline, there so the A3 buttons can be used: what each row
// shows, no Deactivate on your own row, and the message and new state after posting the row's own form.
public sealed partial class AdminUsersPageTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private const string Password = "Test-Passw0rd!";

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();

    [Fact]
    public async Task Index_ShowsEmailRoleOrganisationAndWhetherActive()
    {
        var organisationId = await AddOrganisationAsync("Northgate Clinics 9961");
        await NewUserAsync("cust-9961@test.local", Roles.Customer, organisationId);
        await NewUserAsync("emp-9961@test.local", Roles.Employee);
        await NewUserAsync("gone-9961@test.local", Roles.Employee, active: false);
        var admin = await factory.CreateSignedInClientAsync(Roles.Admin);

        var html = await GetListAsync(admin);

        Assert.Matches(">cust-9961@test.local</span> <span[^>]*class=\"badge-soft badge-soft-berry\">Customer</span> <span[^>]*>Active</span> <span[^>]*class=\"users-organisation\">Northgate Clinics 9961</span>", html);
        Assert.Matches(">emp-9961@test.local</span> <span[^>]*class=\"badge-soft badge-soft-neutral\">Employee</span> <span[^>]*>Active</span> </div>", html);
        Assert.Matches(">gone-9961@test.local</span> <span[^>]*>Employee</span> <span[^>]*>Deactivated</span>", html);
    }

    [Fact]
    public async Task Index_OwnRowHasNoDeactivate_OtherRowsPostToA3WithAToken()
    {
        var otherId = await NewUserAsync("other-9962@test.local", Roles.Employee);
        var admin = await factory.CreateSignedInClientAsync(Roles.Admin);
        var adminId = await IdOfAsync("admin@test.local");

        var html = await GetListAsync(admin);

        Assert.Matches(">admin@test.local</span> <span[^>]*>Admin</span> <span[^>]*>You</span>", html);
        Assert.DoesNotContain($"value=\"{adminId}\"", html);
        Assert.Matches($"<form[^>]* action=\"/Admin/Users/Deactivate\"[^>]*> <input[^>]* name=\"userId\" value=\"{otherId}\" />", html);
        Assert.Matches($"value=\"{otherId}\" /> <button[^>]*>Deactivate<span[^>]*> other-9962@test.local</span></button> <input name=\"__RequestVerificationToken\"", html);
    }

    [Fact]
    public async Task Deactivate_FromTheList_ComesBackWithTheMessage_AndTheRowSaysDeactivated()
    {
        var userId = await NewUserAsync("leaver-9963@test.local", Roles.Employee);
        var admin = await factory.CreateSignedInClientAsync(Roles.Admin);

        var response = await PostFromListAsync(admin, "Deactivate", userId);
        var html = await GetListAsync(admin);

        Assert.Equal("/Admin/Users", response.Headers.Location?.OriginalString);
        Assert.Contains("role=\"status\">leaver-9963@test.local has been deactivated and signed out.<", html);
        Assert.Matches(">leaver-9963@test.local</span> <span[^>]*>Employee</span> <span[^>]*>Deactivated</span>", html);
        Assert.Matches($"<form[^>]* action=\"/Admin/Users/Reactivate\"[^>]*> <input[^>]* name=\"userId\" value=\"{userId}\" />", html);
        Assert.False(await IsActiveAsync(userId));
    }

    [Fact]
    public async Task Reactivate_FromTheList_ComesBackWithTheMessage_AndTheRowSaysActive()
    {
        var userId = await NewUserAsync("back-9964@test.local", Roles.Employee, active: false);
        var admin = await factory.CreateSignedInClientAsync(Roles.Admin);

        await PostFromListAsync(admin, "Reactivate", userId);
        var html = await GetListAsync(admin);

        Assert.Contains("role=\"status\">back-9964@test.local can log in again.<", html);
        Assert.Matches(">back-9964@test.local</span> <span[^>]*>Employee</span> <span[^>]*>Active</span>", html);
        Assert.Matches($"<form[^>]* action=\"/Admin/Users/Deactivate\"[^>]*> <input[^>]* name=\"userId\" value=\"{userId}\" />", html);
        Assert.True(await IsActiveAsync(userId));
    }

    [Fact]
    public async Task Deactivate_OwnIdPostedByHand_ShowsTheErrorOnTheList_AndStaysActive()
    {
        var admin = await factory.CreateSignedInClientAsync(Roles.Admin);
        var adminId = await IdOfAsync("admin@test.local");

        await PostFromListAsync(admin, "Deactivate", adminId);
        var html = await GetListAsync(admin);

        Assert.Contains("role=\"alert\">You can&#x27;t deactivate your own account.<", html);
        Assert.Matches(">admin@test.local</span> <span[^>]*>Admin</span> <span[^>]*>You</span> <span[^>]*>Active</span>", html);
        Assert.True(await IsActiveAsync(adminId));
    }

    private static async Task<string> GetListAsync(HttpClient admin) =>
        Regex.Replace(await admin.GetStringAsync("/Admin/Users"), "\\s+", " ");

    // the token comes from the list page, the same as the row's own form
    private static async Task<HttpResponseMessage> PostFromListAsync(HttpClient admin, string action, string userId)
    {
        var token = AntiforgeryToken().Match(await admin.GetStringAsync("/Admin/Users")).Groups[1].Value;
        var response = await admin.PostAsync($"/Admin/Users/{action}", new FormUrlEncodedContent(
            [new("userId", userId), new("__RequestVerificationToken", token)]));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response;
    }

    private async Task<int> AddOrganisationAsync(string name)
    {
        await factory.CreateAnonymousClientAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var organisation = new CustomerOrganisation { Name = name };
        db.CustomerOrganisations.Add(organisation);
        await db.SaveChangesAsync();
        return organisation.Id;
    }

    private async Task<string> NewUserAsync(string email, string role, int? organisationId = null, bool active = true)
    {
        await factory.CreateAnonymousClientAsync();
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, OrganisationId = organisationId, IsActive = active };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        await users.AddToRoleAsync(user, role);
        return user.Id;
    }

    private async Task<string> IdOfAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    private async Task<bool> IsActiveAsync(string userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Users.Where(u => u.Id == userId).Select(u => u.IsActive).SingleAsync();
    }
}
