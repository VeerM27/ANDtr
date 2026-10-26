using ANDtr.Web.Areas.Admin.Models;
using ANDtr.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = Roles.Admin)]
// Read-only view of who shared, viewed or commented on a review, plus the admin actions.
public class ActivityLogController(ActivityLogReader reader) : Controller
{
    // GET only, so a filtered page can be bookmarked and Previous/Next keep the filters
    public async Task<IActionResult> Index(string? userId, int? reviewId, DateOnly? from, DateOnly? to, int page = 1)
    {
        var filter = new ActivityLogFilter(userId, reviewId, from, to, page);
        var options = await reader.GetFilterOptionsAsync();

        if (from > to)
        {
            return View(new ActivityLogPageModel
            {
                Page = new ActivityLogPage([], 0, 1),
                Options = options,
                Filter = filter,
                Error = "The From date is after the To date.",
            });
        }

        // times show in the server's time zone, so the dates are read the same way
        return View(new ActivityLogPageModel
        {
            Page = await reader.GetPageAsync(filter, TimeZoneInfo.Local),
            Options = options,
            Filter = filter,
        });
    }
}
