namespace ANDtr.Web.Data;

/// <summary>
/// Application role names. Use these constants in [Authorize(Roles = ...)] instead of string literals.
/// </summary>
public static class Roles
{
    public const string Employee = "Employee";
    public const string Customer = "Customer";

    public static readonly IReadOnlyList<string> All = [Employee, Customer];
}
