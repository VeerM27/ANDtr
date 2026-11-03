using ANDtr.Web.Data;
using ANDtr.Web.Models;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace ANDtr.Tests;

// The startup import: columns found by header name whatever the layout or order, and what happens
// when an optional or a required column is missing.
public sealed class NoticeImporterTests : IDisposable
{
    // Spelled exactly as the dataset spells them: inconsistent casing and separators, which is why
    // the importer normalises header names before matching.
    private static readonly string[] Headers =
    [
        "PRODUCT CODE",
        "Product Code Name",
        "Regulation Number",
        "WEB_ADDRESS",
        "RECALL_NUMBER",
        "PRODUCT_DESCRIPTION",
        "TRADE_NAME",
        "RECALL_CLASS",
        "CENTER_CLASSIFICATION_DT",
        "POSTED_INTERNET_DT",
        "TERMINATION_DT",
        "FEI_NUMBER",
        "FIRM_NAME",
        "MANUFACTURER_RECALL_REASON",
    ];

    // Values in the same order as Headers.
    // Row 1 has a line break and trailing spaces, a real date cell and a MM/dd/yyyy string date.
    // Row 2 shares a recall number with row 1 under a different product code, as 33 real recalls do.
    // Row 3 stores its classification date as a string and its other dates as real dates.
    private static readonly object?[][] Rows =
    [
        [
            "MNT", "Infusion Pump", "880.5725", "https://example.test/recall/1", "Z-1234-2025",
            "Pump model A1.\r\nSecond line.  ", "PumpMaster", 2, new DateTime(2025, 3, 14),
            "04/02/2025", null, "3001234567", "Acme Devices Inc", "Battery may fail",
        ],
        [
            "FRN", "Patient Monitor", "870.2300", "https://example.test/recall/2", "Z-1234-2025",
            "Monitor model B2", null, 1, new DateTime(2025, 1, 9),
            null, null, null, "Beta Medical Ltd", "Screen goes blank",
        ],
        [
            "LZG", "Surgical Laser", "878.4810", "https://example.test/recall/3", "Z-9999-2025",
            "Laser model C3", "LaserPro", 3, "02/28/2025",
            new DateTime(2025, 3, 1), new DateTime(2025, 6, 30), "3009876543", "Gamma Surgical",
            "Mislabelled power setting",
        ],
    ];

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("andtr-importer-");

    public NoticeImporterTests() => _connection.Open();

    public void Dispose()
    {
        _connection.Dispose();
        _directory.Delete(recursive: true);
    }

    [Fact]
    public async Task ImportAsync_WithLeadingUnnamedColumn_ImportsEveryNotice()
    {
        var path = WriteWorkbook("with-column-a.xlsx", leadingUnnamedColumn: true);

        var notices = await ImportAsync(path);

        AssertFirstRowFields(notices);
    }

    [Fact]
    public async Task ImportAsync_WithoutLeadingUnnamedColumn_ImportsEveryNotice()
    {
        var path = WriteWorkbook("without-column-a.xlsx", leadingUnnamedColumn: false);

        var notices = await ImportAsync(path);

        AssertFirstRowFields(notices);
    }

    [Fact]
    public async Task ImportAsync_WithAndWithoutLeadingUnnamedColumn_ImportsTheSameNotices()
    {
        var withColumn = await ImportAsync(WriteWorkbook("a.xlsx", leadingUnnamedColumn: true));

        // A second importer needs a database of its own, because the import is skipped when the
        // Notices table already has rows.
        using var otherConnection = new SqliteConnection("DataSource=:memory:");
        otherConnection.Open();
        var withoutColumn = await ImportAsync(
            WriteWorkbook("b.xlsx", leadingUnnamedColumn: false), otherConnection);

        Assert.Equal(Describe(withColumn), Describe(withoutColumn));
    }

    [Fact]
    public async Task ImportAsync_WithReorderedHeaders_ImportsEveryNotice()
    {
        // Reverse the columns: position carries no meaning once headers are matched by name.
        var order = Enumerable.Range(0, Headers.Length).Reverse().ToArray();
        var path = WriteWorkbook("reordered.xlsx", leadingUnnamedColumn: true, order: order);

        var notices = await ImportAsync(path);

        AssertFirstRowFields(notices);
    }

    [Fact]
    public async Task ImportAsync_WithMissingOptionalHeader_ImportsWithoutThatField()
    {
        var order = Enumerable.Range(0, Headers.Length)
            .Where(i => Headers[i] != "TRADE_NAME")
            .ToArray();
        var path = WriteWorkbook("no-trade-name.xlsx", leadingUnnamedColumn: true, order: order);

        var notices = await ImportAsync(path);

        Assert.Equal(3, notices.Count);
        Assert.All(notices, notice => Assert.Null(notice.TradeName));
        Assert.Equal("Infusion Pump", notices[0].ProductCodeName);
    }

