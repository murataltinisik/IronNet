<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Security

## Registration

- `void AddIronNetSecurity(this IServiceCollection services, IConfiguration configuration)`: Registers hashing (Argon2id), encryption (AES-GCM) and TOTP. Options: "IronNet:Services:Encryption", "IronNet:Services:Hashing".
