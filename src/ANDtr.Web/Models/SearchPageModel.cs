using ANDtr.Web.Data;

namespace ANDtr.Web.Models;

// What the search page shows: the form values and the notices found.
public class SearchPageModel
{
    public NoticeSearchCriteria Criteria { get; set; } = new();
    public IReadOnlyList<Notice> Results { get; set; } = [];

    // E3: set when the employee opened search from a review, so results can be added to it
    public int? ReviewId { get; set; }
    public string? ReviewName { get; set; }

    // E3 criterion 2: the notices already in that review, so the page can mark them
    public IReadOnlySet<int> NoticeIdsInReview { get; set; } = new HashSet<int>();
}
