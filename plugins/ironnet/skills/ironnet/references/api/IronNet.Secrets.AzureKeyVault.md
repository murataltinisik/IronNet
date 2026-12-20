<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Secrets.AzureKeyVault

## Registration

- `IConfigurationManager AddIronNetAzureKeyVault(this IConfigurationManager configuration, Action<AzureKeyVaultOptions>? configure = null)`: Adds Azure Key Vault secrets to the configuration. Settings come from "IronNet:AzureKeyVault" in the configuration added so far, then `configure`. Without a VaultUri nothing is added, so development can run on user secrets.
