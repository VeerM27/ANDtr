using System.Net;
using System.Text.RegularExpressions;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ANDtr.Tests;

// A3 over the real login form and cookies: a deactivated user can't sign in, and one who is
// already signed in gets thrown out on their next request.
public sealed partial class AccountDeactivationTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private const string Password = "Test-Passw0rd!";
    private const string WrongPassword = "Wrong-Passw0rd!";

    private const string LockoutText =
        "This account has been deactivated, or locked for a few minutes after too many wrong passwords. "
        + "Try again later, or contact an admin if it keeps happening.";

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();

    [Fact]
    public async Task Login_DeactivatedUserRightPassword_RedirectsToLockout()
    {
        var email = await NewUserAsync(Roles.Employee);
        await SetActiveDirectlyAsync(email, false);
        var client = await factory.CreateAnonymousClientAsync();

        var response = await LogInAsync(client, email, Password);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Identity/Account/Lockout", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Login_DeactivatedUserWrongPassword_ShowsInvalidLoginAttempt()
    {
        // a wrong password shouldn't give away that the account exists and is deactivated
        var email = await NewUserAsync(Roles.Employee);
        await SetActiveDirectlyAsync(email, false);
        var client = await factory.CreateAnonymousClientAsync();

        var response = await LogInAsync(client, email, WrongPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Invalid login attempt.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Login_FiveWrongPasswords_FifthGoesToLockout()
    {
        var email = await NewUserAsync(Roles.Employee);
        var client = await factory.CreateAnonymousClientAsync();

        await AssertFourWrongThenLockedOnFifthAsync(client, email);

        // locked now, so even the right password doesn't get in
        var right = await LogInAsync(client, email, Password);
        Assert.Contains("/Identity/Account/Lockout", right.Headers.Location?.OriginalString);
        var search = await client.GetAsync("/Search");
        Assert.Contains("/Identity/Account/Login", search.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Login_DeactivatedUser_FiveWrongPasswords_FifthGoesToLockout()
    {
        // same try as an active account, or the timing would show which accounts are deactivated
        var email = await NewUserAsync(Roles.Employee);
        await SetActiveDirectlyAsync(email, false);
        var client = await factory.CreateAnonymousClientAsync();

        await AssertFourWrongThenLockedOnFifthAsync(client, email);

        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.True(await userManager.IsLockedOutAsync(user));
    }

    [Fact]
    public async Task Lockout_Get_ShowsDeactivatedMessage()
    {
        var client = await factory.CreateAnonymousClientAsync();

        var response = await client.GetAsync("/Identity/Account/Lockout");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(LockoutText, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SignedInUser_IsActiveSetFalseDirectly_IsSignedOutOnNextRequest()
    {
        // the security stamp doesn't change here, so this is the IsActive check on every request
        var email = await NewUserAsync(Roles.Employee);
        var client = await factory.CreateAnonymousClientAsync();
        await LogInAsync(client, email, Password);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Search")).StatusCode);

        await SetActiveDirectlyAsync(email, false);
        var response = await client.GetAsync("/Search");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Identity/Account/Login", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task SignedInUser_Deactivated_IsSignedOutOnNextRequest()
    {
        var email = await NewUserAsync(Roles.Employee);
        var client = await factory.CreateAnonymousClientAsync();
        await LogInAsync(client, email, Password);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Search")).StatusCode);

        await ChangeThroughServiceAsync(email, (d, userId, adminId) => d.DeactivateAsync(userId, adminId));
        var response = await client.GetAsync("/Search");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Identity/Account/Login", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Login_ReactivatedUser_Succeeds()
    {
        var email = await NewUserAsync(Roles.Employee);
        await ChangeThroughServiceAsync(email, (d, userId, adminId) => d.DeactivateAsync(userId, adminId));
        await ChangeThroughServiceAsync(email, (d, userId, adminId) => d.ReactivateAsync(userId, adminId));
        var client = await factory.CreateAnonymousClientAsync();

        var response = await LogInAsync(client, email, Password);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.DoesNotContain("Lockout", response.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Search")).StatusCode);
    }

    [Fact]
    public async Task Deactivate_PostAsAdmin_DeactivatesAndRedirectsToUsers()
    {
        var email = await NewUserAsync(Roles.Employee);
        var admin = await factory.CreateSignedInClientAsync(Roles.Admin);

        var response = await PostAsync(admin, "/Admin/Users/Deactivate", await IdOfAsync(email));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Admin/Users", response.Headers.Location?.OriginalString);
        Assert.False(await IsActiveAsync(email));
    }

    [Fact]
    public async Task Deactivate_PostOwnId_RedirectsWithErrorAndStaysActive()
    {
        var admin = await factory.CreateSignedInClientAsync(Roles.Admin);

        var response = await PostAsync(admin, "/Admin/Users/Deactivate", await IdOfAsync("admin@test.local"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(await IsActiveAsync("admin@test.local"));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/Admin/Users")).StatusCode);
    }

    [Fact]
    public async Task Deactivate_PostWithoutAntiforgeryToken_Returns400()
    {
        var email = await NewUserAsync(Roles.Employee);
        var admin = await factory.CreateSignedInClientAsync(Roles.Admin);

        var response = await admin.PostAsync("/Admin/Users/Deactivate", new FormUrlEncodedContent(
            [new KeyValuePair<string, string>("userId", await IdOfAsync(email))]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(await IsActiveAsync(email));
    }

    [Fact]
    public async Task Deactivate_PostAsEmployee_IsDenied()
    {
        var email = await NewUserAsync(Roles.Employee);
        var employee = await factory.CreateSignedInClientAsync(Roles.Employee);

        var response = await PostAsync(employee, "/Admin/Users/Deactivate", await IdOfAsync(email), tokenFrom: "/Search");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("AccessDenied", response.Headers.Location?.OriginalString);
        Assert.True(await IsActiveAsync(email));
    }

    [Fact]
    public async Task Reactivate_PostAsAdmin_Reactivates()
    {
        var email = await NewUserAsync(Roles.Employee);
        await SetActiveDirectlyAsync(email, false);
        var admin = await factory.CreateSignedInClientAsync(Roles.Admin);

        var response = await PostAsync(admin, "/Admin/Users/Reactivate", await IdOfAsync(email));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(await IsActiveAsync(email));
    }

    // A fresh user per test, so the shared role users in WebAppFactory stay active.
    private async Task<string> NewUserAsync(string role)
    {
        await factory.CreateAnonymousClientAsync();

        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
        Assert.True((await userManager.CreateAsync(user, Password)).Succeeded);
        await userManager.AddToRoleAsync(user, role);
        return email;
    }

    // the seeded admin does it, same as the Users page would
    private async Task ChangeThroughServiceAsync(string email, Func<UserDeactivator, string, string, Task<UserStatusResult>> change)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        var admin = await userManager.FindByEmailAsync("admin@test.local");
        Assert.NotNull(user);
        Assert.NotNull(admin);

        var result = await change(scope.ServiceProvider.GetRequiredService<UserDeactivator>(), user.Id, admin.Id);
        Assert.True(result.Succeeded, result.Error);
    }

    // straight into the table, the way someone poking at app.db would
    private async Task SetActiveDirectlyAsync(string email, bool active)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, active));
    }

    private async Task<string> IdOfAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    private async Task<bool> IsActiveAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Users.Where(u => u.Email == email).Select(u => u.IsActive).SingleAsync();
    }

    // the layout's logout form carries a token on every signed-in page, so any page will do
    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string userId, string tokenFrom = "/Admin/Users")
    {
        var page = await client.GetAsync(tokenFrom);
        var token = AntiforgeryToken().Match(await page.Content.ReadAsStringAsync()).Groups[1].Value;
        Assert.NotEmpty(token);

        return await client.PostAsync(path, new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("userId", userId),
            new KeyValuePair<string, string>("__RequestVerificationToken", token),
        ]));
    }

    // Identity's default is 5 wrong tries
    private static async Task AssertFourWrongThenLockedOnFifthAsync(HttpClient client, string email)
    {
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var wrong = await LogInAsync(client, email, WrongPassword);
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Invalid login attempt.", await wrong.Content.ReadAsStringAsync());
        }

        var fifth = await LogInAsync(client, email, WrongPassword);
        Assert.Equal(HttpStatusCode.Redirect, fifth.StatusCode);
        Assert.Contains("/Identity/Account/Lockout", fifth.Headers.Location?.OriginalString);
    }

    private static async Task<HttpResponseMessage> LogInAsync(HttpClient client, string email, string password)
    {
        var loginPage = await client.GetAsync("/Identity/Account/Login");
        var token = AntiforgeryToken().Match(await loginPage.Content.ReadAsStringAsync()).Groups[1].Value;

        return await client.PostAsync("/Identity/Account/Login", new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("Input.Email", email),
            new KeyValuePair<string, string>("Input.Password", password),
            new KeyValuePair<string, string>("Input.RememberMe", "false"),
            new KeyValuePair<string, string>("__RequestVerificationToken", token),
        ]));
    }
}
