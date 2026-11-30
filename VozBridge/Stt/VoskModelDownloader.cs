using System.IO.Compression;
using VozBridge.Config;

namespace VozBridge.Stt;

/// <summary>Baixa e instala o modelo Vosk pt-BR em %LOCALAPPDATA%\VozBridge\models.</summary>
public static class VoskModelDownloader
{
    public static async Task<string> EnsureModelAsync(
        string modelsDir,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        Directory.CreateDirectory(modelsDir);
        var target = Path.Combine(modelsDir, ProviderPresets.VoskModelName);
        if (VoskLocalProvider.ValidateModel(target, out _))
        {
            progress?.Report("Modelo Vosk já instalado.");
            return target;
        }

        progress?.Report("Baixando modelo Vosk pt-BR (32 MB)…");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        var bytes = await http.GetByteArrayAsync(ProviderPresets.VoskModelUrl, ct).ConfigureAwait(false);

        progress?.Report("Extraindo modelo…");
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var root = Path.GetFullPath(modelsDir) + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            var destination = Path.GetFullPath(
                Path.Combine(modelsDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                continue; // proteção contra zip slip
            }

            var dir = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            entry.ExtractToFile(destination, overwrite: true);
        }

        if (!VoskLocalProvider.ValidateModel(target, out var error))
        {
            throw new InvalidOperationException(error);
        }

        progress?.Report($"Modelo instalado em {target}.");
        return target;
    }
}
