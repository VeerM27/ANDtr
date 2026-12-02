using ANDtr.Web.Data;
using ANDtr.Web.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Tests;

// Checks SharedReviewService against the acceptance criteria for C3 (comment on a shared review).
public sealed class SharedReviewServiceTests : IDisposable
{
    private const string Employee = "employee-1";
    private const string Customer = "customer-a";
    private const string OtherCustomer = "customer-b";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly int _orgA;
    private readonly int _orgB;
    private readonly int _reviewId;
    private readonly int _reviewNoticeId;

    // each test gets one employee review with one notice, shared with organisation A
    public SharedReviewServiceTests()
    {
        _connection.Open();

        using var db = CreateContext();
        db.Database.EnsureCreated();

        var orgA = new CustomerOrganisation { Name = "Hospital A" };
        var orgB = new CustomerOrganisation { Name = "Hospital B" };
        db.CustomerOrganisations.AddRange(orgA, orgB);
        db.SaveChanges();

        db.Users.AddRange(
            new ApplicationUser { Id = Employee, UserName = "employee@test.local" },
            new ApplicationUser { Id = Customer, UserName = "customer-a@test.local", OrganisationId = orgA.Id },
            new ApplicationUser { Id = OtherCustomer, UserName = "customer-b@test.local", OrganisationId = orgB.Id });

        var notice = new Notice
        {
            RecallNumber = "Z-0001-2024",
            ProductCode = "AAA",
            ProductCodeName = "VENTILATOR, CONTINUOUS",
            ProductDescription = "Model 100 ventilator",
            FirmName = "Example Medical",
            ManufacturerRecallReason = "Alarm may not sound",
            CenterClassificationDate = new DateOnly(2024, 1, 15),
            RegulationNumber = "868.5895",
            RecallClass = 2
        };
        var review = new RiskReview
        {
            Name = "Ventilator risks",
            OwnerId = Employee,
            CreatedAt = DateTime.UtcNow,
            OrganisationId = orgA.Id,
            SharedAt = DateTime.UtcNow
        };
        db.Notices.Add(notice);
        db.RiskReviews.Add(review);
        db.SaveChanges();

        var reviewNotice = new ReviewNotice { RiskReviewId = review.Id, NoticeId = notice.Id, AddedAt = DateTime.UtcNow };
        db.ReviewNotices.Add(reviewNotice);
        db.SaveChanges();

        _orgA = orgA.Id;
        _orgB = orgB.Id;
        _reviewId = review.Id;
        _reviewNoticeId = reviewNotice.Id;
    }

    public void Dispose() => _connection.Dispose();

    // criterion 1: a comment on the review as a whole
    [Fact]
    public async Task Customer_CanCommentOnTheWholeReview()
    {
        var added = await NewService().AddCustomerCommentAsync(_reviewId, null, "Does this affect our model?", Customer, _orgA);
        var review = await NewService().GetSharedReviewAsync(_reviewId, _orgA);

        Assert.True(added);
        var comment = Assert.Single(review!.Comments);
        Assert.Null(comment.ReviewNoticeId);
        Assert.Equal("Does this affect our model?", comment.Body);
    }

    // criterion 1: a comment on a single notice in the review
    [Fact]
    public async Task Customer_CanCommentOnOneNotice()
    {
        var added = await NewService().AddCustomerCommentAsync(_reviewId, _reviewNoticeId, "Is this recall still open?", Customer, _orgA);
        var review = await NewService().GetSharedReviewAsync(_reviewId, _orgA);

        Assert.True(added);
        var comment = Assert.Single(review!.Comments);
        Assert.Equal(_reviewNoticeId, comment.ReviewNoticeId);
    }

    // security: a review not shared with your organisation can't be seen or commented on
    [Fact]
    public async Task OtherOrganisation_CannotSeeOrCommentOnTheReview()
    {
        var added = await NewService().AddCustomerCommentAsync(_reviewId, null, "Hello", OtherCustomer, _orgB);
        var review = await NewService().GetSharedReviewAsync(_reviewId, _orgB);

        Assert.False(added);
        Assert.Null(review);
    }

    [Fact]
    public async Task EmptyComment_IsRefused()
    {
        var added = await NewService().AddCustomerCommentAsync(_reviewId, null, "   ", Customer, _orgA);

        Assert.False(added);
    }

    // internal notes stay hidden from the customer
    [Fact]
    public async Task InternalComments_AreHiddenFromTheCustomer()
    {
        await using (var db = CreateContext())
        {
            db.Comments.Add(new Comment
            {
                RiskReviewId = _reviewId,
                AuthorId = Employee,
                Body = "Internal note",
                IsInternal = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var review = await NewService().GetSharedReviewAsync(_reviewId, _orgA);

        Assert.Empty(review!.Comments);
    }

    // criterion 2: a customer question is flagged until the employee replies
    [Fact]
    public async Task CustomerQuestion_IsUnansweredUntilTheEmployeeReplies()
    {
        await NewService().AddCustomerCommentAsync(_reviewId, null, "Does this affect us?", Customer, _orgA);
        var before = await NewService().GetReviewIdsWithUnansweredQuestionsAsync(Employee);

        await NewService().AddEmployeeReplyAsync(_reviewId, "Yes, but only model 100.", Employee);
        var after = await NewService().GetReviewIdsWithUnansweredQuestionsAsync(Employee);

        Assert.Contains(_reviewId, before);
        Assert.DoesNotContain(_reviewId, after);
    }

    // sharing makes the review visible to that organisation
    [Fact]
    public async Task ShareAsync_MakesTheReviewVisibleToThatOrganisation()
    {
        var shared = await NewService().ShareAsync(_reviewId, _orgB, Employee);
        var reviews = await NewService().GetSharedReviewsAsync(_orgB);

        Assert.True(shared);
        Assert.Single(reviews);
    }

    private ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);

    // a new service with its own DbContext, the same way each web request gets its own
    private SharedReviewService NewService() => new(CreateContext());
}
