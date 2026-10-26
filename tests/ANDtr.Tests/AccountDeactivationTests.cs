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

        var response = await LogInAsync(client, email, "Wrong-Passw0rd!");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Invalid login attempt.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Lockout_Get_ShowsDeactivatedMessage()
    {
        var client = await factory.CreateAnonymousClientAsync();

        var response = await client.GetAsync("/Identity/Account/Lockout");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("This account has been deactivated or locked, contact an admin.", await response.Content.ReadAsStringAsync());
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
