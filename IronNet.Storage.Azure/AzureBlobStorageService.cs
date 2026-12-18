using IronNet.Core.Options;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using IronNet.Core.Interfaces;
using IronNet.Core.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IronNet.Storage.Azure;

/// <summary>Bound from "IronNet:Services:AzureBlob".</summary>
public class AzureBlobStorageOptions : IValidatedOptions
{
    /// <summary>Storage account connection string (needs the account key for SAS links).</summary>
    public string ConnectionString { get; set; } = string.Empty;

    public string ContainerName { get; set; } = "uploads";

    /// <summary>Create the container (private) on first use.</summary>
    public bool CreateContainer { get; set; } = true;

    /// <summary>Every blob name starts with this folder; requests cannot reach blobs outside it.</summary>
    public string? KeyPrefix { get; set; }

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(ConnectionString, "ConnectionString")
        .Required(ContainerName, "ContainerName");
}

/// <summary>
/// IStorageService on Azure Blob Storage. Uploads are checked on the server
/// before they are sent; direct browser uploads use write-only SAS URLs and
/// are checked by ConfirmUploadAsync.
/// </summary>
public sealed class AzureBlobStorageService(BlobContainerClient container, IOptions<AzureBlobStorageOptions> azureOptions, UploadValidator validator)
    : RemoteStorageService(validator, azureOptions.Value.KeyPrefix)
{
    private static int _created;

    private async Task<BlobContainerClient> ContainerAsync(CancellationToken cancellationToken)
    {
        if (azureOptions.Value.CreateContainer && Interlocked.Exchange(ref _created, 1) == 0)
            await container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
        return container;
    }

    protected override async Task UploadAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
        => await (await ContainerAsync(cancellationToken)).GetBlobClient(key).UploadAsync(content, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType }
        }, cancellationToken);

    protected override async Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var response = await container.GetBlobClient(key).DownloadStreamingAsync(cancellationToken: cancellationToken);
            return response.Value.Content;
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    protected override async Task<long?> SizeAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var properties = await container.GetBlobClient(key).GetPropertiesAsync(cancellationToken: cancellationToken);
            return properties.Value.ContentLength;
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    protected override Task RemoveAsync(string key, CancellationToken cancellationToken)
        => container.GetBlobClient(key).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);

    protected override Task<string?> DownloadUrlAsync(string key, TimeSpan expiresIn, string? downloadName, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(key);
        if (!blob.CanGenerateSasUri) return Task.FromResult<string?>(null);

        var sas = new BlobSasBuilder(BlobSasPermissions.Read, DateTimeOffset.UtcNow.Add(expiresIn))
        {
            BlobContainerName = container.Name,
            BlobName = key,
            Resource = "b"
        };
        if (!string.IsNullOrEmpty(downloadName))
            sas.ContentDisposition = $"attachment; filename*=UTF-8''{Uri.EscapeDataString(downloadName)}";

        return Task.FromResult<string?>(blob.GenerateSasUri(sas).ToString());
    }

    protected override async Task<UploadTarget?> UploadUrlAsync(string key, string contentType, TimeSpan expiresIn, CancellationToken cancellationToken)
    {
        var blob = (await ContainerAsync(cancellationToken)).GetBlobClient(key);
        if (!blob.CanGenerateSasUri) return null;

        DateTimeOffset expires = DateTimeOffset.UtcNow.Add(expiresIn);
        // Create only: the link cannot overwrite an existing blob or read anything.
        var sas = new BlobSasBuilder(BlobSasPermissions.Create, expires)
        {
            BlobContainerName = container.Name,
            BlobName = key,
            Resource = "b"
        };

        return new UploadTarget(blob.GenerateSasUri(sas).ToString(), "PUT",
            new Dictionary<string, string> { ["x-ms-blob-type"] = "BlockBlob", ["Content-Type"] = contentType }, key, expires);
    }
}

public static class AzureBlobStorageExtensions
{
    /// <summary>
    /// Uses Azure Blob Storage as IStorageService. Upload rules come from
    /// "IronNet:Services:Storage", the account from "IronNet:Services:AzureBlob".
    /// </summary>
    public static IServiceCollection AddIronNetAzureBlobStorage(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<StorageOptions>(configuration, "IronNet:Services:Storage");
        services.AddIronNetOptions<AzureBlobStorageOptions>(configuration, "IronNet:Services:AzureBlob");

        services.TryAddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<AzureBlobStorageOptions>>().Value;
            return new BlobContainerClient(options.ConnectionString, options.ContainerName);
        });

        services.AddScoped(sp => new UploadValidator(
            sp.GetRequiredService<IOptions<StorageOptions>>().Value,
            sp.GetServices<IFileScanner>(),
            sp.GetService<ILocalizationService>()));
        services.AddScoped<IStorageService, AzureBlobStorageService>();
        return services;
    }
}
