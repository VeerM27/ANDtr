using ANDtr.Web.Data;

namespace ANDtr.Web.Areas.Admin.Models;

// What the Dataset page shows: the summary, plus whichever of a checked file's preview, a finished
// refresh or an error the last action left behind.
public sealed class DatasetPageModel
{
    public required DatasetStatus Status { get; init; }

    // set after Check, and Token names the temp file Apply will use
    public RefreshResult? Preview { get; init; }

    public Guid? Token { get; init; }

    public string? FileName { get; init; }

    // set after Apply, carried over the redirect
    public RefreshResult? Applied { get; init; }

    public string? Error { get; init; }
}
