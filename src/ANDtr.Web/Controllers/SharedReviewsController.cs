using ANDtr.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Controllers;

[Authorize(Roles = Roles.Customer)]
// The reviews a customer's organisation has been shared, and nothing else.
public class SharedReviewsController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
