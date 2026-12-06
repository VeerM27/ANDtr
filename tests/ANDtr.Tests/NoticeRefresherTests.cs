using System.IO.Compression;
using System.Text;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace ANDtr.Tests;

// Refreshing the notices from a new file: what counts as added, updated, unchanged and not in file,
// and that a bad file changes nothing.
public sealed class NoticeRefresherTests : IDisposable
{
    private const string AdminId = "admin-1";

    private static readonly string[] Headers =
    [
        "PRODUCT_CODE", "PRODUCT_CODE_NAME", "REGULATION_NUMBER", "WEB_ADDRESS", "RECALL_NUMBER",
        "PRODUCT_DESCRIPTION", "TRADE_NAME", "RECALL_CLASS", "CENTER_CLASSIFICATION_DT",
        "POSTED_INTERNET_DT", "TERMINATION_DT", "FEI_NUMBER", "FIRM_NAME", "MANUFACTURER_RECALL_REASON",
    ];

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public NoticeRefresherTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task RefreshAsync_OnEmptyDatabase_AddsEveryNotice()
    {
        await using var db = await NewDatabaseAsync();

        var result = await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT"), Row("Z-1", "FRN"), Row("Z-2", "LZG")), "a.xlsx", AdminId);

        Assert.Null(result.Error);
        Assert.Equal((3, 0, 0, 0), Counts(result));
        Assert.Equal(3, await NewContext().Notices.CountAsync());
    }

    [Fact]
    public async Task RefreshAsync_SameFileTwice_SecondRunIsAllUnchanged()
    {
        // the rows carry a line break and trailing spaces, so this also checks the text is cleaned
        // the same way both times
        await using var db = await NewDatabaseAsync();
        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT"), Row("Z-2", "LZG")), "a.xlsx", AdminId);

        await using var second = NewContext();
        var result = await Refresher(second).RefreshAsync(Workbook(Row("Z-1", "MNT"), Row("Z-2", "LZG")), "a.xlsx", AdminId);

        Assert.Equal((0, 0, 2, 0), Counts(result));
    }

    [Fact]
    public async Task RefreshAsync_ChangedField_CountsUpdatedAndKeepsTheSameId()
    {
        await using var db = await NewDatabaseAsync();
        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT"), Row("Z-2", "LZG")), "a.xlsx", AdminId);
        var idBefore = await NewContext().Notices.Where(n => n.RecallNumber == "Z-1").Select(n => n.Id).SingleAsync();

        await using var second = NewContext();
        var result = await Refresher(second).RefreshAsync(
            Workbook(Row("Z-1", "MNT", firm: "Acme Devices Ltd"), Row("Z-2", "LZG")), "b.xlsx", AdminId);

        Assert.Equal((0, 1, 1, 0), Counts(result));
        var notice = await NewContext().Notices.SingleAsync(n => n.RecallNumber == "Z-1");
        Assert.Equal(idBefore, notice.Id);
        Assert.Equal("Acme Devices Ltd", notice.FirmName);
    }

    [Fact]
    public async Task RefreshAsync_RowMissingFromFile_KeepsTheNoticeAndCountsNotInFile()
    {
        await using var db = await NewDatabaseAsync();
        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT"), Row("Z-2", "LZG")), "a.xlsx", AdminId);

        await using var second = NewContext();
        var result = await Refresher(second).RefreshAsync(Workbook(Row("Z-1", "MNT"), Row("Z-3", "FRN")), "b.xlsx", AdminId);

        Assert.Equal((1, 0, 1, 1), Counts(result));
        Assert.True(await NewContext().Notices.AnyAsync(n => n.RecallNumber == "Z-2"));
        Assert.Equal(3, await NewContext().Notices.CountAsync());
    }

