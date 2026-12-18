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

    private static MemoryStream Bytes(int count) => new(Enumerable.Repeat((byte)'a', count).ToArray());

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0];

    private sealed class FakeScanner(bool clean) : IronNet.Core.Storage.IFileScanner
    {
        public Task<IronNet.Core.Storage.FileScanResult> ScanAsync(Stream content, string fileName, CancellationToken cancellationToken = default)
            => Task.FromResult(new IronNet.Core.Storage.FileScanResult(clean, clean ? null : "Eicar-Signature"));
    }

    [Theory]
    [InlineData("photo.png", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 })]        // JPEG named .png
    [InlineData("report.pdf", new byte[] { 0x4D, 0x5A, 0x90, 0x00 })]       // Windows executable
    [InlineData("notes.txt", new byte[] { 0x41, 0x00, 0x42 })]              // binary renamed to .txt
    [InlineData("data.unknown", new byte[] { 0x7F, 0x45, 0x4C, 0x46 })]     // ELF under any name
    public async Task Content_must_match_the_extension(string name, byte[] content)
        => await Assert.ThrowsAsync<FileValidationException>(() => Create(o => o.MaxFileSizeBytes = 0).SaveAsync(new MemoryStream(content), name, "x"));

    [Fact]
    public async Task Matching_content_and_unknown_types_are_accepted()
    {
        var storage = Create();
        await storage.SaveAsync(new MemoryStream("%PDF-1.7"u8.ToArray()), "a.pdf", "a");
        await storage.SaveAsync(new MemoryStream("hello"u8.ToArray()), "a.txt", "b");
        await storage.SaveAsync(new MemoryStream([1, 2, 3]), "a.dat", "c");
    }

    [Fact]
    public async Task Infected_files_are_deleted()
    {
        var options = Options.Create(new StorageOptions { RootPath = Path.Combine(_root, "scan") });
        var services = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(new Microsoft.Extensions.DependencyInjection.ServiceCollection());

        await Assert.ThrowsAsync<FileValidationException>(() =>
            new StorageService(options, services, [new FakeScanner(clean: false)]).SaveAsync(new MemoryStream(Png), "a.png", "bad"));
        Assert.False(File.Exists(Path.Combine(_root, "scan", "bad.png")));

        await new StorageService(options, services, [new FakeScanner(clean: true)]).SaveAsync(new MemoryStream(Png), "a.png", "good");
        Assert.True(File.Exists(Path.Combine(_root, "scan", "good.png")));
    }

    [Theory]
    [InlineData("stream: OK\0", true, null)]
    [InlineData("stream: Eicar-Signature FOUND\0", false, "Eicar-Signature")]
    public void Clamd_replies_are_parsed(string reply, bool clean, string? threat)
        => Assert.Equal(new IronNet.Core.Storage.FileScanResult(clean, threat), ClamAvScanner.Parse(reply.Replace("\\0", "\0")));

    [Fact]
    public async Task Saves_and_reads_by_relative_path()
    {
        var storage = Create();
        var result = await storage.SaveAsync(new MemoryStream(Png), "photo.PNG", "abc", "avatars");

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
        var pipe = new NonSeekableStream(Enumerable.Repeat((byte)'a', 64).ToArray());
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
