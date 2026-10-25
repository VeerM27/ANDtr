using ANDtr.Web.Data;

namespace ANDtr.Tests;

// The temp files kept between Check and Apply.
public sealed class DatasetUploadStoreTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("andtr-store-");

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public async Task SaveAsync_ThenOpen_ReturnsTheSameBytes()
    {
        var store = new DatasetUploadStore(_directory.FullName);

        var token = await store.SaveAsync(new MemoryStream([1, 2, 3]));

        await using var file = store.Open(token);
        Assert.NotNull(file);
        var copy = new MemoryStream();
        await file.CopyToAsync(copy);
        Assert.Equal([1, 2, 3], copy.ToArray());
    }

    [Fact]
    public async Task Delete_ThenOpen_ReturnsNull()
    {
        var store = new DatasetUploadStore(_directory.FullName);
        var token = await store.SaveAsync(new MemoryStream([1]));

        store.Delete(token);

        Assert.Null(store.Open(token));
        Assert.Empty(_directory.GetFiles());
    }

    [Fact]
    public void Open_WhenTheFolderDoesNotExist_ReturnsNull()
    {
        var store = new DatasetUploadStore(Path.Combine(_directory.FullName, "missing"));

        Assert.Null(store.Open(Guid.NewGuid()));
        store.Delete(Guid.NewGuid());
    }

    [Fact]
    public async Task DeleteOlderThan_RemovesOldFilesAndKeepsNewOnes()
    {
        var store = new DatasetUploadStore(_directory.FullName);
        var old = await store.SaveAsync(new MemoryStream([1]));
        var fresh = await store.SaveAsync(new MemoryStream([2]));
        File.SetLastWriteTimeUtc(Path.Combine(_directory.FullName, $"{old:N}.xlsx"), DateTime.UtcNow.AddHours(-2));

        store.DeleteOlderThan(TimeSpan.FromHours(1));

        Assert.Null(store.Open(old));
        using var stillThere = store.Open(fresh);
        Assert.NotNull(stillThere);
    }
}
