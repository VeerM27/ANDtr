using System.Net;
using ANDtr.Web.Controllers;
using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ANDtr.Tests;

// The FDA link route: redirect when the dataset gave us an address, placeholder page when it didn't.
public sealed class NoticesControllerTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public NoticesControllerTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task FdaPage_WhenNoticeHasAWebAddress_RedirectsToIt()
    {
        await using var db = await NewDatabaseAsync();
        db.Notices.Add(NewNotice("Z-1234-2025", "https://www.accessdata.fda.gov/scripts/cdrh/cfdocs/cfres/res.cfm?id=141378"));
        await db.SaveChangesAsync();

        var result = await new NoticesController(db).FdaPage("Z-1234-2025");

        var redirect = Assert.IsType<RedirectResult>(result);
        Assert.Equal("https://www.accessdata.fda.gov/scripts/cdrh/cfdocs/cfres/res.cfm?id=141378", redirect.Url);
    }

    [Fact]
    public async Task FdaPage_WhenWebAddressIsNull_ShowsThePlaceholderPage()
    {
        await using var db = await NewDatabaseAsync();
        db.Notices.Add(NewNotice("Z-5678-2025", webAddress: null));
        await db.SaveChangesAsync();

        var result = await new NoticesController(db).FdaPage("Z-5678-2025");

        var view = Assert.IsType<ViewResult>(result);
        var notice = Assert.IsType<Notice>(view.Model);
        Assert.Equal("Z-5678-2025", notice.RecallNumber);
        Assert.Equal("Acme Devices Inc", notice.FirmName);
    }

    [Fact]
    public async Task FdaPage_WhenWebAddressIsEmpty_ShowsThePlaceholderPage()
    {
        // rows imported before the column was dropped hold an empty string, not null
        await using var db = await NewDatabaseAsync();
        db.Notices.Add(NewNotice("Z-9999-2025", webAddress: string.Empty));
        await db.SaveChangesAsync();

        var result = await new NoticesController(db).FdaPage("Z-9999-2025");

        Assert.IsType<ViewResult>(result);
    }

    [Fact]
    public async Task FdaPage_WithADuplicatedRecallNumber_UsesTheFirstProductCode()
    {
        // 33 recalls appear under two product codes, and both rows carry the same link
        await using var db = await NewDatabaseAsync();
        db.Notices.Add(NewNotice("Z-1234-2025", null, productCode: "MNT"));
        db.Notices.Add(NewNotice("Z-1234-2025", null, productCode: "FRN"));
        await db.SaveChangesAsync();

        var result = await new NoticesController(db).FdaPage("Z-1234-2025");

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("FRN", Assert.IsType<Notice>(view.Model).ProductCode);
    }

    [Fact]
    public async Task FdaPage_WithAnUnknownRecallNumber_ReturnsNotFound()
    {
        await using var db = await NewDatabaseAsync();

        var result = await new NoticesController(db).FdaPage("Z-0000-2025");

        Assert.IsType<NotFoundResult>(result);
    }

    private static Notice NewNotice(string recallNumber, string? webAddress, string productCode = "MNT") => new()
    {
        ProductCode = productCode,
        ProductCodeName = "Infusion Pump",
        RegulationNumber = "880.5725",
        WebAddress = webAddress,
        RecallNumber = recallNumber,
        ProductDescription = "Pump model A1",
        TradeName = "PumpMaster",
        RecallClass = 2,
        CenterClassificationDate = new DateOnly(2025, 3, 14),
        FirmName = "Acme Devices Inc",
        ManufacturerRecallReason = "Battery may fail",
    };

    private async Task<ApplicationDbContext> NewDatabaseAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options;
        var db = new ApplicationDbContext(options);
        await db.Database.MigrateAsync();
        return db;
    }
}

// Who can reach the route. It isn't one role's page, so it doesn't belong in AuthorizationTests.
public sealed class NoticesAccessTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private const string RecallNumber = "Z-4242-2025";

    [Theory]
    [InlineData(Roles.Employee)]
    [InlineData(Roles.Customer)]
    [InlineData(Roles.Admin)]
    public async Task Get_WithAnySignedInRole_ReturnsOk(string role)
    {
        await EnsureNoticeAsync();
        var client = await factory.CreateSignedInClientAsync(role);

        var response = await client.GetAsync($"/Notices/FdaPage/{RecallNumber}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Get_WhenAnonymous_RedirectsToLogin()
    {
        await EnsureNoticeAsync();
        var client = await factory.CreateAnonymousClientAsync();

        var response = await client.GetAsync($"/Notices/FdaPage/{RecallNumber}");

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Contains("/Identity/Account/Login", response.Headers.Location?.OriginalString);
    }

    // The factory seeds users but no notices, so put in the one row this route needs. A null web
    // address means a pass is the placeholder page rather than a redirect to the FDA.
    private async Task EnsureNoticeAsync()
    {
        await factory.CreateAnonymousClientAsync();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (await db.Notices.AnyAsync(n => n.RecallNumber == RecallNumber))
        {
            return;
        }

        db.Notices.Add(new Notice
        {
            ProductCode = "MNT",
            ProductCodeName = "Infusion Pump",
            RegulationNumber = "880.5725",
            WebAddress = null,
            RecallNumber = RecallNumber,
            ProductDescription = "Pump model A1",
            TradeName = "PumpMaster",
            RecallClass = 2,
            CenterClassificationDate = new DateOnly(2025, 3, 14),
            FirmName = "Acme Devices Inc",
            ManufacturerRecallReason = "Battery may fail",
        });
        await db.SaveChangesAsync();
    }
}