    [Fact]
    public async Task RefreshAsync_NoticeInAReview_ReviewNoticeAndCommentSurvive()
    {
        await using var db = await NewDatabaseAsync();
        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT"), Row("Z-2", "LZG")), "a.xlsx", AdminId);
        var (changedId, droppedId) = await AddToReviewAsync("Z-1", "Z-2");

        // Z-1 changes and Z-2 isn't in the new file at all
        await using var second = NewContext();
        var result = await Refresher(second).RefreshAsync(Workbook(Row("Z-1", "MNT", firm: "Renamed Inc")), "b.xlsx", AdminId);

        Assert.Equal((0, 1, 0, 1), Counts(result));
        await using var check = NewContext();
        var noticeIds = await check.ReviewNotices.Select(rn => rn.NoticeId).OrderBy(id => id).ToListAsync();
        Assert.Equal([changedId, droppedId], noticeIds);
        Assert.Equal(2, await check.Comments.CountAsync());
        Assert.Equal("Renamed Inc", (await check.Notices.SingleAsync(n => n.Id == changedId)).FirmName);
    }

    [Fact]
    public async Task RefreshAsync_MissingRequiredColumn_FailsNamingTheColumnAndChangesNothing()
    {
        await using var db = await NewDatabaseAsync();
        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT")), "a.xlsx", AdminId);

        await using var second = NewContext();
        var result = await Refresher(second).RefreshAsync(
            Workbook([Row("Z-1", "MNT", firm: "Changed"), Row("Z-9", "LZG")], leaveOut: ["RECALL_NUMBER"]), "b.xlsx", AdminId);

        Assert.Equal("Missing column: RECALL_NUMBER. Nothing has been changed.", result.Error);
        await AssertUnchangedAsync(expectedNotices: 1, expectedLogRows: 1);
    }

    [Fact]
    public async Task RefreshAsync_TwoMissingRequiredColumns_NamesBoth()
    {
        await using var db = await NewDatabaseAsync();

        var result = await Refresher(db).RefreshAsync(
            Workbook([Row("Z-1", "MNT")], leaveOut: ["RECALL_NUMBER", "RECALL_CLASS"]), "b.xlsx", AdminId);

        Assert.Equal("Missing columns: RECALL_NUMBER, RECALL_CLASS. Nothing has been changed.", result.Error);
    }

    [Theory]
    [InlineData("text")]
    [InlineData("zip")]
    public async Task RefreshAsync_NotAnExcelFile_FailsAndChangesNothing(string kind)
    {
        await using var db = await NewDatabaseAsync();
        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT")), "a.xlsx", AdminId);

        await using var second = NewContext();
        var result = await Refresher(second).RefreshAsync(kind == "zip" ? EmptyZip() : PlainText(), "b.xlsx", AdminId);

        Assert.Equal("This file can't be opened as an Excel .xlsx file. Nothing has been changed.", result.Error);
        await AssertUnchangedAsync(expectedNotices: 1, expectedLogRows: 1);
    }

    [Fact]
    public async Task RefreshAsync_DuplicateKeyInFile_FailsNamingTheKey()
    {
        await using var db = await NewDatabaseAsync();

        var result = await Refresher(db).RefreshAsync(
            Workbook(Row("Z-1", "MNT"), Row("Z-1", "MNT", firm: "Other"), Row("Z-1", "FRN")), "a.xlsx", AdminId);

        Assert.Equal("These notices appear more than once in the file: Z-1 (MNT). Nothing has been changed.", result.Error);
        await AssertUnchangedAsync(expectedNotices: 0, expectedLogRows: 0);
    }

    [Fact]
    public async Task RefreshAsync_FileWithNoNotices_Fails()
    {
        await using var db = await NewDatabaseAsync();

        var result = await Refresher(db).RefreshAsync(Workbook(), "a.xlsx", AdminId);

        Assert.Equal("No notices could be read from this file. Nothing has been changed.", result.Error);
        await AssertUnchangedAsync(expectedNotices: 0, expectedLogRows: 0);
    }

    [Fact]
    public async Task RefreshAsync_MissingOptionalColumn_WarnsNamingIt()
    {
        await using var db = await NewDatabaseAsync();

        var result = await Refresher(db).RefreshAsync(Workbook([Row("Z-1", "MNT")], leaveOut: ["WEB_ADDRESS"]), "a.xlsx", AdminId);

        Assert.Equal(["This file has no WEB_ADDRESS column, so that field is left as it is."], result.Warnings);
    }

