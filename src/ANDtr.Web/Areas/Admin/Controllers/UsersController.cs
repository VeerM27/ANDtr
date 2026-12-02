using System.Security.Claims;
using ANDtr.Web.Areas.Admin.Models;
using ANDtr.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = Roles.Admin)]
// Admin user accounts: who exists, what role they have, and deactivating leavers.
public class UsersController : Controller
{
    // the list is there so A3's buttons have somewhere to live
    public async Task<IActionResult> Index([FromServices] UserListReader reader)
    {
        var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (adminId is null)
        {
            return Challenge();
        }

        return View(new UsersPageModel(await reader.ListAsync(), adminId));
    }

    // A3 (Veer). The Users list posts a userId here, the rules live in UserDeactivator.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(string userId, [FromServices] UserDeactivator deactivator)
    {
        var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (adminId is null)
        {
            return Challenge();
        }

        var result = await deactivator.DeactivateAsync(userId, adminId);
        // the Users page shows one of these after the redirect
        TempData[result.Succeeded ? "UserStatusMessage" : "UserStatusError"] =
            result.Error ?? $"{result.Email} has been deactivated and signed out.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reactivate(string userId, [FromServices] UserDeactivator deactivator)
    {
        var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (adminId is null)
        {
            return Challenge();
        }

        var result = await deactivator.ReactivateAsync(userId, adminId);
        TempData[result.Succeeded ? "UserStatusMessage" : "UserStatusError"] =
            result.Error ?? $"{result.Email} can log in again.";
        return RedirectToAction(nameof(Index));
    }
}
