using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Tests;

// Checks RiskReviewService against the acceptance criteria for E3 (create a risk review).
public sealed class RiskReviewServiceTests : IDisposable
{
    private const string Employee = "employee-1";
    private const string OtherEmployee = "employee-2";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly int _openNoticeId;

    // each test gets a fresh database with two employees and two notices
    public RiskReviewServiceTests()
    {
        _connection.Open();

        using var db = CreateContext();
        db.Database.EnsureCreated();

        db.Users.AddRange(
            new ApplicationUser { Id = Employee, UserName = "employee1@test.local" },
            new ApplicationUser { Id = OtherEmployee, UserName = "employee2@test.local" });

        var openNotice = CreateNotice("Z-0001-2024", terminated: null);
        var closedNotice = CreateNotice("Z-0002-2020", terminated: new DateOnly(2021, 5, 1));
        db.Notices.AddRange(openNotice, closedNotice);
        db.SaveChanges();

        _openNoticeId = openNotice.Id;
    }

    public void Dispose() => _connection.Dispose();

    // criterion 1: a review has a name (and belongs to the employee who made it)
    [Fact]
    public async Task CreateAsync_SavesTheNameAndOwner()
    {
        var created = await NewService().CreateAsync("  Ventilator risks  ", Employee);

        var reviews = await NewService().GetReviewsAsync(Employee);

        var review = Assert.Single(reviews);
        Assert.Equal(created.Id, review.Id);
        Assert.Equal("Ventilator risks", review.Name);
        Assert.Equal(Employee, review.OwnerId);
    }

    // criterion 1: the review keeps the notices added to it
    [Fact]
    public async Task AddNoticeAsync_KeepsTheNoticeInTheReview()
    {
        var review = await NewService().CreateAsync("Ventilator risks", Employee);

        var result = await NewService().AddNoticeAsync(review.Id, _openNoticeId, Employee);
        var saved = await NewService().GetReviewAsync(review.Id, Employee);

        Assert.Equal(AddNoticeResult.Added, result);
        var item = Assert.Single(saved!.ReviewNotices);
        Assert.Equal("Z-0001-2024", item.Notice!.RecallNumber);
    }

    // criterion 2: a notice can only be added to the same review once
    [Fact]
    public async Task AddNoticeAsync_SameNoticeTwice_IsOnlyAddedOnce()
    {
        var review = await NewService().CreateAsync("Ventilator risks", Employee);

        var first = await NewService().AddNoticeAsync(review.Id, _openNoticeId, Employee);
        var second = await NewService().AddNoticeAsync(review.Id, _openNoticeId, Employee);
        var saved = await NewService().GetReviewAsync(review.Id, Employee);

        Assert.Equal(AddNoticeResult.Added, first);
        Assert.Equal(AddNoticeResult.AlreadyInReview, second);
        Assert.Single(saved!.ReviewNotices);
    }

    // security: an employee can't add notices to someone else's review
    [Fact]
    public async Task AddNoticeAsync_ToAnotherEmployeesReview_IsRefused()
    {
        var review = await NewService().CreateAsync("Ventilator risks", Employee);

        var result = await NewService().AddNoticeAsync(review.Id, _openNoticeId, OtherEmployee);
        var saved = await NewService().GetReviewAsync(review.Id, Employee);

        Assert.Equal(AddNoticeResult.NotFound, result);
        Assert.Empty(saved!.ReviewNotices);
    }

    [Fact]
    public async Task AddNoticeAsync_NoticeThatDoesNotExist_ReturnsNotFound()
    {
        var review = await NewService().CreateAsync("Ventilator risks", Employee);

        // there is no notice with id 999
        var result = await NewService().AddNoticeAsync(review.Id, 999, Employee);

        Assert.Equal(AddNoticeResult.NotFound, result);
    }

    // security: an employee can't see someone else's reviews
    [Fact]
    public async Task Reviews_AreOnlyVisibleToTheirOwner()
    {
        var review = await NewService().CreateAsync("Ventilator risks", Employee);

        var othersList = await NewService().GetReviewsAsync(OtherEmployee);
        var othersView = await NewService().GetReviewAsync(review.Id, OtherEmployee);

        Assert.Empty(othersList);
        Assert.Null(othersView);
    }

    // criterion 3: open recalls (no termination date) are flagged
    [Fact]
    public void IsOpenRecall_IsTrueOnlyWithoutATerminationDate()
    {
        Assert.True(RiskReviewService.IsOpenRecall(CreateNotice("Z-0003-2024", terminated: null)));
        Assert.False(RiskReviewService.IsOpenRecall(CreateNotice("Z-0004-2020", terminated: new DateOnly(2021, 1, 1))));
    }

    private ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);

    // a new service with its own DbContext, the same way each web request gets its own
    private RiskReviewService NewService() => new(CreateContext());

    private static Notice CreateNotice(string recallNumber, DateOnly? terminated) => new()
    {
        RecallNumber = recallNumber,
        ProductCode = "AAA",
        ProductCodeName = "VENTILATOR, CONTINUOUS",
        ProductDescription = "Model 100 ventilator",
        FirmName = "Example Medical",
        ManufacturerRecallReason = "Alarm may not sound",
        CenterClassificationDate = new DateOnly(2024, 1, 15),
        TerminationDate = terminated,
        RegulationNumber = "868.5895",
        RecallClass = 2
    };
}
