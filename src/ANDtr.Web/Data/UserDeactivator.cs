using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity;

namespace ANDtr.Web.Data;

// Deactivating and reactivating accounts (A3). Each change ends the user's sessions and logs one
// ActivityLog row against the admin who did it.
public sealed class UserDeactivator(UserManager<ApplicationUser> users, ApplicationDbContext db, ILogger<UserDeactivator> logger)
{
    // the start of the ActivityLog Action, same style as the dataset refresh until A5 settles it
    internal const string DeactivatedPrefix = "User deactivated";
    internal const string ReactivatedPrefix = "User reactivated";

    public Task<UserStatusResult> DeactivateAsync(string userId, string adminId) =>
        SetActiveAsync(userId, adminId, active: false);

    public Task<UserStatusResult> ReactivateAsync(string userId, string adminId) =>
        SetActiveAsync(userId, adminId, active: true);

    private async Task<UserStatusResult> SetActiveAsync(string userId, string adminId, bool active)
    {
        // an admin locking themselves out would be bad, and it means there's always one active admin left
        if (!active && userId == adminId)
        {
            return UserStatusResult.Failed("You can't deactivate your own account.");
        }

        var user = await users.FindByIdAsync(userId);
        if (user is null)
        {
            return UserStatusResult.Failed("That user doesn't exist.");
        }

        var email = user.Email ?? user.UserName ?? user.Id;
        if (user.IsActive == active)
        {
            return UserStatusResult.Failed(active ? $"{email} is already active." : $"{email} is already deactivated.");
        }

        user.IsActive = active;
        db.ActivityLogs.Add(new ActivityLog
        {
            UserId = adminId,
            Action = $"{(active ? ReactivatedPrefix : DeactivatedPrefix)}: {email}",
            CreatedAt = DateTime.UtcNow,
        });

        // A new security stamp ends every session they have, Remember me included. The user store
        // saves through this same DbContext, so the log row goes in the same save.
        var saved = await users.UpdateSecurityStampAsync(user);
        if (!saved.Succeeded)
        {
            // most likely two admins changing the same user at once
            logger.LogWarning("Couldn't change {Email} to active={Active}: {Errors}", email, active,
                string.Join(", ", saved.Errors.Select(e => e.Code)));
            db.ChangeTracker.Clear();
            return UserStatusResult.Failed($"{email} couldn't be changed, please try again.");
        }

        logger.LogInformation("{Email} set to active={Active} by {AdminId}", email, active, adminId);
        return new UserStatusResult(email);
    }
}
