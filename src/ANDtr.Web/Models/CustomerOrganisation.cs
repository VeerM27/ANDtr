namespace ANDtr.Web.Models;

public class CustomerOrganisation
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public ICollection<ApplicationUser> Users { get; set; } = [];

    public ICollection<RiskReview> RiskReviews { get; set; } = [];
}
