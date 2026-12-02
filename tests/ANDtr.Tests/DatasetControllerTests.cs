using System.Security.Claims;
using ANDtr.Web.Areas.Admin.Controllers;
using ANDtr.Web.Areas.Admin.Models;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace ANDtr.Tests;

// The upload checks and the Check, Apply and Cancel steps on the Admin dataset page.
public sealed class DatasetControllerTests : IDisposable
{
    private const string AdminId = "admin-1";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DirectoryInfo _uploads = Directory.CreateTempSubdirectory("andtr-uploads-");

    public DatasetControllerTests() => _connection.Open();

    public void Dispose()
    {
        _connection.Dispose();
        _uploads.Delete(recursive: true);
    }

    [Fact]
    public async Task Check_NoFile_ShowsError()
    {
        var controller = await NewControllerAsync();

        var result = await controller.Check(null);

        Assert.Equal("Choose a dataset file to check.", ModelOf(result).Error);
    }

    [Fact]
    public async Task Check_NotXlsx_ShowsErrorAndKeepsNoFile()
    {
        var controller = await NewControllerAsync();

        var result = await controller.Check(Upload(Workbook(), "notices.csv"));

        Assert.Equal("Only .xlsx files can be used. Nothing has been changed.", ModelOf(result).Error);
        Assert.Empty(_uploads.GetFiles());
    }

    [Fact]
    public async Task Check_OverSizeLimit_ShowsError()
    {
        var controller = await NewControllerAsync();
        var big = new MemoryStream(new byte[DatasetController.MaxUploadBytes + 1]);

        var result = await controller.Check(Upload(big, "big.xlsx"));

        Assert.Equal("That file is over the 5 MB limit. Nothing has been changed.", ModelOf(result).Error);
        Assert.Empty(_uploads.GetFiles());
    }

    [Fact]
    public async Task Check_BadFile_ShowsTheRefresherErrorAndKeepsNoFile()
    {
        var controller = await NewControllerAsync();

        var result = await controller.Check(Upload(Workbook(recallNumberHeader: "RECALL ID"), "renamed.xlsx"));

        Assert.Equal("Missing column: RECALL_NUMBER. Nothing has been changed.", ModelOf(result).Error);
        Assert.Empty(_uploads.GetFiles());
    }

    [Fact]
    public async Task Check_GoodFile_ShowsPreviewAndKeepsTheFile()
    {
        var controller = await NewControllerAsync();

        var model = ModelOf(await controller.Check(Upload(Workbook(), @"C:\Users\someone\FDAdataset-v2.xlsx")));

        Assert.Null(model.Error);
        Assert.Equal("FDAdataset-v2.xlsx", model.FileName);
        Assert.Equal(1, model.Preview?.Added);
        Assert.NotNull(model.Token);
        Assert.Single(_uploads.GetFiles());
        Assert.Equal(0, await NewContext().Notices.CountAsync());
    }

    [Fact]
    public async Task Apply_AfterCheck_RefreshesDeletesTheFileAndRedirects()
    {
        var controller = await NewControllerAsync();
        var model = ModelOf(await controller.Check(Upload(Workbook(), "FDAdataset-v2.xlsx")));

        var result = await controller.Apply(model.Token!.Value, model.FileName);

        Assert.Equal(nameof(DatasetController.Index), Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Empty(_uploads.GetFiles());
        Assert.Equal(1, await NewContext().Notices.CountAsync());
        Assert.StartsWith("From FDAdataset-v2.xlsx", (await NewContext().ActivityLogs.SingleAsync()).Details);
    }

    [Fact]
    public async Task Apply_ExpiredToken_ShowsExpiredErrorAndChangesNothing()
    {
        var controller = await NewControllerAsync();

        var result = await controller.Apply(Guid.NewGuid(), "FDAdataset-v2.xlsx");

        Assert.Equal("That checked file has expired, please check it again. Nothing has been changed.", ModelOf(result).Error);
        Assert.Equal(0, await NewContext().ActivityLogs.CountAsync());
    }

    [Fact]
    public async Task Cancel_DeletesTheTempFile()
    {
        var controller = await NewControllerAsync();
        var model = ModelOf(await controller.Check(Upload(Workbook(), "FDAdataset-v2.xlsx")));

        var result = controller.Cancel(model.Token!.Value);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Empty(_uploads.GetFiles());
        Assert.Equal(0, await NewContext().Notices.CountAsync());
    }

    private static DatasetPageModel ModelOf(IActionResult result) =>
        Assert.IsType<DatasetPageModel>(Assert.IsType<ViewResult>(result).Model);

    private static FormFile Upload(Stream content, string fileName) =>
        new(content, 0, content.Length, "file", fileName);

    // one notice, required columns only
    private static MemoryStream Workbook(string recallNumberHeader = "RECALL_NUMBER")
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Sheet1");
        string[] headers = ["PRODUCT_CODE", recallNumberHeader, "RECALL_CLASS", "CENTER_CLASSIFICATION_DT"];
        for (var i = 0; i < headers.Length; i++)
        {
            sheet.Cell(1, i + 1).SetValue(headers[i]);
        }

        sheet.Cell(2, 1).SetValue("MNT");
        sheet.Cell(2, 2).SetValue("Z-1234-2025");
        sheet.Cell(2, 3).SetValue(2);
        sheet.Cell(2, 4).SetValue(new DateTime(2025, 3, 14));

        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    private ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);

    // a signed-in admin, with TempData so Apply's redirect works
    private async Task<DatasetController> NewControllerAsync()
    {
        var db = NewContext();
        await db.Database.MigrateAsync();
        db.Users.Add(new ApplicationUser { Id = AdminId, UserName = "admin@andtr.local", Email = "admin@andtr.local" });
        await db.SaveChangesAsync();

        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, AdminId)], "Test")),
        };

        return new DatasetController(
            new NoticeRefresher(db, new ActivityLogger(db), NullLogger<NoticeRefresher>.Instance),
            new DatasetUploadStore(_uploads.FullName))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new InMemoryTempDataProvider()),
        };
    }

    private sealed class InMemoryTempDataProvider : ITempDataProvider
    {
        private IDictionary<string, object> _values = new Dictionary<string, object>();

        public IDictionary<string, object> LoadTempData(HttpContext context) => _values;

        public void SaveTempData(HttpContext context, IDictionary<string, object> values) => _values = values;
    }
}
