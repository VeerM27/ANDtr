using System.Diagnostics;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Controllers;

// Landing page. Signed-in users get sent to their own area instead of seeing anything here.
public class HomeController : Controller
{
    public IActionResult Index()
    {
        // each role lands on its own page, so nobody has to find their way from a generic home page
        if (User.IsInRole(Roles.Employee))
        {
            return RedirectToAction("Index", "Search");
        }

        if (User.IsInRole(Roles.Customer))
        {
            return RedirectToAction("Index", "SharedReviews");
        }

        if (User.IsInRole(Roles.Admin))
        {
            return RedirectToAction("Index", "Users", new { area = "Admin" });
        }

        // signed out, or no role yet: show the plain page with the login link
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
