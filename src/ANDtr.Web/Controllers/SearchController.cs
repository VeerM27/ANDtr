using System.Security.Claims;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Controllers;

[Authorize(Roles = Roles.Employee)]
// Employee search over the notice dataset.
public class SearchController(NoticeSearchService search, RiskReviewService reviews) : Controller
{
    public async Task<IActionResult> Index(NoticeSearchCriteria criteria, int? reviewId)
    {
        // run the search with whatever the employee typed (empty boxes are ignored)
        var model = new SearchPageModel
        {
            Criteria = criteria,
            Results = await search.SearchAsync(criteria)
        };

        // E3: opened from a review, so find out which results are already in it
        if (reviewId is not null)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

            // only the employee's own review (null if it doesn't exist or isn't theirs)
            var review = await reviews.GetReviewAsync(reviewId.Value, userId);
            if (review is not null)
            {
                model.ReviewId = review.Id;
                model.ReviewName = review.Name;
                model.NoticeIdsInReview = review.ReviewNotices.Select(rn => rn.NoticeId).ToHashSet();
            }
        }
// E2: Suggest a corrected keyword when no results are found
if (model.Results.Count == 0 &&
    !string.IsNullOrWhiteSpace(criteria.Keyword))
{
    ViewData["SuggestedKeyword"] =
        await search.SuggestKeywordAsync(criteria.Keyword);
}
        return View(model);
    }
}
