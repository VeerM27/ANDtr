
namespace ANDtr.Web.Data;

// What the employee asked for: a keyword plus optional filters.
public class NoticeSearchCriteria
{
    public string? Keyword { get; set; }
    public string? Product { get; set; }
    public string? Model { get; set; }
    public string? Manufacturer { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }

    // E2: Sorting preference
    public string? SortBy { get; set; }
}
