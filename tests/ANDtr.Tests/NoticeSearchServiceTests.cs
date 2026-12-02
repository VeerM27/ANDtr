using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Tests;

// Checks that NoticeSearchService finds the right notices for a keyword and the filters.
public sealed class NoticeSearchServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    // each test gets a fresh database with the same four notices
    public NoticeSearchServiceTests()
    {
        _connection.Open();

        using var db = CreateContext();
        db.Database.EnsureCreated();
        db.Notices.AddRange(
            CreateNotice("Z-0001-2020", "AAA", "TUBE, TRACHEOSTOMY", "Model 100 tracheostomy tube",
                "Terumo Corp", "Battery may fail", new DateOnly(2020, 3, 1)),
            CreateNotice("Z-0002-2021", "BBB", "GAS-MACHINE, ANESTHESIA", "Model 200 gas machine",
                "Datex-Ohmeda, Inc.", "Software error in the mixer", new DateOnly(2021, 6, 15)),
            CreateNotice("Z-0003-2022", "CCC", "APPARATUS, AUTOTRANSFUSION", "Model 300 autotransfusion unit",
                "Haemonetics", "Tubing leak", new DateOnly(2022, 9, 10)),
            CreateNotice("Z-0004-2020", "DDD", "CUFF, TRACHEAL TUBE", "Model 400 tracheal cuff",
                "Terumo Corp", "Cuff may deflate", new DateOnly(2020, 11, 20)));
        db.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();
    [Fact]
    public async Task SearchAsync_Keyword_RanksNoticesMatchingMoreFieldsFirst()
    {
        // acceptance criterion 2 (relevance ranking):
        // "tube" is in two fields of Z-0001 (product name and description)
        // but only one field of Z-0004 (product name).
        // Z-0004 is newer, but Z-0001 is the better match, so it must come first.
        var results = await SearchAsync(new NoticeSearchCriteria { Keyword = "tube" });

        Assert.Equal(["Z-0001-2020", "Z-0004-2020"], results.Select(n => n.RecallNumber));
    }
    [Fact]
    public async Task SearchAsync_NoCriteria_ReturnsAllNoticesNewestFirst()
    {
        var results = await SearchAsync(new NoticeSearchCriteria());

        Assert.Equal(
            ["Z-0003-2022", "Z-0002-2021", "Z-0004-2020", "Z-0001-2020"],
            results.Select(n => n.RecallNumber));
    }

    [Fact]
    public async Task SearchAsync_KeywordInReason_ReturnsOnlyThatNotice()
    {
        var results = await SearchAsync(new NoticeSearchCriteria { Keyword = "battery" });

        var notice = Assert.Single(results);
        Assert.Equal("Z-0001-2020", notice.RecallNumber);
    }

    [Fact]
    public async Task SearchAsync_KeywordInUpperCase_StillMatches()
    {
        var results = await SearchAsync(new NoticeSearchCriteria { Keyword = "BATTERY" });

        Assert.Single(results);
    }

    [Fact]
    public async Task SearchAsync_LowercaseManufacturer_ReturnsMatchingNotices()
    {
        // this is the bug found in manual testing: "terumo" returned nothing before the fix
        var results = await SearchAsync(new NoticeSearchCriteria { Manufacturer = "terumo" });

        Assert.Equal(2, results.Count);
        Assert.All(results, n => Assert.Equal("Terumo Corp", n.FirmName));
    }

    [Fact]
    public async Task SearchAsync_NoMatch_ReturnsEmptyList()
    {
        var results = await SearchAsync(new NoticeSearchCriteria { Keyword = "zzzzzz" });

        Assert.Empty(results);
    }

    [Fact]
    public async Task SearchAsync_KeywordAndManufacturer_ReturnsOnlyNoticesMatchingBoth()
    {
        var both = await SearchAsync(new NoticeSearchCriteria { Keyword = "battery", Manufacturer = "Terumo" });
        var mismatch = await SearchAsync(new NoticeSearchCriteria { Keyword = "battery", Manufacturer = "Haemonetics" });

        Assert.Single(both);
        Assert.Empty(mismatch);
    }

    [Fact]
    public async Task SearchAsync_ProductFilter_MatchesTheProductName()
    {
        var results = await SearchAsync(new NoticeSearchCriteria { Product = "anesthesia" });

        var notice = Assert.Single(results);
        Assert.Equal("Z-0002-2021", notice.RecallNumber);
    }

    [Fact]
    public async Task SearchAsync_ModelFilter_MatchesTheProductDescription()
    {
        var results = await SearchAsync(new NoticeSearchCriteria { Model = "Model 300" });

        var notice = Assert.Single(results);
        Assert.Equal("Z-0003-2022", notice.RecallNumber);
    }

    [Fact]
    public async Task SearchAsync_DateRange_ReturnsOnlyNoticesInsideTheRange()
    {
        var results = await SearchAsync(new NoticeSearchCriteria
        {
            From = new DateOnly(2020, 1, 1),
            To = new DateOnly(2020, 12, 31)
        });

        Assert.Equal(["Z-0004-2020", "Z-0001-2020"], results.Select(n => n.RecallNumber));
    }

    [Fact]
    public async Task SearchAsync_FromDateAfterToDate_ReturnsEmptyList()
    {
        var results = await SearchAsync(new NoticeSearchCriteria
        {
            From = new DateOnly(2022, 1, 1),
            To = new DateOnly(2020, 1, 1)
        });

        Assert.Empty(results);
    }

    private ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);

    // runs the search the same way the controller does
    private async Task<List<Notice>> SearchAsync(NoticeSearchCriteria criteria)
    {
        await using var db = CreateContext();
        return await new NoticeSearchService(db).SearchAsync(criteria);
    }

    private static Notice CreateNotice(
        string recallNumber,
        string productCode,
        string productCodeName,
        string description,
        string firmName,
        string reason,
        DateOnly classified) => new()
        {
            RecallNumber = recallNumber,
            ProductCode = productCode,
            ProductCodeName = productCodeName,
            ProductDescription = description,
            FirmName = firmName,
            ManufacturerRecallReason = reason,
            CenterClassificationDate = classified,
            RegulationNumber = "868.0000",
            RecallClass = 2
        };
}
