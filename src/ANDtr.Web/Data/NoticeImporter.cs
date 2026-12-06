using System.Globalization;
using System.Text.RegularExpressions;
using ANDtr.Web.Models;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

// Reads the FDA dataset spreadsheet into the Notices table. Runs once, on an empty table.
public sealed partial class NoticeImporter(
    ApplicationDbContext db,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<NoticeImporter> logger)
{
    private const string DefaultRelativePath = "../../data/FDAdataset.xlsx";

    // Columns are found by header name, not position, because the dataset's unnamed first column is
    // being removed. Headers are normalised first, so "PRODUCT CODE" and "product_code" both match.
    private const string ProductCode = "PRODUCT_CODE";
    private const string ProductCodeName = "PRODUCT_CODE_NAME";
    private const string RegulationNumber = "REGULATION_NUMBER";
    private const string WebAddress = "WEB_ADDRESS";
    private const string RecallNumber = "RECALL_NUMBER";
    private const string ProductDescription = "PRODUCT_DESCRIPTION";
    private const string TradeName = "TRADE_NAME";
    private const string RecallClass = "RECALL_CLASS";
    private const string CenterClassificationDate = "CENTER_CLASSIFICATION_DT";
    private const string PostedInternetDate = "POSTED_INTERNET_DT";
    private const string TerminationDate = "TERMINATION_DT";
    private const string FeiNumber = "FEI_NUMBER";
    private const string FirmName = "FIRM_NAME";
    private const string ManufacturerRecallReason = "MANUFACTURER_RECALL_REASON";

    // ProductCode is required because (RecallNumber, ProductCode) is the unique index on Notice.
    private static readonly string[] RequiredColumns =
        [ProductCode, RecallNumber, RecallClass, CenterClassificationDate];

    // The rest import fine without their column, but a dropped one is worth saying out loud. The
    // re-uploaded dataset lost WEB_ADDRESS and nothing in the log said so.
    // Each one maps to the Notice property it fills, which the refresher needs to leave that field
    // alone when the column's missing. One list, so a new column can't be added to only one of them.
    internal static readonly Dictionary<string, string> OptionalColumns = new()
    {
        [ProductCodeName] = nameof(Notice.ProductCodeName),
        [RegulationNumber] = nameof(Notice.RegulationNumber),
        [WebAddress] = nameof(Notice.WebAddress),
        [ProductDescription] = nameof(Notice.ProductDescription),
        [TradeName] = nameof(Notice.TradeName),
        [PostedInternetDate] = nameof(Notice.PostedInternetDate),
        [TerminationDate] = nameof(Notice.TerminationDate),
        [FeiNumber] = nameof(Notice.FeiNumber),
        [FirmName] = nameof(Notice.FirmName),
        [ManufacturerRecallReason] = nameof(Notice.ManufacturerRecallReason),
    };

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRuns();

    [GeneratedRegex("[^A-Z0-9]+")]
    private static partial Regex NonAlphanumericRuns();

    public async Task ImportAsync()
    {
        // nothing to do if the notices are already in, so a restart doesn't import twice
        if (await db.Notices.AnyAsync())
        {
            return;
        }

        // the dataset is committed, but the path can still point at a different file
        var configured = configuration["Seed:DatasetPath"];
        var path = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(environment.ContentRootPath, DefaultRelativePath)
            : configured;

        if (!File.Exists(path))
        {
            logger.LogWarning(
                "Skipping dataset import: no file at {Path}. It should be at data/FDAdataset.xlsx, or set Seed:DatasetPath (see SETUP.md).",
                Path.GetFullPath(path));
            return;
        }

        using var workbook = new XLWorkbook(path);
        var sheet = ReadSheet(workbook.Worksheet(1));

        if (sheet is null)
        {
            logger.LogError("Skipping dataset import: {Path} has no rows.", Path.GetFullPath(path));
            return;
        }

        if (sheet.MissingRequired.Length > 0)
        {
            logger.LogError(
                "Skipping dataset import: {Path} is missing the required columns {Missing}. Headers found: {Found}.",
                Path.GetFullPath(path), string.Join(", ", sheet.MissingRequired), string.Join(", ", sheet.Columns.Keys));
            return;
        }

        // name anything optional the file doesn't have, so a dropped column isn't silent
        if (sheet.MissingOptional.Length > 0)
        {
            logger.LogWarning(
                "Dataset {Path} has no {Missing} column, so that field will be empty on every notice.",
                Path.GetFullPath(path), string.Join(", ", sheet.MissingOptional));
        }

        foreach (var rowNumber in sheet.UnparsableRows)
        {
            logger.LogWarning("Skipping dataset row {Row}: recall class or classification date could not be read.", rowNumber);
        }

        var notices = sheet.Notices;
        db.Notices.AddRange(notices);
        await db.SaveChangesAsync();

        // class counts in the log make it easy to spot a half-imported dataset
        var byClass = notices
            .GroupBy(n => n.RecallClass)
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Key}={g.Count()}");

        logger.LogInformation(
            "Dataset import: {Imported} notices imported, {NoRecallNumber} rows skipped (no recall number), {Unparsable} rows skipped (unreadable class or date). Classes {Classes}.",
            notices.Count, sheet.SkippedWithoutRecallNumber, sheet.UnparsableRows.Count, string.Join(" ", byClass));
    }

    // Turns the first sheet into notices without touching the database, so the importer and the
    // refresher read a file the same way. Null means the sheet has no rows at all.
    internal static DatasetSheet? ReadSheet(IXLWorksheet sheet)
    {
        var headerRow = sheet.RowsUsed().FirstOrDefault();
        if (headerRow is null)
        {
            return null;
        }

        var columns = ResolveColumns(headerRow);
        var missingRequired = RequiredColumns.Where(name => !columns.ContainsKey(name)).ToArray();
        var missingOptional = OptionalColumns.Keys.Where(name => !columns.ContainsKey(name)).ToArray();

        var notices = new List<Notice>();
        var skippedWithoutRecallNumber = 0;
        var unparsableRows = new List<int>();

        // no point reading rows if a required column isn't there
        if (missingRequired.Length > 0)
        {
            return new DatasetSheet(columns, missingRequired, missingOptional, notices, skippedWithoutRecallNumber, unparsableRows);
        }

        foreach (var row in sheet.RowsUsed().Where(r => r.RowNumber() > headerRow.RowNumber()))
        {
            // the 10 junk rows have nothing but the unnamed column, so no recall number means skip
            var recallNumber = Text(row, columns, RecallNumber);
            if (recallNumber is null)
            {
                skippedWithoutRecallNumber++;
                continue;
            }

            // search filters on date and sorts on class, so a row without both is no use
            var centerClassificationDate = Date(row, columns, CenterClassificationDate);
            if (centerClassificationDate is null || !int.TryParse(Text(row, columns, RecallClass), out var recallClass))
            {
                unparsableRows.Add(row.RowNumber());
                continue;
            }

            notices.Add(new Notice
            {
                ProductCode = Text(row, columns, ProductCode) ?? string.Empty,
                ProductCodeName = Text(row, columns, ProductCodeName) ?? string.Empty,
                RegulationNumber = Text(row, columns, RegulationNumber) ?? string.Empty,
                WebAddress = Text(row, columns, WebAddress),
                RecallNumber = recallNumber,
                ProductDescription = Text(row, columns, ProductDescription) ?? string.Empty,
                TradeName = Text(row, columns, TradeName),
                RecallClass = recallClass,
                CenterClassificationDate = centerClassificationDate.Value,
                PostedInternetDate = Date(row, columns, PostedInternetDate),
                TerminationDate = Date(row, columns, TerminationDate),
                FeiNumber = Text(row, columns, FeiNumber),
                FirmName = Text(row, columns, FirmName) ?? string.Empty,
                ManufacturerRecallReason = Text(row, columns, ManufacturerRecallReason) ?? string.Empty,
            });
        }

        return new DatasetSheet(columns, missingRequired, missingOptional, notices, skippedWithoutRecallNumber, unparsableRows);
    }

    internal static Dictionary<string, int> ResolveColumns(IXLRow headerRow)
    {
        var columns = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var cell in headerRow.CellsUsed())
        {
            var name = NormaliseHeader(cell.GetFormattedString());
            if (name.Length > 0)
            {
                columns[name] = cell.Address.ColumnNumber;
            }
        }

        return columns;
    }

    private static string NormaliseHeader(string header)
    {
        var upper = header.ToUpperInvariant();
        return NonAlphanumericRuns().Replace(upper, "_").Trim('_');
    }

    // A column the file does not have behaves exactly like an empty cell, so a dataset that drops an
    // optional column still imports.
    private static string? Text(IXLRow row, Dictionary<string, int> columns, string name) =>
        columns.TryGetValue(name, out var column) ? Text(row, column) : null;

    private static DateOnly? Date(IXLRow row, Dictionary<string, int> columns, string name) =>
        columns.TryGetValue(name, out var column) ? Date(row, column) : null;

    // the dataset has line breaks and trailing spaces all over the text fields
    private static string? Text(IXLRow row, int column)
    {
        var value = row.Cell(column).GetFormattedString().Replace("_x000D_", string.Empty);
        value = WhitespaceRuns().Replace(value, " ").Trim();
        return value.Length == 0 ? null : value;
    }

    // dates arrive either as real Excel dates or as US-format text
    private static DateOnly? Date(IXLRow row, int column)
    {
        var cell = row.Cell(column);
        if (cell.DataType == XLDataType.DateTime && cell.TryGetValue<DateTime>(out var dateTime))
        {
            return DateOnly.FromDateTime(dateTime);
        }

        var text = Text(row, column);
        if (text is null)
        {
            return null;
        }

        return DateOnly.TryParseExact(text, "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
    }
}

// What ReadSheet found in a dataset file. Notices is empty when a required column is missing.
internal sealed record DatasetSheet(
    Dictionary<string, int> Columns,
    string[] MissingRequired,
    string[] MissingOptional,
    List<Notice> Notices,
    int SkippedWithoutRecallNumber,
    List<int> UnparsableRows);
