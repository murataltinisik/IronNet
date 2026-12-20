<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Storage

## Registration

- `void AddIronNetStorage(this IServiceCollection services, IConfiguration configuration)`: Registers `StorageService` along with its configuration, bound from the consuming application's configuration.
- `void AddIronNetClamAv(this IServiceCollection services, IConfiguration configuration)`: Scans every upload with clamd ("IronNet:Services:ClamAv": Host, Port, TimeoutSeconds, FailOpen). Infected files are deleted and refused.