    [Fact]
    public async Task ImportAsync_WithoutWebAddressColumn_LeavesTheWebAddressNull()
    {
        // the re-uploaded dataset dropped this column, so null has to survive the import
        var order = Enumerable.Range(0, Headers.Length)
            .Where(i => Headers[i] != "WEB_ADDRESS")
            .ToArray();
        var path = WriteWorkbook("no-web-address.xlsx", leadingUnnamedColumn: false, order: order);

        var notices = await ImportAsync(path);

        Assert.Equal(3, notices.Count);
        Assert.All(notices, notice => Assert.Null(notice.WebAddress));
        Assert.Equal("Z-1234-2025", notices[0].RecallNumber);
    }

    [Fact]
    public async Task ImportAsync_WithMissingRequiredHeader_SkipsImportAndDoesNotThrow()
    {
        var path = WriteWorkbook(
            "renamed-recall-number.xlsx", leadingUnnamedColumn: true, recallNumberHeader: "RECALL ID");

        var notices = await ImportAsync(path);

        Assert.Empty(notices);
    }

    private static void AssertFirstRowFields(List<Notice> notices)
    {
        Assert.Equal(3, notices.Count);

        var notice = notices.Single(n => n.ProductCode == "MNT");
        Assert.Equal("Infusion Pump", notice.ProductCodeName);
        Assert.Equal("880.5725", notice.RegulationNumber);
        Assert.Equal("https://example.test/recall/1", notice.WebAddress);
        Assert.Equal("Z-1234-2025", notice.RecallNumber);
        Assert.Equal("Pump model A1. Second line.", notice.ProductDescription);
        Assert.Equal("PumpMaster", notice.TradeName);
        Assert.Equal(2, notice.RecallClass);
        Assert.Equal(new DateOnly(2025, 3, 14), notice.CenterClassificationDate);
        Assert.Equal(new DateOnly(2025, 4, 2), notice.PostedInternetDate);
        Assert.Null(notice.TerminationDate);
        Assert.Equal("3001234567", notice.FeiNumber);
        Assert.Equal("Acme Devices Inc", notice.FirmName);
        Assert.Equal("Battery may fail", notice.ManufacturerRecallReason);

        // The duplicate recall number and the string classification date must survive too.
        var duplicate = notices.Single(n => n.ProductCode == "FRN");
        Assert.Equal("Z-1234-2025", duplicate.RecallNumber);
        Assert.Null(duplicate.TradeName);
        Assert.Null(duplicate.PostedInternetDate);

        var laser = notices.Single(n => n.ProductCode == "LZG");
        Assert.Equal(new DateOnly(2025, 2, 28), laser.CenterClassificationDate);
        Assert.Equal(new DateOnly(2025, 6, 30), laser.TerminationDate);
    }

    private static string[] Describe(List<Notice> notices) => notices
        .OrderBy(n => n.RecallNumber, StringComparer.Ordinal)
        .ThenBy(n => n.ProductCode, StringComparer.Ordinal)
        .Select(n => string.Join(
            "|",
            n.ProductCode, n.ProductCodeName, n.RegulationNumber, n.WebAddress, n.RecallNumber,
            n.ProductDescription, n.TradeName, n.RecallClass, n.CenterClassificationDate,
            n.PostedInternetDate, n.TerminationDate, n.FeiNumber, n.FirmName,
            n.ManufacturerRecallReason))
        .ToArray();

    private string WriteWorkbook(
        string fileName,
        bool leadingUnnamedColumn,
        int[]? order = null,
        string? recallNumberHeader = null)
    {
        order ??= [.. Enumerable.Range(0, Headers.Length)];
        var firstColumn = leadingUnnamedColumn ? 2 : 1;
        var path = Path.Combine(_directory.FullName, fileName);

        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Sheet1");

        for (var i = 0; i < order.Length; i++)
        {
            var header = Headers[order[i]];
            if (recallNumberHeader is not null && header == "RECALL_NUMBER")
            {
                header = recallNumberHeader;
            }

            sheet.Cell(1, firstColumn + i).SetValue(header);
        }

        var rowNumber = 2;
        foreach (var values in Rows)
        {
            for (var i = 0; i < order.Length; i++)
            {
                var cell = sheet.Cell(rowNumber, firstColumn + i);
                switch (values[order[i]])
                {
                    case string text:
                        cell.SetValue(text);
                        break;
                    case int number:
                        cell.SetValue(number);
                        break;
                    case DateTime date:
                        cell.SetValue(date);
                        break;
                }
            }

            rowNumber++;
        }

        if (leadingUnnamedColumn)
        {
            // The real file has 10 rows holding nothing but the unnamed first column.
            sheet.Cell(rowNumber, 1).SetValue(7);
        }

        workbook.SaveAs(path);
        return path;
    }

    private async Task<List<Notice>> ImportAsync(string datasetPath, SqliteConnection? connection = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Seed:DatasetPath"] = datasetPath })
            .Build());
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connection ?? _connection));
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment
        {
            EnvironmentName = Environments.Development,
            ContentRootPath = AppContext.BaseDirectory,
        });
        services.AddScoped<NoticeImporter>();

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.MigrateAsync();

        await scope.ServiceProvider.GetRequiredService<NoticeImporter>().ImportAsync();

        return await db.Notices.AsNoTracking().ToListAsync();
    }
}
