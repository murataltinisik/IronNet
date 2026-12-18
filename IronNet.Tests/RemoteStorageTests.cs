using Amazon.Runtime;
using Amazon.S3;
using Azure.Storage.Blobs;
using IronNet.Core.Exceptions;
using IronNet.Core.Storage;
using IronNet.Storage;
using IronNet.Storage.Azure;
using IronNet.Storage.S3;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

/// <summary>An in-memory object store: exercises the shared upload rules without a cloud account.</summary>
public sealed class MemoryObjectStore(UploadValidator validator, string? prefix) : RemoteStorageService(validator, prefix)
{
    public Dictionary<string, (byte[] Data, string ContentType)> Objects { get; } = [];

    protected override async Task UploadAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        Objects[key] = (copy.ToArray(), contentType);
    }

    protected override Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
        => Task.FromResult<Stream?>(Objects.TryGetValue(key, out var o) ? new MemoryStream(o.Data) : null);

    protected override Task<long?> SizeAsync(string key, CancellationToken cancellationToken)
        => Task.FromResult<long?>(Objects.TryGetValue(key, out var o) ? o.Data.Length : null);

    protected override Task RemoveAsync(string key, CancellationToken cancellationToken)
    {
        Objects.Remove(key);
        return Task.CompletedTask;
    }

    protected override Task<string?> DownloadUrlAsync(string key, TimeSpan expiresIn, string? downloadName, CancellationToken cancellationToken)
        => Task.FromResult<string?>($"https://cdn.test/{key}");

    protected override Task<UploadTarget?> UploadUrlAsync(string key, string contentType, TimeSpan expiresIn, CancellationToken cancellationToken)
        => Task.FromResult<UploadTarget?>(new UploadTarget($"https://cdn.test/{key}?put", "PUT", new Dictionary<string, string>(), key, DateTimeOffset.UtcNow.Add(expiresIn)));
}

public class RemoteStorageTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private static MemoryObjectStore Store(long maxBytes = 1024)
        => new(new UploadValidator(new StorageOptions { MaxFileSizeBytes = maxBytes }, [], null), "uploads");

    [Fact]
    public async Task Uploads_are_checked_and_keyed_safely()
    {
        var store = Store();
        var result = await store.SaveAsync(new MemoryStream(Png), "photo.PNG", "../../evil", "../avatars");

        Assert.Equal("uploads/avatars/evil.png", result.FileLocation);
        Assert.Equal(Png.Length, result.FileSize);
        Assert.Equal("image/png", store.Objects[result.FileLocation].ContentType);
        Assert.True(await store.ExistsAsync(result.FileLocation));
        Assert.Equal("https://cdn.test/uploads/avatars/evil.png", await store.GetUrlAsync(result.FileLocation, TimeSpan.FromMinutes(5)));

        await Assert.ThrowsAsync<FileValidationException>(() => store.SaveAsync(new MemoryStream([0x4D, 0x5A, 0, 0]), "a.png", "x"));
        await Assert.ThrowsAsync<FileValidationException>(() => store.SaveAsync(new MemoryStream(new byte[2048]), "a.bin", "x"));
        await Assert.ThrowsAsync<FileValidationException>(() => store.SaveAsync(new MemoryStream([1]), "a.exe", "x"));
        Assert.Single(store.Objects);
    }

    [Theory]
    [InlineData("uploads/../secrets/key.pem")]
    [InlineData("other/file.png")]
    [InlineData("uploads//file.png")]
    [InlineData("")]
    public async Task Locations_outside_the_prefix_are_unreachable(string location)
    {
        var store = Store();
        store.Objects["other/file.png"] = (Png, "image/png");
        Assert.False(await store.ExistsAsync(location));
        Assert.Null(await store.GetAsync(location));
        Assert.Null(await store.GetUrlAsync(location, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task Direct_uploads_are_confirmed_or_deleted()
    {
        var store = Store();
        var target = (await store.CreateUploadAsync("report.pdf", "r1", "docs", TimeSpan.FromMinutes(10)))!;
        Assert.Equal("uploads/docs/r1.pdf", target.FileLocation);

        store.Objects[target.FileLocation] = ("%PDF-1.7 ..."u8.ToArray(), "application/pdf");
        Assert.Equal(12, (await store.ConfirmUploadAsync(target.FileLocation, "report.pdf")).FileSize);

        store.Objects[target.FileLocation] = ([0x4D, 0x5A, 0, 0], "application/pdf");   // an executable instead
        await Assert.ThrowsAsync<FileValidationException>(() => store.ConfirmUploadAsync(target.FileLocation, "report.pdf"));
        Assert.Empty(store.Objects);

        await Assert.ThrowsAsync<FileValidationException>(() => store.CreateUploadAsync("run.exe", "x", null, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task S3_presigned_urls_are_signed_locally()
    {
        var options = Options.Create(new S3StorageOptions { BucketName = "files", ServiceUrl = "http://localhost:9000", ForcePathStyle = true });
        var client = new AmazonS3Client(new BasicAWSCredentials("key", "secret"), new AmazonS3Config { ServiceURL = "http://localhost:9000", ForcePathStyle = true, AuthenticationRegion = "us-east-1" });
        var s3 = new S3StorageService(client, options, new UploadValidator(new StorageOptions(), [], null));

        string url = (await s3.GetUrlAsync("uploads/a/b.pdf", TimeSpan.FromMinutes(5), "Rapor ğ.pdf"))!;
        Assert.StartsWith("http://localhost:9000/files/uploads/a/b.pdf?", url);
        Assert.Contains("X-Amz-Signature=", url);
        Assert.Contains("response-content-disposition=", url);

        var upload = (await s3.CreateUploadAsync("b.pdf", "b", "a", TimeSpan.FromMinutes(5)))!;
        Assert.Equal("PUT", upload.Method);
        Assert.Equal("application/pdf", upload.Headers["Content-Type"]);
        Assert.Contains("X-Amz-Signature=", upload.Url);

        Assert.Null(await s3.GetUrlAsync("secrets/x", TimeSpan.FromMinutes(5)));
        Assert.Equal("attachment; filename=\"Rapor _.pdf\"; filename*=UTF-8''Rapor%20%C4%9F.pdf", S3StorageService.ContentDisposition("Rapor ğ.pdf"));
    }

    [Fact]
    public async Task Azure_sas_urls_are_scoped()
    {
        var options = Options.Create(new AzureBlobStorageOptions { ContainerName = "files", CreateContainer = false });
        var container = new BlobContainerClient("UseDevelopmentStorage=true", "files");
        var azure = new AzureBlobStorageService(container, options, new UploadValidator(new StorageOptions(), [], null));

        string url = (await azure.GetUrlAsync("a/b.pdf", TimeSpan.FromMinutes(5)))!;
        Assert.Contains("/files/a/b.pdf?", url);
        Assert.Contains("sp=r", url);
        Assert.Contains("sig=", url);

        var upload = (await azure.CreateUploadAsync("b.pdf", "b", "a", TimeSpan.FromMinutes(5)))!;
        Assert.Contains("sp=c", upload.Url);
        Assert.Equal("BlockBlob", upload.Headers["x-ms-blob-type"]);
    }
}
