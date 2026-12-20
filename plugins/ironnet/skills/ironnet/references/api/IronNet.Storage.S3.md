<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Storage.S3

## Registration

- `IServiceCollection AddIronNetS3Storage(this IServiceCollection services, IConfiguration configuration)`: Uses S3 as IStorageService. Upload rules come from "IronNet:Services:Storage" (extensions, size, content checks), the bucket from "IronNet:Services:S3".