    // rows 3 and 4 of the sheet have a recall class that isn't a number
    [Theory]
    [InlineData(1, "1 row was skipped because its recall class or classification date couldn't be read (row 3).")]
    [InlineData(2, "2 rows were skipped because their recall class or classification date couldn't be read (rows 3, 4).")]
    public async Task RefreshAsync_SkippedRows_WarningMatchesTheCount(int skipped, string expected)
    {
        await using var db = await NewDatabaseAsync();
        var rows = new List<object?[]> { Row("Z-1", "MNT") };
        for (var i = 0; i < skipped; i++)
        {
            var bad = Row($"Z-{i + 2}", "MNT");
            bad[7] = "not a class";
            rows.Add(bad);
        }

        var result = await Refresher(db).RefreshAsync(Workbook([.. rows]), "a.xlsx", AdminId);

        Assert.Equal([expected], result.Warnings);
    }

    [Fact]
    public async Task RefreshAsync_MissingOptionalColumn_KeepsExistingValue()
    {
        await using var db = await NewDatabaseAsync();
        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT", web: "https://example.test/recall/1")), "a.xlsx", AdminId);

        await using var second = NewContext();
        var result = await Refresher(second).RefreshAsync(Workbook([Row("Z-1", "MNT")], leaveOut: ["WEB_ADDRESS"]), "b.xlsx", AdminId);

        Assert.Equal((0, 0, 1, 0), Counts(result));
        Assert.Equal("https://example.test/recall/1", (await NewContext().Notices.SingleAsync()).WebAddress);
    }

    [Fact]
    public async Task RefreshAsync_RequiredColumnsOnly_KeepsEveryOtherField()
    {
        // every optional column missing at once, so each one needs its property in the refresher's map
        await using var db = await NewDatabaseAsync();
        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT")), "a.xlsx", AdminId);
        var optional = Headers.Except(["PRODUCT_CODE", "RECALL_NUMBER", "RECALL_CLASS", "CENTER_CLASSIFICATION_DT"]).ToArray();

        await using var second = NewContext();
        var result = await Refresher(second).RefreshAsync(Workbook([Row("Z-1", "MNT")], leaveOut: optional), "b.xlsx", AdminId);

        Assert.Equal((0, 0, 1, 0), Counts(result));
        Assert.Equal(10, result.Warnings.Count);
        var notice = await NewContext().Notices.SingleAsync();
        Assert.Equal("Acme Devices Inc", notice.FirmName);
        Assert.Equal("Pump model A1. Second line.", notice.ProductDescription);
        Assert.Equal(new DateOnly(2025, 4, 2), notice.PostedInternetDate);
    }

    [Fact]
    public async Task RefreshAsync_Success_WritesOneActivityLogRow()
    {
        await using var db = await NewDatabaseAsync();

        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT"), Row("Z-2", "LZG")), "FDAdataset-v2.xlsx", AdminId);

        var log = await NewContext().ActivityLogs.SingleAsync();
        Assert.Equal(ActivityAction.DatasetRefreshed, log.Action);
        Assert.Equal("From FDAdataset-v2.xlsx: 2 added, 0 updated, 0 unchanged, 0 not in file", log.Details);
        Assert.Equal(AdminId, log.UserId);
        Assert.Null(log.RiskReviewId);
    }

    [Fact]
    public async Task CheckAsync_ReturnsCountsButChangesNothing()
    {
        await using var db = await NewDatabaseAsync();
        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT"), Row("Z-2", "LZG")), "a.xlsx", AdminId);

        await using var second = NewContext();
        var refresher = Refresher(second);
        var result = await refresher.CheckAsync(Workbook(Row("Z-1", "MNT", firm: "Changed"), Row("Z-3", "FRN")));
        await second.SaveChangesAsync();

        Assert.Equal((1, 1, 0, 1), Counts(result));
        await AssertUnchangedAsync(expectedNotices: 2, expectedLogRows: 1);
        Assert.Equal("Acme Devices Inc", (await NewContext().Notices.SingleAsync(n => n.RecallNumber == "Z-1")).FirmName);
    }

    [Fact]
    public async Task GetStatusAsync_BeforeAnyRefresh_HasNoLastRefresh()
    {
        await using var db = await NewDatabaseAsync();

        var status = await Refresher(db).GetStatusAsync();

        Assert.Equal(new DatasetStatus(0, null, null, null), status);
    }

