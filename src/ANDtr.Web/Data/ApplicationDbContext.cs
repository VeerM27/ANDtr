using ANDtr.Web.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

// The app's database. Identity tables come from IdentityDbContext, our own entities are below.
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Notice> Notices => Set<Notice>();

    public DbSet<CustomerOrganisation> CustomerOrganisations => Set<CustomerOrganisation>();

    public DbSet<RiskReview> RiskReviews => Set<RiskReview>();

    public DbSet<ReviewNotice> ReviewNotices => Set<ReviewNotice>();

    public DbSet<Comment> Comments => Set<Comment>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // a customer belongs to one organisation, and deleting the organisation must not take its users with it
        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(u => u.IsActive).HasDefaultValue(true);

            entity.HasOne(u => u.Organisation)
                .WithMany(o => o.Users)
                .HasForeignKey(u => u.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CustomerOrganisation>(entity =>
        {
            entity.Property(o => o.Name).IsRequired();
        });

        builder.Entity<Notice>(entity =>
        {
            entity.Property(n => n.ProductCode).IsRequired();
            entity.Property(n => n.ProductCodeName).IsRequired();
            entity.Property(n => n.RegulationNumber).IsRequired();
            entity.Property(n => n.RecallNumber).IsRequired();
            entity.Property(n => n.ProductDescription).IsRequired();
            entity.Property(n => n.FirmName).IsRequired();
            entity.Property(n => n.ManufacturerRecallReason).IsRequired();

            // a recall can appear under two product codes, so the key is both
            entity.HasIndex(n => n.RecallNumber);
            entity.HasIndex(n => new { n.RecallNumber, n.ProductCode }).IsUnique();
        });

        // the owning employee and the customer organisation are both kept, even if a review goes
        builder.Entity<RiskReview>(entity =>
        {
            entity.Property(r => r.Name).IsRequired();
            entity.Property(r => r.OwnerId).IsRequired();

            entity.HasOne(r => r.Owner)
                .WithMany()
                .HasForeignKey(r => r.OwnerId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.Organisation)
                .WithMany(o => o.RiskReviews)
                .HasForeignKey(r => r.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ReviewNotice>(entity =>
        {
            // can't add the same notice to a review twice
            entity.HasIndex(rn => new { rn.RiskReviewId, rn.NoticeId }).IsUnique();

            entity.HasOne(rn => rn.RiskReview)
                .WithMany(r => r.ReviewNotices)
                .HasForeignKey(rn => rn.RiskReviewId)
                .OnDelete(DeleteBehavior.Cascade);

            // notices are dataset rows, deleting a review must never touch them
            entity.HasOne(rn => rn.Notice)
                .WithMany(n => n.ReviewNotices)
                .HasForeignKey(rn => rn.NoticeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Comment>(entity =>
        {
            entity.Property(c => c.AuthorId).IsRequired();
            entity.Property(c => c.Body).IsRequired();

            // comments are always listed per review, so index that
            entity.HasIndex(c => c.RiskReviewId);

            // delete a review or one of its notices and the comments go too
            entity.HasOne(c => c.RiskReview)
                .WithMany(r => r.Comments)
                .HasForeignKey(c => c.RiskReviewId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(c => c.ReviewNotice)
                .WithMany(rn => rn.Comments)
                .HasForeignKey(c => c.ReviewNoticeId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(c => c.Author)
                .WithMany()
                .HasForeignKey(c => c.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Notification>(entity =>
        {
            entity.Property(n => n.UserId).IsRequired();
            entity.Property(n => n.Message).IsRequired();

            entity.HasOne(n => n.User)
                .WithMany()
                .HasForeignKey(n => n.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // no point keeping a notification about a review that's gone
            entity.HasOne(n => n.RiskReview)
                .WithMany(r => r.Notifications)
                .HasForeignKey(n => n.RiskReviewId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ActivityLog>(entity =>
        {
            entity.Property(a => a.UserId).IsRequired();
            // stored as the name, so it still reads in sqlite3
            entity.Property(a => a.Action).IsRequired().HasConversion<string>();
            entity.Property(a => a.Details).HasMaxLength(ActivityLogger.MaxDetailsLength);

            // the log page lists newest first and filters by date
            entity.HasIndex(a => a.CreatedAt);

            entity.HasOne(a => a.User)
                .WithMany()
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // the log outlives the review, so the id is just nulled out
            entity.HasOne(a => a.RiskReview)
                .WithMany(r => r.ActivityLogs)
                .HasForeignKey(a => a.RiskReviewId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
