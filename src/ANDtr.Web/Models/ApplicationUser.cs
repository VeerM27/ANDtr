using Microsoft.AspNetCore.Identity;

namespace ANDtr.Web.Models;

public class ApplicationUser : IdentityUser
{
    public int? OrganisationId { get; set; }

    public bool IsActive { get; set; } = true;

    public CustomerOrganisation? Organisation { get; set; }
}
