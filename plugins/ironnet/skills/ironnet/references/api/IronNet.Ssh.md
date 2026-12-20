<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Ssh

## Registration

- `void AddIronNetSsh(this IServiceCollection services)`: Registers `SshService`. Unlike most other IronNet services, this one requires no configuration section — connection details (host, credentials, port) are supplied by the caller at the point of use rather than fixed in appsettings.json.
