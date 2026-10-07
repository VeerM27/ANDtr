using Microsoft.AspNetCore.Identity;

namespace ANDtr.Web.Models;

// A login. Customers get an organisation, employees and admins don't. IsActive goes false for leavers.
public class ApplicationUser : IdentityUser
{
    public int? OrganisationId { get; set; }

    public bool IsActive { get; set; } = true;

    public CustomerOrganisation? Organisation { get; set; }
}
