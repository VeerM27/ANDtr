using System.Net;
using System.Text.RegularExpressions;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ANDtr.Tests;

public sealed partial class WebAppFactory : WebApplicationFactory<Program>
{
    private const string Password = "Test-Passw0rd!";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Task? _seeding;

    public WebAppFactory() => _connection.Open();

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();

    public async Task<HttpClient> CreateAnonymousClientAsync()
    {
        await EnsureSeededAsync();
        return CreateDefaultClient();
    }

    public async Task<HttpClient> CreateSignedInClientAsync(string role)
    {
        var client = await CreateAnonymousClientAsync();

        var loginPage = await client.GetAsync("/Identity/Account/Login");
        loginPage.EnsureSuccessStatusCode();
        var token = AntiforgeryToken().Match(await loginPage.Content.ReadAsStringAsync()).Groups[1].Value;

        var response = await client.PostAsync("/Identity/Account/Login", new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("Input.Email", $"{role.ToLowerInvariant()}@test.local"),
            new KeyValuePair<string, string>("Input.Password", Password),
            new KeyValuePair<string, string>("Input.RememberMe", "false"),
            new KeyValuePair<string, string>("__RequestVerificationToken", token),
        ]));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    public override async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<DbContextOptions>();
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        });
    }

    private HttpClient CreateDefaultClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
    });

    private async Task EnsureSeededAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _seeding ??= SeedAsync();
        }
        finally
        {
            _gate.Release();
        }

        await _seeding;
    }

    private async Task SeedAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.MigrateAsync();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var role in Roles.All)
        {
            await roleManager.CreateAsync(new IdentityRole(role));

            var email = $"{role.ToLowerInvariant()}@test.local";
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
            await userManager.CreateAsync(user, Password);
            await userManager.AddToRoleAsync(user, role);
        }
    }
}
