using VaultSharp;
using VaultSharp.V1.AuthMethods.Token;

namespace FleetPulse.Api.Data;

/// <summary>Loads secrets from Vault KV v2 at startup; falls back to appsettings when VAULT_ADDR is unset.</summary>
public static class VaultConfiguration
{
    public static async Task AddVaultSecretsAsync(this ConfigurationManager config, string path)
    {
        var address = config["VAULT_ADDR"];
        var token = config["VAULT_TOKEN"];
        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(token)) return;

        var client = new VaultClient(new VaultClientSettings(address, new TokenAuthMethodInfo(token)));
        var secret = await client.V1.Secrets.KeyValue.V2.ReadSecretAsync(path: path, mountPoint: "secret");
        config.AddInMemoryCollection(secret.Data.Data.ToDictionary(
            kv => kv.Key.Replace("__", ":"), kv => kv.Value?.ToString()));
    }
}
