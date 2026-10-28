using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Controllers;

[Authorize(Roles = Roles.Employee)]
// Employee search over the notice dataset.
public class SearchController(NoticeSearchService search) : Controller
{
    public async Task<IActionResult> Index(NoticeSearchCriteria criteria)
    {
        // run the search with whatever the employee typed (empty boxes are ignored)
        var model = new SearchPageModel
        {
            Criteria = criteria,
            Results = await search.SearchAsync(criteria)
        };

        return View(model);
    }
}
