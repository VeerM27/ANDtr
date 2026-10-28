using ANDtr.Web.Data;

namespace ANDtr.Web.Models;

// What the search page shows: the form values and the notices found.
public class SearchPageModel
{
    public NoticeSearchCriteria Criteria { get; set; } = new();
    public IReadOnlyList<Notice> Results { get; set; } = [];
}
