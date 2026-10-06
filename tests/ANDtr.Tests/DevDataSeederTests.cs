using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace ANDtr.Tests;

public sealed class DevDataSeederTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public DevDataSeederTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task SeedAsync_WithoutSecrets_CreatesRolesAndSkipsUsers()
    {
        await using var provider = BuildServices(new Dictionary<string, string?>());

        await SeedAsync(provider);

        using var scope = provider.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True(await roleManager.RoleExistsAsync(Roles.Employee));
        Assert.True(await roleManager.RoleExistsAsync(Roles.Customer));
        Assert.True(await roleManager.RoleExistsAsync(Roles.Admin));
        Assert.Empty(userManager.Users);
    }

    [Fact]
    public async Task SeedAsync_WithSecrets_CreatesConfirmedUserPerRole()
    {
        await using var provider = BuildServices(new Dictionary<string, string?>
        {
            ["Seed:Employee:Email"] = "employee@test.local",
            ["Seed:Employee:Password"] = "Test-Passw0rd!",
            ["Seed:Customer:Email"] = "customer@test.local",
            ["Seed:Customer:Password"] = "Test-Passw0rd!",
        });

        await SeedAsync(provider);

        using var scope = provider.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var employee = await userManager.FindByEmailAsync("employee@test.local");
        var customer = await userManager.FindByEmailAsync("customer@test.local");
        Assert.NotNull(employee);
        Assert.NotNull(customer);
        Assert.True(employee.EmailConfirmed);
        Assert.True(await userManager.IsInRoleAsync(employee, Roles.Employee));
        Assert.False(await userManager.IsInRoleAsync(employee, Roles.Customer));
        Assert.True(await userManager.IsInRoleAsync(customer, Roles.Customer));
        Assert.True(await userManager.CheckPasswordAsync(employee, "Test-Passw0rd!"));
    }

    [Fact]
    public async Task SeedAsync_RunTwice_DoesNotDuplicate()
    {
        await using var provider = BuildServices(new Dictionary<string, string?>
        {
            ["Seed:Employee:Email"] = "employee@test.local",
            ["Seed:Employee:Password"] = "Test-Passw0rd!",
        });

        await SeedAsync(provider);
        await SeedAsync(provider);

        using var scope = provider.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Equal(3, roleManager.Roles.Count());
        Assert.Single(userManager.Users);
    }

    [Fact]
    public async Task SeedAsync_WithWeakPassword_LogsAndDoesNotThrow()
    {
        await using var provider = BuildServices(new Dictionary<string, string?>
        {
            ["Seed:Employee:Email"] = "employee@test.local",
            ["Seed:Employee:Password"] = "weak",
        });

        await SeedAsync(provider);

        using var scope = provider.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Empty(userManager.Users);
    }

    [Fact]
    public async Task SeedAsync_WithAppSettingsDevelopmentOnly_CreatesAllThreeUsers()
    {
        var appSettings = new ConfigurationBuilder()
            .AddJsonFile(AppSettingsDevelopmentPath(), optional: false)
            .Build();

        await using var provider = BuildServices(appSettings);

        await SeedAsync(provider);

        using var scope = provider.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var role in Roles.All)
        {
            var email = appSettings[$"Seed:{role}:Email"];
            var password = appSettings[$"Seed:{role}:Password"];
            Assert.False(string.IsNullOrWhiteSpace(email));
            Assert.False(string.IsNullOrWhiteSpace(password));

            var user = await userManager.FindByEmailAsync(email!);
            Assert.NotNull(user);
            Assert.True(user.EmailConfirmed);
            Assert.True(await userManager.CheckPasswordAsync(user, password!));
            Assert.Equal([role], await userManager.GetRolesAsync(user));

            if (role == Roles.Customer)
            {
                Assert.NotNull(user.OrganisationId);
            }
            else
            {
                Assert.Null(user.OrganisationId);
            }
        }

        Assert.Equal(3, userManager.Users.Count());
    }

    private ServiceProvider BuildServices(Dictionary<string, string?> settings) =>
        BuildServices(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

    private ServiceProvider BuildServices(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = Environments.Development, ContentRootPath = AppContext.BaseDirectory });
        services.AddScoped<NoticeImporter>();
        services.AddScoped<DevDataSeeder>();
        return services.BuildServiceProvider();
    }

    private static async Task SeedAsync(IServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DevDataSeeder>().SeedAsync();
    }

    // Reads the committed file rather than a copy, so dropping the Seed keys fails this test.
    private static string AppSettingsDevelopmentPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ANDtr.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "src", "ANDtr.Web", "appsettings.Development.json");
    }
}
