namespace ANDtr.Web.Data;

// Role names in one place, so [Authorize] and the seeder can't drift apart on a typo.
public static class Roles
{
    public const string Employee = "Employee";
    public const string Customer = "Customer";
    public const string Admin = "Admin";

    public static readonly IReadOnlyList<string> All = [Employee, Customer, Admin];
}
