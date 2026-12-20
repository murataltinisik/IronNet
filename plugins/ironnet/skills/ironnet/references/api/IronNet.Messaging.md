<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Messaging

## Registration

- `IServiceCollection AddIronNetNetgsm(this IServiceCollection services, IConfiguration configuration)`
- `IServiceCollection AddIronNetIletiMerkezi(this IServiceCollection services, IConfiguration configuration)`
- `IServiceCollection AddIronNetTwilio(this IServiceCollection services, IConfiguration configuration)`
- `IServiceCollection AddIronNetFcm(this IServiceCollection services, IConfiguration configuration)`: Firebase Cloud Messaging. One sender per application: it caches the OAuth token.
