using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

// Every account for the admin's Users list, so the A3 Deactivate and Reactivate buttons have rows to
// sit on: email, role, organisation for customers, and whether they can log in. Changing an account
// stays in UserDeactivator.
public sealed class UserListReader(ApplicationDbContext db)
{
    public async Task<IReadOnlyList<UserRow>> ListAsync() =>
        await db.Users
            .AsNoTracking()
            .OrderBy(u => u.Email)
            .Select(u => new UserRow(
                u.Id,
                u.Email ?? u.UserName ?? u.Id,
                // every account here has exactly one role
                db.UserRoles
                    .Where(ur => ur.UserId == u.Id)
                    .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name)
                    .FirstOrDefault() ?? "No role",
                u.Organisation == null ? null : u.Organisation.Name,
                u.IsActive))
            .ToListAsync();
}

// One account on the Users list. Organisation is only set for customers.
public sealed record UserRow(string Id, string Email, string Role, string? Organisation, bool IsActive);
