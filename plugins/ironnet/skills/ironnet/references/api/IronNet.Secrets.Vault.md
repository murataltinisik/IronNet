<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Secrets.Vault

## Registration

- `IConfigurationManager AddIronNetVault(this IConfigurationManager configuration, Action<VaultOptions>? configure = null)`: Adds Vault KV v2 secrets to the configuration. Settings come from "IronNet:Vault" in the configuration added so far (appsettings, environment variables), then `configure`. Call it after those sources, before the services read their options.
- `T AddIronNetVault<T>(this T builder, VaultOptions options)`
