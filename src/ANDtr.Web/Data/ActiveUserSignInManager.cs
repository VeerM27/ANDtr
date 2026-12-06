using System.Security.Claims;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace ANDtr.Web.Data;

// Identity's sign-in, but a deactivated user can't log in and gets thrown out of any session they
// already have. Everything else is the normal SignInManager.
public sealed class ActiveUserSignInManager(
    UserManager<ApplicationUser> userManager,
    IHttpContextAccessor contextAccessor,
    IUserClaimsPrincipalFactory<ApplicationUser> claimsFactory,
    IOptions<IdentityOptions> optionsAccessor,
    ILogger<SignInManager<ApplicationUser>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<ApplicationUser> confirmation)
    : SignInManager<ApplicationUser>(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
{
    public override async Task<SignInResult> CheckPasswordSignInAsync(ApplicationUser user, string password, bool lockoutOnFailure)
    {
        // only someone with the right password finds out the account is deactivated,
        // everyone else gets the usual "Invalid login attempt."
        if (!user.IsActive)
        {
            if (await UserManager.IsLockedOutAsync(user) || await UserManager.CheckPasswordAsync(user, password))
            {
                return SignInResult.LockedOut;
            }

            // counted and locked on the same try as an active account, so the two can't be told apart
            await UserManager.AccessFailedAsync(user);
            return await UserManager.IsLockedOutAsync(user) ? SignInResult.LockedOut : SignInResult.Failed;
        }

        // Identity's Log in page passes false, which lets anyone guess forever. So wrong passwords always
        // count, Identity's defaults: 5 tries, locked for 5 minutes.
        return await base.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
    }

    // covers the other ways in (2FA, external logins), which all go through this
    public override async Task<bool> CanSignInAsync(ApplicationUser user) =>
        user.IsActive && await base.CanSignInAsync(user);

    // Runs on every signed-in request. Returning null signs them out, so this works even if
    // IsActive was changed without the security stamp changing.
    public override async Task<ApplicationUser?> ValidateSecurityStampAsync(ClaimsPrincipal? principal)
    {
        var user = await base.ValidateSecurityStampAsync(principal);
        return user is { IsActive: true } ? user : null;
    }
}
