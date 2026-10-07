using ANDtr.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Controllers;

[Authorize(Roles = Roles.Employee)]
// An employee's risk reviews: the notices picked out for one, plus the comments on them.
public class ReviewsController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
