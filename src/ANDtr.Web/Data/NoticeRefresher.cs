using ANDtr.Web.Models;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

// Brings the Notices table in line with a new dataset file. Notices are matched on
// (RecallNumber, ProductCode), updated in place and never deleted, so reviews that use them keep working.
public sealed class NoticeRefresher(ApplicationDbContext db, ActivityLogger activity, ILogger<NoticeRefresher> logger)
{
    // A column missing from the file leaves that field alone on existing notices, so each optional
    // column needs the property it fills.
    private static readonly Dictionary<string, string> OptionalColumnProperties = new()
    {
        ["PRODUCT_CODE_NAME"] = nameof(Notice.ProductCodeName),
        ["REGULATION_NUMBER"] = nameof(Notice.RegulationNumber),
        ["WEB_ADDRESS"] = nameof(Notice.WebAddress),
        ["PRODUCT_DESCRIPTION"] = nameof(Notice.ProductDescription),
        ["TRADE_NAME"] = nameof(Notice.TradeName),
        ["POSTED_INTERNET_DT"] = nameof(Notice.PostedInternetDate),
        ["TERMINATION_DT"] = nameof(Notice.TerminationDate),
        ["FEI_NUMBER"] = nameof(Notice.FeiNumber),
        ["FIRM_NAME"] = nameof(Notice.FirmName),
        ["MANUFACTURER_RECALL_REASON"] = nameof(Notice.ManufacturerRecallReason),
    };

    // The Check step: same counts as a refresh, nothing saved.
    public async Task<RefreshResult> CheckAsync(Stream file)
    {
        var result = await CompareAsync(file);
        db.ChangeTracker.Clear();
        return result;
    }

    // The Apply step. Compares again instead of reusing the Check, since the table may have changed
    // in between.
    public async Task<RefreshResult> RefreshAsync(Stream file, string fileName, string userId)
    {
        var result = await CompareAsync(file);
        if (!result.Succeeded)
        {
            db.ChangeTracker.Clear();
            return result;
        }

        // the log row goes in the same save as the notices, so it's all saved or none of it is
        activity.Add(userId, ActivityAction.DatasetRefreshed, details:
            $"From {fileName}: {result.Added} added, {result.Updated} updated, "
            + $"{result.Unchanged} unchanged, {result.NotInFile} not in file");

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            // e.g. two admins applying at once and both adding the same notice
            logger.LogError(ex, "Dataset refresh from {File} could not be saved.", fileName);
            db.ChangeTracker.Clear();
            return RefreshResult.Failed("The refresh couldn't be saved, so nothing has changed. Please try again.");
        }

        logger.LogInformation(
            "Dataset refresh from {File}: {Added} added, {Updated} updated, {Unchanged} unchanged, {NotInFile} not in file.",
            fileName, result.Added, result.Updated, result.Unchanged, result.NotInFile);

