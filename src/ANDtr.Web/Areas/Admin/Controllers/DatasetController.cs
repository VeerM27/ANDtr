using System.Security.Claims;
using System.Text.Json;
using ANDtr.Web.Areas.Admin.Models;
using ANDtr.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ANDtr.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = Roles.Admin)]
// Importing and refreshing the notice dataset. Check shows what a file would change, Apply does it.
public class DatasetController(NoticeRefresher refresher, DatasetUploadStore uploads) : Controller
{
    // the real dataset is about 110KB, so this is plenty
    internal const long MaxUploadBytes = 5 * 1024 * 1024;

    private const string AppliedKey = "DatasetApplied";
    private static readonly TimeSpan CheckedFileLifetime = TimeSpan.FromHours(1);

    // Apply redirects here with its counts in TempData, so refreshing the page can't apply it twice
    public async Task<IActionResult> Index()
    {
        var applied = TempData[AppliedKey] is string json ? JsonSerializer.Deserialize<RefreshResult>(json) : null;
        return View(new DatasetPageModel { Status = await refresher.GetStatusAsync(), Applied = applied });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Check(IFormFile? file)
    {
        // anything checked over an hour ago and never applied or cancelled
        uploads.DeleteOlderThan(CheckedFileLifetime);

        if (file is null)
        {
            return await PageWithErrorAsync("Choose a dataset file to check.");
        }

        if (UploadProblem(file) is { } problem)
        {
            return await PageWithErrorAsync(problem);
        }

        // ClosedXML needs a stream it can seek, so read the upload into memory first
        using var copy = new MemoryStream();
        await file.CopyToAsync(copy);
        copy.Position = 0;

        var preview = await refresher.CheckAsync(copy);
        if (preview.Error is { } error)
        {
            return await PageWithErrorAsync(error);
        }

        // keep the file for Apply
        copy.Position = 0;
        var token = await uploads.SaveAsync(copy);

        return View(nameof(Index), new DatasetPageModel
        {
            Status = await refresher.GetStatusAsync(),
            Preview = preview,
            Token = token,
            FileName = CleanFileName(file.FileName),
        });
    }

    // reads the checked file again rather than trusting the preview the browser saw
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Apply(Guid token, string? fileName)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null)
        {
            return Challenge();
        }

        RefreshResult result;
        await using (var file = uploads.Open(token))
        {
            if (file is null)
            {
                return await PageWithErrorAsync("That checked file has expired, please check it again. Nothing has been changed.");
            }

            result = await refresher.RefreshAsync(file, CleanFileName(fileName), userId);
        }

        // used either way, a failed apply means checking the file again
        uploads.Delete(token);

        if (result.Error is { } error)
        {
            return await PageWithErrorAsync(error);
        }

        TempData[AppliedKey] = JsonSerializer.Serialize(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Cancel(Guid token)
    {
        uploads.Delete(token);
        return RedirectToAction(nameof(Index));
    }

    // null when the upload looks like something worth opening
    private static string? UploadProblem(IFormFile file)
    {
        if (file.Length == 0)
        {
            return "That file is empty. Nothing has been changed.";
        }

        if (!Path.GetExtension(file.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return "Only .xlsx files can be used. Nothing has been changed.";
        }

        return file.Length > MaxUploadBytes ? "That file is over the 5 MB limit. Nothing has been changed." : null;
    }

    // the name only gets shown and logged, but it still comes from the browser
    private static string CleanFileName(string? fileName)
    {
        // old browsers send the whole Windows path, which GetFileName doesn't split on a Mac
        var name = Path.GetFileName((fileName ?? string.Empty).Replace('\\', '/')).Trim();
        if (name.Length == 0)
        {
            return "dataset.xlsx";
        }

        return name.Length > 100 ? name[..100] : name;
    }

    private async Task<ViewResult> PageWithErrorAsync(string error) =>
        View(nameof(Index), new DatasetPageModel { Status = await refresher.GetStatusAsync(), Error = error });
}
