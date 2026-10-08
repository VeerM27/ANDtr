namespace ANDtr.Web.Models;

// A customer company. Reviews are shared with the organisation, not with one person.
public class CustomerOrganisation
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public ICollection<ApplicationUser> Users { get; set; } = [];

    public ICollection<RiskReview> RiskReviews { get; set; } = [];
}
