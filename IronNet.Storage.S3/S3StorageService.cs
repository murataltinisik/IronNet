using IronNet.Core.Options;
using System.Net;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using IronNet.Core.Interfaces;
using IronNet.Core.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IronNet.Storage.S3;

/// <summary>Bound from "IronNet:Services:S3".</summary>
public class S3StorageOptions : IValidatedOptions
{
    public string BucketName { get; set; } = string.Empty;

    /// <summary>AWS region, e.g. "eu-central-1". For S3-compatible services the region they expect ("auto" for R2).</summary>
    public string Region { get; set; } = "us-east-1";

    /// <summary>Endpoint of an S3-compatible service (MinIO, R2, Spaces); empty for AWS.</summary>
    public string? ServiceUrl { get; set; }

    /// <summary>Path-style URLs (host/bucket/key); MinIO needs it.</summary>
    public bool ForcePathStyle { get; set; }

    /// <summary>Access keys; leave empty on AWS to use the default chain (IAM role, environment, profile).</summary>
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }

    /// <summary>Every key starts with this folder ("uploads"); requests cannot reach objects outside it.</summary>
    public string? KeyPrefix { get; set; } = "uploads";

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(BucketName, "BucketName")
        .When(string.IsNullOrWhiteSpace(Region) && string.IsNullOrWhiteSpace(ServiceUrl), "Region: set Region or ServiceUrl.")
        .When(string.IsNullOrWhiteSpace(AccessKey) != string.IsNullOrWhiteSpace(SecretKey), "AccessKey: AccessKey and SecretKey go together.");
}

/// <summary>
/// IStorageService on Amazon S3 or an S3-compatible store. Uploads are
/// checked on the server (extension, size, signature, scanners) before they
/// are sent; direct browser uploads use presigned PUT URLs and are checked
/// by ConfirmUploadAsync.
/// </summary>
public sealed class S3StorageService(IAmazonS3 client, IOptions<S3StorageOptions> s3Options, UploadValidator validator)
    : RemoteStorageService(validator, s3Options.Value.KeyPrefix)
{
    private string Bucket => s3Options.Value.BucketName;

    protected override async Task UploadAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
        => await client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = Bucket,
            Key = key,
            InputStream = content,
            ContentType = contentType,
            AutoCloseStream = false
        }, cancellationToken);

    protected override async Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.GetObjectAsync(Bucket, key, cancellationToken);
            return response.ResponseStream;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    protected override async Task<long?> SizeAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var metadata = await client.GetObjectMetadataAsync(Bucket, key, cancellationToken);
            return metadata.ContentLength;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    protected override Task RemoveAsync(string key, CancellationToken cancellationToken)
        => client.DeleteObjectAsync(Bucket, key, cancellationToken);

    protected override async Task<string?> DownloadUrlAsync(string key, TimeSpan expiresIn, string? downloadName, CancellationToken cancellationToken)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = Bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(expiresIn),
            Protocol = Protocol
        };
        if (!string.IsNullOrEmpty(downloadName))
            request.ResponseHeaderOverrides.ContentDisposition = ContentDisposition(downloadName);

        return await client.GetPreSignedURLAsync(request);
    }

    protected override async Task<UploadTarget?> UploadUrlAsync(string key, string contentType, TimeSpan expiresIn, CancellationToken cancellationToken)
    {
        DateTime expires = DateTime.UtcNow.Add(expiresIn);
        // The content type is part of the signature: the browser must send exactly this header.
        string url = await client.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = Bucket,
            Key = key,
            Verb = HttpVerb.PUT,
            Expires = expires,
            ContentType = contentType,
            Protocol = Protocol
        });

        return new UploadTarget(url, "PUT", new Dictionary<string, string> { ["Content-Type"] = contentType }, key, new DateTimeOffset(expires));
    }

    private Protocol Protocol => s3Options.Value.ServiceUrl?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true ? Protocol.HTTP : Protocol.HTTPS;

    /// <summary>attachment with an ASCII fallback and the UTF-8 name (RFC 6266).</summary>
    internal static string ContentDisposition(string name)
    {
        string ascii = new string(name.Select(c => c is >= ' ' and < (char)127 && c is not '"' and not '\\' ? c : '_').ToArray());
        return $"attachment; filename=\"{ascii}\"; filename*=UTF-8''{Uri.EscapeDataString(name)}";
    }
}

public static class S3StorageExtensions
{
    /// <summary>
    /// Uses S3 as IStorageService. Upload rules come from
    /// "IronNet:Services:Storage" (extensions, size, content checks), the
    /// bucket from "IronNet:Services:S3".
    /// </summary>
    public static IServiceCollection AddIronNetS3Storage(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<StorageOptions>(configuration, "IronNet:Services:Storage");
        services.AddIronNetOptions<S3StorageOptions>(configuration, "IronNet:Services:S3");

        services.TryAddSingleton<IAmazonS3>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<S3StorageOptions>>().Value;
            var config = new AmazonS3Config { ForcePathStyle = options.ForcePathStyle };
            if (!string.IsNullOrEmpty(options.ServiceUrl))
            {
                config.ServiceURL = options.ServiceUrl;
                config.AuthenticationRegion = options.Region;
            }
            else
            {
                config.RegionEndpoint = RegionEndpoint.GetBySystemName(options.Region);
            }

            return string.IsNullOrEmpty(options.AccessKey)
                ? new AmazonS3Client(config)
                : new AmazonS3Client(new BasicAWSCredentials(options.AccessKey, options.SecretKey), config);
        });

        services.AddScoped(sp => new UploadValidator(
            sp.GetRequiredService<IOptions<StorageOptions>>().Value,
            sp.GetServices<IFileScanner>(),
            sp.GetService<ILocalizationService>()));
        services.AddScoped<IStorageService, S3StorageService>();
        return services;
    }
}
