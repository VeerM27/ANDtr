using System.Net;
using System.Text.RegularExpressions;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ANDtr.Tests;

// Identity's Manage pages: everything but Change password sends you to Change password, so nobody
// can delete their own account, change their email or turn on two-factor, and Change password still
// works end to end.
public sealed partial class ManagePagesTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private const string ManagePath = "/Identity/Account/Manage";
    private const string ChangePasswordPath = ManagePath + "/ChangePassword";
    private const string Password = "Test-Passw0rd!";

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();

    [Theory]
    [InlineData("/Index")]
    [InlineData("")]
    [InlineData("/Email")]
    [InlineData("/SetPassword")]
    [InlineData("/ExternalLogins")]
    [InlineData("/ExternalLogins?handler=LinkLoginCallback")]
    [InlineData("/PersonalData")]
    [InlineData("/DownloadPersonalData")]
    [InlineData("/DeletePersonalData")]
    [InlineData("/TwoFactorAuthentication")]
    [InlineData("/EnableAuthenticator")]
    [InlineData("/Disable2fa")]
    [InlineData("/ResetAuthenticator")]
    [InlineData("/GenerateRecoveryCodes")]
    [InlineData("/ShowRecoveryCodes")]
    public async Task Get_RemovedManagePage_RedirectsToChangePassword(string page)
    {
        var client = await factory.CreateSignedInClientAsync(Roles.Employee);

        var response = await client.GetAsync(ManagePath + page);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ChangePasswordPath, response.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData(ChangePasswordPath)]
    [InlineData(ManagePath + "/DeletePersonalData")]
    public async Task Get_ManagePage_SignedOut_GoesToLogIn(string path)
    {
        var client = await factory.CreateAnonymousClientAsync();

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Identity/Account/Login", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Post_DeletePersonalData_FreshCustomer_StillExistsWithTheirRole()
    {
        // a brand new customer with no comments, views or log rows, so nothing would hold a delete back
        var email = $"fresh-{Guid.NewGuid():N}@test.local";
        var client = await NewCustomerAsync(email);

        var response = await PostAsync(client, ManagePath + "/DeletePersonalData", ("Input.Password", Password));

        // the account first, so a red here means it was really deleted
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.True(await users.IsInRoleAsync(user, Roles.Customer));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ChangePasswordPath, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Post_ChangeEmail_RedirectsAndChangesNothing()
    {
        var email = $"email-{Guid.NewGuid():N}@test.local";
        var client = await NewCustomerAsync(email);

        var response = await PostAsync(client, ManagePath + "/Email?handler=ChangeEmail", ("Input.NewEmail", "someone.else@test.local"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ChangePasswordPath, response.Headers.Location?.OriginalString);
        var user = await UserAsync(email);
        Assert.Equal(email, user.Email);
        Assert.Equal(email, user.UserName);
    }

    [Fact]
    public async Task EnableAuthenticator_GetAndPost_SaveNoKey_AndYouStaySignedIn()
    {
        var email = $"twofa-{Guid.NewGuid():N}@test.local";
        var client = await NewCustomerAsync(email);
        var stampBefore = (await UserAsync(email)).SecurityStamp;

        // Identity's version saved a key and a new stamp just on opening the page, so check right
        // after the GET
        var get = await client.GetAsync(ManagePath + "/EnableAuthenticator");
        await AssertNoKeyAndSameStampAsync(email, stampBefore);

        var post = await PostAsync(client, ManagePath + "/EnableAuthenticator", ("Input.Code", "123456"));
        await AssertNoKeyAndSameStampAsync(email, stampBefore);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/SharedReviews")).StatusCode);
        Assert.Equal(ChangePasswordPath, get.Headers.Location?.OriginalString);
        Assert.Equal(ChangePasswordPath, post.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task ChangePassword_NewOneLogsIn_OldOneDoesnt()
    {
        var email = $"change-{Guid.NewGuid():N}@test.local";
        var client = await NewCustomerAsync(email);

        var response = await PostAsync(client, ChangePasswordPath,
            ("Input.OldPassword", Password), ("Input.NewPassword", "Changed-Passw0rd!"), ("Input.ConfirmPassword", "Changed-Passw0rd!"));
        var page = await (await client.GetAsync(ChangePasswordPath)).Content.ReadAsStringAsync();

        Assert.Equal(ChangePasswordPath, response.Headers.Location?.OriginalString);
        Assert.Contains("role=\"status\">Your password has been changed.</p>", page);
        var withNew = await LogInAsync(await factory.CreateAnonymousClientAsync(), email, "Changed-Passw0rd!");
        Assert.Equal(HttpStatusCode.Redirect, withNew.StatusCode);
        var withOld = await LogInAsync(await factory.CreateAnonymousClientAsync(), email, Password);
        Assert.Equal(HttpStatusCode.OK, withOld.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_ShowsTheErrorAndChangesNothing()
    {
        var email = $"wrong-{Guid.NewGuid():N}@test.local";
        var client = await NewCustomerAsync(email);
        var hashBefore = (await UserAsync(email)).PasswordHash;

        var response = await PostAsync(client, ChangePasswordPath,
            ("Input.OldPassword", "Not-The-Passw0rd!"), ("Input.NewPassword", "Changed-Passw0rd!"), ("Input.ConfirmPassword", "Changed-Passw0rd!"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("role=\"alert\">Incorrect password.</p>", await response.Content.ReadAsStringAsync());
        Assert.Equal(hashBefore, (await UserAsync(email)).PasswordHash);
    }

    [Fact]
    public async Task ChangePassword_IsOurPage_WithNoLinksToTheRemovedOnes()
    {
        var client = await factory.CreateSignedInClientAsync(Roles.Employee);

        var html = await (await client.GetAsync(ChangePasswordPath)).Content.ReadAsStringAsync();

        Assert.Contains("<h1 class=\"h3 mb-3\">Change password</h1>", html);
        Assert.Matches($"<a[^>]* href=\"{ChangePasswordPath}\"[^>]*>Signed in as employee@test.local</a>", html);
        Assert.DoesNotContain("Manage your account", html);
        Assert.DoesNotContain("Two-factor", html);
        Assert.DoesNotContain("Personal data", html);
        Assert.DoesNotContain(ManagePath + "/Email", html);
        Assert.DoesNotContain(ManagePath + "/Index", html);
    }

    // a customer with no comments, views or log rows, in an organisation of their own, already signed in
    private async Task<HttpClient> NewCustomerAsync(string email)
    {
        var client = await factory.CreateAnonymousClientAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var organisation = new CustomerOrganisation { Name = $"Org {email}" };
            db.CustomerOrganisations.Add(organisation);
            await db.SaveChangesAsync();

            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, OrganisationId = organisation.Id };
            Assert.True((await users.CreateAsync(user, Password)).Succeeded);
            await users.AddToRoleAsync(user, Roles.Customer);
        }

        Assert.Equal(HttpStatusCode.Redirect, (await LogInAsync(client, email, Password)).StatusCode);
        return client;
    }

    // the token comes from the Change password page, the only Manage form a user can open now
    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, params (string Key, string Value)[] fields)
    {
        var page = await client.GetAsync(ChangePasswordPath);
        var token = AntiforgeryToken().Match(await page.Content.ReadAsStringAsync()).Groups[1].Value;
        Assert.NotEmpty(token);

        return await client.PostAsync(path, new FormUrlEncodedContent(
            [.. fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value)), new("__RequestVerificationToken", token)]));
    }

    private static async Task<HttpResponseMessage> LogInAsync(HttpClient client, string email, string password)
    {
        var page = await client.GetAsync("/Identity/Account/Login");
        var token = AntiforgeryToken().Match(await page.Content.ReadAsStringAsync()).Groups[1].Value;

        return await client.PostAsync("/Identity/Account/Login", new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("Input.Email", email),
            new KeyValuePair<string, string>("Input.Password", password),
            new KeyValuePair<string, string>("Input.RememberMe", "false"),
            new KeyValuePair<string, string>("__RequestVerificationToken", token),
        ]));
    }

    private async Task AssertNoKeyAndSameStampAsync(string email, string? stampBefore)
    {
        var user = await UserAsync(email);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.UserTokens.AnyAsync(t => t.UserId == user.Id));
        Assert.Equal(stampBefore, user.SecurityStamp);
    }

    private async Task<ApplicationUser> UserAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
    }
}
