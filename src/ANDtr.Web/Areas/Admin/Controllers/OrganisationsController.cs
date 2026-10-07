using ANDtr.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = Roles.Admin)]
// Customer organisations, and which customer users belong to them.
public class OrganisationsController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
