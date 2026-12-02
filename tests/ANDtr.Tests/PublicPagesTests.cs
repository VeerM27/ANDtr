using System.Net;
using System.Text.RegularExpressions;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ANDtr.Tests;

// The signed-out pages: Register and the pages that need email are gone, and Log in still works.
public sealed partial class PublicPagesTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private const string LoginPath = "/Identity/Account/Login";

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();

    [Theory]
    [InlineData("/Identity/Account/Register")]
    [InlineData("/Identity/Account/RegisterConfirmation?email=someone@test.local")]
    [InlineData("/Identity/Account/ForgotPassword")]
    [InlineData("/Identity/Account/ForgotPasswordConfirmation")]
    [InlineData("/Identity/Account/ResetPassword?code=abc")]
    [InlineData("/Identity/Account/ResetPasswordConfirmation")]
    [InlineData("/Identity/Account/ResendEmailConfirmation")]
    [InlineData("/Identity/Account/ConfirmEmail?userId=x&code=y")]
    [InlineData("/Identity/Account/ExternalLogin")]
    [InlineData("/Identity/Account/ExternalLogin?handler=Callback")]
    public async Task Get_RemovedAccountPage_RedirectsToLogin(string path)
    {
        var client = await factory.CreateAnonymousClientAsync();

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(LoginPath, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Post_Register_WithToken_RedirectsToLoginAndCreatesNoUser()
    {
        // a real token, so the post gets past the antiforgery check and reaches the page
        var client = await factory.CreateAnonymousClientAsync();
        var token = await TokenFromLoginAsync(client);
        var email = $"{Guid.NewGuid():N}@test.local";

        var response = await client.PostAsync("/Identity/Account/Register", new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("Input.Email", email),
            new KeyValuePair<string, string>("Input.Password", "Test-Passw0rd!"),
            new KeyValuePair<string, string>("Input.ConfirmPassword", "Test-Passw0rd!"),
            new KeyValuePair<string, string>("__RequestVerificationToken", token),
        ]));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(LoginPath, response.Headers.Location?.OriginalString);

        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Null(await userManager.FindByEmailAsync(email));
    }

    [Fact]
    public async Task Get_Login_HasNoRegisterOrEmailLinks()
    {
        var client = await factory.CreateAnonymousClientAsync();

        var html = await (await client.GetAsync(LoginPath)).Content.ReadAsStringAsync();

        Assert.DoesNotContain("Register", html);
        Assert.DoesNotContain("ForgotPassword", html);
        Assert.DoesNotContain("ResendEmailConfirmation", html);
        Assert.DoesNotContain("ExternalLogin", html);
        Assert.DoesNotContain("another service", html);
        Assert.Contains("Contact your admin.", html);
    }

    [Fact]
    public async Task Get_Root_SignedOut_NavHasLogInAndNoRegister()
    {
        var client = await factory.CreateAnonymousClientAsync();

        var response = await client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"href=\"{LoginPath}\"", html);
        Assert.DoesNotContain("/Identity/Account/Register", html);
    }

    [Fact]
    public async Task Get_Login_NavHasNoLinkBackToItself()
    {
        var client = await factory.CreateAnonymousClientAsync();

        var response = await client.GetAsync(LoginPath);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain($"href=\"{LoginPath}\"", html);
        Assert.DoesNotContain("/Identity/Account/Register", html);
    }

    [Fact]
    public async Task Get_Login_SignedOut_HasNoMenuToggle()
    {
        // nothing in the menu there, so a toggle would open an empty menu on a phone
        var client = await factory.CreateAnonymousClientAsync();

        var html = await (await client.GetAsync(LoginPath)).Content.ReadAsStringAsync();

        Assert.DoesNotContain("navbar-toggler", html);
    }

    [Theory]
    [InlineData(null, "/")]
    [InlineData(null, "/Identity/Account/Lockout")]
    [InlineData(Roles.Employee, "/Search")]
    [InlineData(Roles.Customer, "/SharedReviews")]
    [InlineData(Roles.Admin, "/Admin/Users")]
    public async Task Get_PageWithMenuItems_HasMenuToggle(string? role, string path)
    {
        var client = role is null
            ? await factory.CreateAnonymousClientAsync()
            : await factory.CreateSignedInClientAsync(role);

        var html = await (await client.GetAsync(path)).Content.ReadAsStringAsync();

        Assert.Contains("navbar-toggler", html);
    }

    [Fact]
    public async Task Get_AnyPage_SignedIn_NavSaysSignedInAsAndLinksToChangePassword()
    {
        var client = await factory.CreateSignedInClientAsync(Roles.Employee);

        var html = await (await client.GetAsync("/Search")).Content.ReadAsStringAsync();

        Assert.Contains("Signed in as employee@test.local", html);
        Assert.Contains("href=\"/Identity/Account/Manage/ChangePassword\"", html);
        Assert.DoesNotContain("Hello", html);
    }

    [Theory]
    [InlineData(Roles.Employee, "/Search")]
    [InlineData(Roles.Customer, "/SharedReviews")]
    [InlineData(Roles.Admin, "/Admin/Users")]
    public async Task Login_DemoAccount_LandsOnTheirOwnPage(string role, string landingPage)
    {
        // the same three logins everyone uses, read from the committed file
        var (email, password) = DemoLogin(role);
        await EnsureUserAsync(email, password, role);
        var client = await factory.CreateAnonymousClientAsync();

        var login = await LogInAsync(client, email, password);
        var home = await client.GetAsync(login.Headers.Location);

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/", login.Headers.Location?.OriginalString);
        Assert.Equal(landingPage, home.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Get_Root_SignedInWithNoRole_SaysAskYourAdmin()
    {
        var email = $"{Guid.NewGuid():N}@test.local";
        await EnsureUserAsync(email, "Test-Passw0rd!", role: null);
        var client = await factory.CreateAnonymousClientAsync();
        await LogInAsync(client, email, "Test-Passw0rd!");

        var response = await client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("have a role yet", html);
        Assert.DoesNotContain($"href=\"{LoginPath}\"", html);
    }

    [Fact]
    public async Task Get_AccessDenied_ShowsOurMessage()
    {
        var client = await factory.CreateSignedInClientAsync(Roles.Customer);

        var response = await client.GetAsync("/Identity/Account/AccessDenied");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Your account can’t open this page.", html);
        Assert.DoesNotContain("text-danger", html);
    }

    private async Task EnsureUserAsync(string email, string password, string? role)
    {
        await factory.CreateAnonymousClientAsync();

        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (await userManager.FindByEmailAsync(email) is not null)
        {
            return;
        }

        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
        Assert.True((await userManager.CreateAsync(user, password)).Succeeded);
        if (role is not null)
        {
            await userManager.AddToRoleAsync(user, role);
        }
    }

    private static async Task<string> TokenFromLoginAsync(HttpClient client)
    {
        var loginPage = await client.GetAsync(LoginPath);
        return AntiforgeryToken().Match(await loginPage.Content.ReadAsStringAsync()).Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> LogInAsync(HttpClient client, string email, string password)
    {
        var token = await TokenFromLoginAsync(client);

        return await client.PostAsync(LoginPath, new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("Input.Email", email),
            new KeyValuePair<string, string>("Input.Password", password),
            new KeyValuePair<string, string>("Input.RememberMe", "false"),
            new KeyValuePair<string, string>("__RequestVerificationToken", token),
        ]));
    }

    private static (string Email, string Password) DemoLogin(string role)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ANDtr.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var settings = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(directory.FullName, "src", "ANDtr.Web", "appsettings.Development.json"), optional: false)
            .Build();

        var email = settings[$"Seed:{role}:Email"];
        var password = settings[$"Seed:{role}:Password"];
        Assert.False(string.IsNullOrWhiteSpace(email));
        Assert.False(string.IsNullOrWhiteSpace(password));
        return (email!, password!);
    }
}