    [Fact]
    public async Task GetStatusAsync_AfterRefresh_ReturnsWhenAndWho()
    {
        await using var db = await NewDatabaseAsync();
        var before = DateTime.UtcNow.AddSeconds(-1);
        await Refresher(db).RefreshAsync(Workbook(Row("Z-1", "MNT")), "a.xlsx", AdminId);

        var status = await Refresher(NewContext()).GetStatusAsync();

        Assert.Equal(1, status.NoticeCount);
        Assert.Equal("admin@andtr.local", status.LastRefreshedBy);
        Assert.Equal(DateTimeKind.Utc, status.LastRefreshedAt?.Kind);
        Assert.InRange(status.LastRefreshedAt!.Value, before, DateTime.UtcNow.AddSeconds(1));
        Assert.StartsWith("From a.xlsx", status.LastRefreshSummary);
    }

    private static (int Added, int Updated, int Unchanged, int NotInFile) Counts(RefreshResult result) =>
        (result.Added, result.Updated, result.Unchanged, result.NotInFile);

    // Values in Headers order. The description has a line break and trailing spaces like the real file.
    private static object?[] Row(string recallNumber, string productCode, string firm = "Acme Devices Inc", string? web = null) =>
    [
        productCode, "Infusion Pump", "880.5725", web, recallNumber, "Pump model A1.\r\nSecond line.  ",
        "PumpMaster", 2, new DateTime(2025, 3, 14), "04/02/2025", null, "3001234567", firm, "Battery may fail",
    ];

    private static MemoryStream Workbook(params object?[][] rows) => Workbook(rows, leaveOut: []);

    private static MemoryStream Workbook(object?[][] rows, string[] leaveOut)
    {
        var columns = Enumerable.Range(0, Headers.Length).Where(i => !leaveOut.Contains(Headers[i])).ToArray();

        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Sheet1");

        for (var c = 0; c < columns.Length; c++)
        {
            sheet.Cell(1, c + 1).SetValue(Headers[columns[c]]);
            for (var r = 0; r < rows.Length; r++)
            {
                var cell = sheet.Cell(r + 2, c + 1);
                switch (rows[r][columns[c]])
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
        }

        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    private static MemoryStream PlainText() => new(Encoding.UTF8.GetBytes("RECALL_NUMBER,PRODUCT_CODE\nZ-1,MNT\n"));

    // a real zip, just not a spreadsheet
    private static MemoryStream EmptyZip()
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("notes.txt").Open());
            writer.Write("not a workbook");
        }

        stream.Position = 0;
        return stream;
    }

    // a review holding both notices, with a comment on each
    private async Task<(int First, int Second)> AddToReviewAsync(string firstRecall, string secondRecall)
    {
        await using var db = NewContext();
        var first = await db.Notices.SingleAsync(n => n.RecallNumber == firstRecall);
        var second = await db.Notices.SingleAsync(n => n.RecallNumber == secondRecall);

        var review = new RiskReview { Name = "Pumps", OwnerId = AdminId, CreatedAt = DateTime.UtcNow };
        foreach (var notice in new[] { first, second })
        {
            var reviewNotice = new ReviewNotice { Notice = notice, AddedAt = DateTime.UtcNow };
            review.ReviewNotices.Add(reviewNotice);
            review.Comments.Add(new Comment { ReviewNotice = reviewNotice, AuthorId = AdminId, Body = "Check this", CreatedAt = DateTime.UtcNow });
        }

        db.RiskReviews.Add(review);
        await db.SaveChangesAsync();
        return (first.Id, second.Id);
    }

    private async Task AssertUnchangedAsync(int expectedNotices, int expectedLogRows)
    {
        await using var db = NewContext();
        Assert.Equal(expectedNotices, await db.Notices.CountAsync());
        Assert.Equal(expectedLogRows, await db.ActivityLogs.CountAsync());
    }

    private static NoticeRefresher Refresher(ApplicationDbContext db) => new(db, new ActivityLogger(db), NullLogger<NoticeRefresher>.Instance);

    private ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);

    // the admin has to exist, because ActivityLog.UserId is a foreign key
    private async Task<ApplicationDbContext> NewDatabaseAsync()
    {
        var db = NewContext();
        await db.Database.MigrateAsync();
        db.Users.Add(new ApplicationUser { Id = AdminId, UserName = "admin@andtr.local", Email = "admin@andtr.local" });
        await db.SaveChangesAsync();
        return db;
    }
}
