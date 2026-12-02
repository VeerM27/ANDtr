namespace ANDtr.Web.Data;

// What happened when an admin deactivated or reactivated someone. When Error is set nothing changed.
public sealed record UserStatusResult(string? Email, string? Error = null)
{
    public bool Succeeded => Error is null;

    public static UserStatusResult Failed(string error) => new(null, error);
}