        return result;
    }

    // Notice count and the last refresh, for the top of the Dataset page.
    public async Task<DatasetStatus> GetStatusAsync()
    {
        var noticeCount = await db.Notices.CountAsync();

        var last = await db.ActivityLogs
            .AsNoTracking()
            .Where(a => a.Action == ActivityAction.DatasetRefreshed)
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new { a.CreatedAt, a.Details, a.User!.Email })
            .FirstOrDefaultAsync();

        if (last is null)
        {
            return new DatasetStatus(noticeCount, null, null, null);
        }

        // SQLite hands dates back without a kind, and we always store UTC
        var refreshedAt = DateTime.SpecifyKind(last.CreatedAt, DateTimeKind.Utc);
        return new DatasetStatus(noticeCount, refreshedAt, last.Email, last.Details);
    }

    // Reads the file and lines it up with the database. Adds and updates are left on the change
    // tracker for the caller to save or throw away.
    private async Task<RefreshResult> CompareAsync(Stream file)
    {
        // a renamed .txt or a broken download can't be opened at all
        DatasetSheet? sheet;
        try
        {
            if (!HasWorkbook(file))
            {
                return RefreshResult.Failed("This file can't be opened as an Excel .xlsx file. Nothing has been changed.");
            }

            using var workbook = new XLWorkbook(file);
            sheet = NoticeImporter.ReadSheet(workbook.Worksheet(1));
        }
        catch (FileFormatException)
        {
            return RefreshResult.Failed("This file can't be opened as an Excel .xlsx file. Nothing has been changed.");
        }

        if (sheet is null)
        {
            return RefreshResult.Failed("This file is empty. Nothing has been changed.");
        }

        if (sheet.MissingRequired.Length > 0)
        {
            var label = sheet.MissingRequired.Length == 1 ? "Missing column" : "Missing columns";
            return RefreshResult.Failed($"{label}: {string.Join(", ", sheet.MissingRequired)}. Nothing has been changed.");
        }

        if (sheet.Notices.Count == 0)
        {
            return RefreshResult.Failed("No notices could be read from this file. Nothing has been changed.");
        }

        // two rows with the same key would both claim the same notice
        var duplicates = sheet.Notices
            .GroupBy(n => (n.RecallNumber, n.ProductCode))
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key.RecallNumber} ({g.Key.ProductCode})")
            .Take(3)
            .ToList();
        if (duplicates.Count > 0)
        {
            return RefreshResult.Failed(
                $"These notices appear more than once in the file: {string.Join(", ", duplicates)}. Nothing has been changed.");
        }

        var existing = await db.Notices.ToDictionaryAsync(n => (n.RecallNumber, n.ProductCode));
        var keepProperties = sheet.MissingOptional.Select(column => OptionalColumnProperties[column]).ToArray();
        var keysInFile = new HashSet<(string, string)>();
        int added = 0, updated = 0, unchanged = 0;

        foreach (var incoming in sheet.Notices)
        {
            keysInFile.Add((incoming.RecallNumber, incoming.ProductCode));

            if (!existing.TryGetValue((incoming.RecallNumber, incoming.ProductCode), out var notice))
            {
                db.Notices.Add(incoming);
                added++;
                continue;
            }

            // same Id, so ReviewNotice rows still point at it. EF only marks fields that really changed.
            incoming.Id = notice.Id;
            var entry = db.Entry(notice);
            entry.CurrentValues.SetValues(incoming);

            // put back anything the file had no column for
            foreach (var property in keepProperties)
            {
                var value = entry.Property(property);
                value.CurrentValue = value.OriginalValue;
                value.IsModified = false;
            }

            if (entry.Properties.Any(p => p.IsModified))
            {
                updated++;
            }
            else
            {
                unchanged++;
            }
        }

        var notInFile = existing.Keys.Count(key => !keysInFile.Contains(key));

        var warnings = sheet.MissingOptional
            .Select(column => $"This file has no {column} column, so that field is left as it is.")
            .ToList();
        var skipped = sheet.UnparsableRows;
        if (skipped.Count == 1)
        {
            warnings.Add($"1 row was skipped because its recall class or classification date couldn't be read (row {skipped[0]}).");
        }
        else if (skipped.Count > 1)
        {
            warnings.Add(
                $"{skipped.Count} rows were skipped because their recall class or classification date couldn't be read "
                + $"(rows {string.Join(", ", skipped.Take(10))}).");
        }

        return new RefreshResult(added, updated, unchanged, notInFile, warnings);
    }

    // ClosedXML throws a NullReferenceException on a zip that isn't a spreadsheet, so look for the
    // workbook part first. Rewinds the stream for the real read.
    private static bool HasWorkbook(Stream file)
    {
        using (var document = SpreadsheetDocument.Open(file, isEditable: false))
        {
            if (document.WorkbookPart is null)
            {
                return false;
            }
        }

        file.Position = 0;
        return true;
    }
}

// The numbers at the top of the Dataset page. The Last* fields are null until the first refresh.
public sealed record DatasetStatus(
    int NoticeCount,
    DateTime? LastRefreshedAt,
    string? LastRefreshedBy,
    string? LastRefreshSummary);
