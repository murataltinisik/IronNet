using System.Collections.Concurrent;
using IronNet.Core.Interfaces;
using IronNet.Core.Storage;

namespace IronNet.Testing;

/// <summary>
/// IStorageService in a dictionary: no disk, no upload checks. Use it to test
/// what a handler stores and deletes; test the upload rules against the real
/// storage package.
/// </summary>
public sealed class InMemoryStorageService : IStorageService
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    /// <summary>Stored files by location ("avatars/42.png").</summary>
    public IReadOnlyDictionary<string, byte[]> Files => _files;

    public async Task<FileResult> SaveAsync(Stream fileStream, string fileName, string newFileName, string? subFolder = null, CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        await fileStream.CopyToAsync(buffer, cancellationToken);

        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        string stored = newFileName + extension;
        string location = string.IsNullOrEmpty(subFolder) ? stored : $"{subFolder.Trim('/')}/{stored}";
        _files[location] = buffer.ToArray();

        return new FileResult
        {
            FileName = fileName,
            NewFileName = stored,
            FileExtension = extension,
            FileSize = buffer.Length,
            FileLocation = location,
            RelativePath = location
        };
    }

    public Task<Stream?> GetAsync(string fileLocation, CancellationToken cancellationToken = default)
        => Task.FromResult<Stream?>(_files.TryGetValue(fileLocation, out var content) ? new MemoryStream(content, writable: false) : null);

    public Task DeleteAsync(string fileLocation, CancellationToken cancellationToken = default)
    {
        _files.TryRemove(fileLocation, out _);
        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string fileLocation, CancellationToken cancellationToken = default)
        => Task.FromResult(_files.ContainsKey(fileLocation));

    public Task<string?> GetUrlAsync(string fileLocation, TimeSpan expiresIn, string? downloadName = null, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(_files.ContainsKey(fileLocation) ? $"memory://{fileLocation}" : null);
}
