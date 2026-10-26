using ANDtr.Web.Data;

namespace ANDtr.Web.Areas.Admin.Models;

// What the Activity log page shows: one page of rows, the filters as they were sent, and the
// choices for the two dropdowns.
public sealed class ActivityLogPageModel
{
    public required ActivityLogPage Page { get; init; }

    public required ActivityLogFilterOptions Options { get; init; }

    public ActivityLogFilter Filter { get; init; } = new();

    public string? Error { get; init; }

    public bool IsFiltered => Filter is { UserId.Length: > 0 } or { ReviewId: not null } or { From: not null } or { To: not null };
}
