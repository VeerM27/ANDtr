using System.Security.Claims;
using ANDtr.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Controllers;

[Authorize(Roles = Roles.Employee)]
// An employee's risk reviews: the notices picked out for one, plus the comments on them.
public class ReviewsController(RiskReviewService reviews) : Controller
{
    // the logged-in employee's id (Identity stores it in the NameIdentifier claim)
    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    // GET /Reviews: the employee's own reviews, plus a box to create a new one
    public async Task<IActionResult> Index()
    {
        var model = await reviews.GetReviewsAsync(CurrentUserId);
        return View(model);
    }

    // POST /Reviews/Create: makes a new review, then opens it
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            TempData["Message"] = "Please give the review a name.";
            return RedirectToAction(nameof(Index));
        }

        var review = await reviews.CreateAsync(name, CurrentUserId);
        return RedirectToAction(nameof(Details), new { id = review.Id });
    }

    // GET /Reviews/Details/5: one review and its notices
    public async Task<IActionResult> Details(int id)
    {
        // null if the review doesn't exist OR belongs to someone else,
        // so changing the id in the address bar can't show another employee's review
        var review = await reviews.GetReviewAsync(id, CurrentUserId);
        if (review is null)
        {
            return NotFound();
        }

        return View(review);
    }

    // POST /Reviews/AddNotice: the "Add to review" button on the search page
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddNotice(int reviewId, int noticeId, string? returnUrl)
    {
        var result = await reviews.AddNoticeAsync(reviewId, noticeId, CurrentUserId);
        if (result == AddNoticeResult.NotFound)
        {
            return NotFound();
        }

        TempData["Message"] = result == AddNoticeResult.Added
            ? "Notice added to the review."
            : "That notice is already in this review.";

        // go back to the same search results, but only to a page on this site
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToAction(nameof(Details), new { id = reviewId });
    }
}
