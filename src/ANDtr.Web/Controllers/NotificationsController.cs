using ANDtr.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Controllers;

[Authorize(Roles = Roles.Customer)]
// Tells a customer when a review has been shared with them or updated.
public class NotificationsController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
