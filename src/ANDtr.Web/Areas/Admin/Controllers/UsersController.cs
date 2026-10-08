using ANDtr.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = Roles.Admin)]
// Admin user accounts: who exists, what role they have, and deactivating leavers.
public class UsersController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
