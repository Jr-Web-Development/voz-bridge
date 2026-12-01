using System.Security.Cryptography;
using System.Text.Json;

namespace VozBridge.Config;

/// <summary>
/// Guarda a chave de API do provedor **criptografada com DPAPI (usuário atual do Windows)**.
/// Existe porque usuário comum não sabe criar variável de ambiente: ele digita a chave na tela
/// de Configurações e ela fica salva só para a conta dele, ilegível para outro usuário da máquina.
/// Ordem de resolução: chave salva → variável de ambiente → ausente.
/// A chave é guardada pelo nome da variável (KeyEnv), que é único por provedor.
/// </summary>
public static class ApiKeyStore
{
    private static string FilePath => Path.Combine(AppPaths.AppDataDir, "keys.json");

    /// <summary>Chave efetiva do provedor (nunca logada).</summary>
    public static string? Resolve(ProviderConfig config)
    {
        var saved = TryGet(config.KeyEnv);
        if (!string.IsNullOrWhiteSpace(saved))
        {
            return saved;
        }

        return string.IsNullOrWhiteSpace(config.KeyEnv)
            ? null
            : Environment.GetEnvironmentVariable(config.KeyEnv)?.Trim();
    }

    public static bool HasSaved(string keyId)
    {
        var map = Load();
        return !string.IsNullOrWhiteSpace(keyId) && map.ContainsKey(keyId);
    }

    public static void Save(string keyId, string key)
    {
        if (string.IsNullOrWhiteSpace(keyId) || string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        var map = Load();
        var cipher = ProtectedData.Protect(
            System.Text.Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser);
        map[keyId] = Convert.ToBase64String(cipher);
        Store(map);
    }

    public static void Remove(string keyId)
    {
        var map = Load();
        if (map.Remove(keyId))
        {
            Store(map);
        }
    }

    private static string? TryGet(string keyId)
    {
        if (string.IsNullOrWhiteSpace(keyId))
        {
            return null;
        }

        var map = Load();
        if (!map.TryGetValue(keyId, out var cipher) || string.IsNullOrEmpty(cipher))
        {
            return null;
        }

        try
        {
            var plain = ProtectedData.Unprotect(
                Convert.FromBase64String(cipher), null, DataProtectionScope.CurrentUser);
            return System.Text.Encoding.UTF8.GetString(plain).Trim();
        }
        catch (Exception ex)
        {
            // Chave de outro usuário/máquina ou arquivo adulterado: ignora e segue para o env.
            Diagnostics.Log.Info($"Chave salva ilegível para {keyId}: {ex.GetType().Name}");
            return null;
        }
    }

    private static Dictionary<string, string> Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                   ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void Store(Dictionary<string, string> map)
    {
        Directory.CreateDirectory(AppPaths.AppDataDir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(map));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
