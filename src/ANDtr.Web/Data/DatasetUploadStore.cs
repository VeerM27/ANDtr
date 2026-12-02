namespace ANDtr.Web.Data;

// Holds an uploaded dataset file between Check and Apply. Files are named by a Guid, so nothing the
// browser sends ever ends up in a path.
public sealed class DatasetUploadStore
{
    private readonly string _directory;

    public DatasetUploadStore()
        : this(Path.Combine(Path.GetTempPath(), "andtr-dataset"))
    {
    }

    // tests point this at their own folder
    internal DatasetUploadStore(string directory)
    {
        _directory = directory;
    }

    // the Guid goes in the page as a hidden field and comes back with Apply or Cancel
    public async Task<Guid> SaveAsync(Stream file)
    {
        Directory.CreateDirectory(_directory);
        var token = Guid.NewGuid();

        await using var output = File.Create(PathFor(token));
        await file.CopyToAsync(output);

        return token;
    }

    // null once the file has gone, after Apply, Cancel or the clean-up
    public Stream? Open(Guid token)
    {
        try
        {
            return File.OpenRead(PathFor(token));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public void Delete(Guid token)
    {
        if (Directory.Exists(_directory))
        {
            File.Delete(PathFor(token));
        }
    }

    // files someone checked and then never applied or cancelled
    public void DeleteOlderThan(TimeSpan age)
    {
        if (!Directory.Exists(_directory))
        {
            return;
        }

        var cutoff = DateTime.UtcNow - age;
        foreach (var path in Directory.EnumerateFiles(_directory, "*.xlsx"))
        {
            if (File.GetLastWriteTimeUtc(path) < cutoff)
            {
                File.Delete(path);
            }
        }
    }

    private string PathFor(Guid token) => Path.Combine(_directory, $"{token:N}.xlsx");
}
