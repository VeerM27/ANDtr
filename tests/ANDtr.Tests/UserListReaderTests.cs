using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Tests;

// The rows behind the admin's Users list: each account's role, its organisation if it's a customer,
// and whether it's active, in email order.
public sealed class UserListReaderTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public UserListReaderTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task ListAsync_RoleOrganisationAndActive_InEmailOrder()
    {
        await using (var db = NewContext())
        {
            await db.Database.MigrateAsync();
            db.Roles.AddRange(
                new IdentityRole { Id = "role-admin", Name = Roles.Admin, NormalizedName = "ADMIN" },
                new IdentityRole { Id = "role-employee", Name = Roles.Employee, NormalizedName = "EMPLOYEE" },
                new IdentityRole { Id = "role-customer", Name = Roles.Customer, NormalizedName = "CUSTOMER" });
            db.Users.AddRange(
                new ApplicationUser { Id = "u1", UserName = "zoe@test.local", Email = "zoe@test.local" },
                new ApplicationUser
                {
                    Id = "u2", UserName = "amy@test.local", Email = "amy@test.local",
                    Organisation = new CustomerOrganisation { Name = "Northgate Clinics" },
                },
                new ApplicationUser { Id = "u3", UserName = "max@test.local", Email = "max@test.local", IsActive = false });
            db.UserRoles.AddRange(
                new IdentityUserRole<string> { UserId = "u1", RoleId = "role-admin" },
                new IdentityUserRole<string> { UserId = "u2", RoleId = "role-customer" },
                new IdentityUserRole<string> { UserId = "u3", RoleId = "role-employee" });
            await db.SaveChangesAsync();
        }

        var list = await new UserListReader(NewContext()).ListAsync();

        Assert.Equal(
            [
                new UserRow("u2", "amy@test.local", Roles.Customer, "Northgate Clinics", true),
                new UserRow("u3", "max@test.local", Roles.Employee, null, false),
                new UserRow("u1", "zoe@test.local", Roles.Admin, null, true),
            ],
            list);
    }

    private ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);
}
