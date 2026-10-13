using ANDtr.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Controllers;

[Authorize]
// The FDA link for a notice. Any signed-in role follows the same route, so no page has to care
// whether the dataset came with a link or not.
public class NoticesController(ApplicationDbContext db) : Controller
{
    // the base of the links the old dataset had, so the placeholder can send people to search there
    public const string FdaRecallDatabase = "https://www.accessdata.fda.gov/scripts/cdrh/cfdocs/cfRES/res.cfm";

    // the default route would bind the last segment to id, and a recall number isn't an id
    [HttpGet("Notices/FdaPage/{recallNumber}")]
    public async Task<IActionResult> FdaPage(string recallNumber)
    {
        if (string.IsNullOrWhiteSpace(recallNumber))
        {
            return NotFound();
        }

        // a recall can appear under two product codes. Both rows carry the same firm, trade name and
        // link, so the first one by product code is as good as either.
        var notice = await db.Notices
            .AsNoTracking()
            .Where(n => n.RecallNumber == recallNumber)
            .OrderBy(n => n.ProductCode)
            .FirstOrDefaultAsync();

        if (notice is null)
        {
            return NotFound();
        }

        // rows imported before the column was dropped hold an empty string rather than null, and a
        // value that isn't a real http link shouldn't send anyone anywhere
        if (Uri.TryCreate(notice.WebAddress, UriKind.Absolute, out var link)
            && (link.Scheme == Uri.UriSchemeHttp || link.Scheme == Uri.UriSchemeHttps))
        {
            return Redirect(link.ToString());
        }

        return View(notice);
    }
}
