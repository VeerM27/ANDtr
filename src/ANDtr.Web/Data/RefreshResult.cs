namespace ANDtr.Web.Data;

// What a dataset refresh found, or did. When Error is set the file couldn't be used and nothing changed.
public sealed record RefreshResult(
    int Added,
    int Updated,
    int Unchanged,
    int NotInFile,
    IReadOnlyList<string> Warnings,
    string? Error = null)
{
    public bool Succeeded => Error is null;

    public static RefreshResult Failed(string error) => new(0, 0, 0, 0, [], error);
}
