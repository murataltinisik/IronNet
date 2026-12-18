using System.Text;
using IronNet.Core.Exceptions;
using IronNet.Storage;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ironnet-storage").FullName;

    private StorageService Create(Action<StorageOptions>? configure = null)
    {
        var options = new StorageOptions { RootPath = Path.Combine(_root, "uploads"), MaxFileSizeBytes = 16 };
        configure?.Invoke(options);
        return new StorageService(Options.Create(options));
    }

    private static MemoryStream Bytes(int count) => new(new byte[count]);

    [Fact]
    public async Task Saves_and_reads_by_relative_path()
    {
        var storage = Create();
        var result = await storage.SaveAsync(Bytes(4), "photo.PNG", "abc", "avatars");

        Assert.Equal("avatars/abc.png", result.RelativePath);
        Assert.True(await storage.ExistsAsync(result.RelativePath));
        await using var stream = await storage.GetAsync(result.RelativePath);
        Assert.NotNull(stream);
    }

    [Fact]
    public async Task Paths_outside_the_root_are_not_reachable()
    {
        File.WriteAllText(Path.Combine(_root, "secret.txt"), "x");
        var storage = Create();

        Assert.False(await storage.ExistsAsync("../secret.txt"));
        Assert.Null(await storage.GetAsync(Path.Combine(_root, "secret.txt")));
        await storage.DeleteAsync("../secret.txt");
        Assert.True(File.Exists(Path.Combine(_root, "secret.txt")));
    }

    [Fact]
    public async Task Traversal_in_names_is_neutralized()
    {
        var storage = Create();
        var result = await storage.SaveAsync(Bytes(1), "a.txt", "../../evil", "../..");
        Assert.StartsWith(Path.Combine(_root, "uploads"), result.FileLocation);
    }

    [Fact]
    public async Task Too_large_files_are_rejected_and_removed()
    {
        var storage = Create();
        await Assert.ThrowsAsync<FileValidationException>(() => storage.SaveAsync(Bytes(17), "a.txt", "big"));

        // Non-seekable stream: the limit is enforced while copying.
        var pipe = new NonSeekableStream(new byte[64]);
        await Assert.ThrowsAsync<FileValidationException>(() => storage.SaveAsync(pipe, "a.txt", "big2"));
        Assert.False(File.Exists(Path.Combine(_root, "uploads", "big2.txt")));
    }

    [Theory]
    [InlineData("shell.php")]
    [InlineData("page.html")]
    [InlineData("image.svg")]
    public async Task Dangerous_extensions_are_blocked(string name)
        => await Assert.ThrowsAsync<FileValidationException>(() => Create().SaveAsync(Bytes(1), name, "x"));

    [Fact]
    public async Task Allow_list_is_enforced()
        => await Assert.ThrowsAsync<FileValidationException>(() =>
            Create(o => o.AllowedExtensions = ["png"]).SaveAsync(Bytes(1), "doc.pdf", "x"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class NonSeekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
    }
}
