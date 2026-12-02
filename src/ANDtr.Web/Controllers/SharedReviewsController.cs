using System.Security.Claims;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Controllers;

[Authorize(Roles = Roles.Customer)]
// The reviews a customer's organisation has been shared, and nothing else.
public class SharedReviewsController(SharedReviewService sharing) : Controller
{
    // the logged-in customer's id (Identity stores it in the NameIdentifier claim)
    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    // GET /SharedReviews: the reviews shared with the customer's organisation
    public async Task<IActionResult> Index()
    {
        var organisationId = await sharing.GetOrganisationIdAsync(CurrentUserId);
        if (organisationId is null)
        {
            return View(new List<RiskReview>());
        }

        return View(await sharing.GetSharedReviewsAsync(organisationId.Value));
    }

    // GET /SharedReviews/Details/5: one shared review and its discussion
    public async Task<IActionResult> Details(int id)
    {
        var organisationId = await sharing.GetOrganisationIdAsync(CurrentUserId);

        // null if the review isn't shared with this customer's organisation,
        // so changing the id in the address bar can't show another company's review
        var review = organisationId is null ? null : await sharing.GetSharedReviewAsync(id, organisationId.Value);
        if (review is null)
        {
            return NotFound();
        }

        return View(review);
    }

    // POST /SharedReviews/AddComment/5: C3 criterion 1, a comment on the whole review or on one notice
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddComment(int id, int? reviewNoticeId, string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            TempData["Error"] = "Comment cannot be empty.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var organisationId = await sharing.GetOrganisationIdAsync(CurrentUserId);
        if (organisationId is null
            || !await sharing.AddCustomerCommentAsync(id, reviewNoticeId, body, CurrentUserId, organisationId.Value))
        {
            return NotFound();
        }

        TempData["Message"] = "Your comment has been posted.";
        return RedirectToAction(nameof(Details), new { id });
    }
}
