namespace VozBridge.Config;

/// <summary>
/// Baixa a lista de palavras pt-BR usada pelo detector de termos suspeitos
/// (dicionário brasileiro UTF-8 do IME-USP, ~3 MB, 260 mil formas).
/// </summary>
public static class PtBrWordsDownloader
{
    public const string SourceUrl = "https://www.ime.usp.br/~pf/dicios/br-utf8.txt";

    public static async Task<string> EnsureAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var target = SpellingHints.DefaultWordsPath;
        if (File.Exists(target) && new FileInfo(target).Length > 500_000)
        {
            progress?.Report("Lista pt-BR já instalada.");
            return target;
        }

        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        progress?.Report("Baixando lista de palavras pt-BR (~3 MB)…");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var bytes = await http.GetByteArrayAsync(SourceUrl, ct).ConfigureAwait(false);

        var text = System.Text.Encoding.UTF8.GetString(bytes);
        var lines = text.Split('\n');
        if (lines.Length < 100_000)
        {
            throw new InvalidOperationException(
                $"lista inesperada: {lines.Length} linhas (esperado > 100 mil)");
        }

        var tmp = target + ".tmp";
        await File.WriteAllTextAsync(tmp, text, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
        File.Move(tmp, target, overwrite: true);
        SpellingHints.TryLoad(out _, target);
        progress?.Report($"Lista instalada: {lines.Length:N0} palavras.");
        return target;
    }
}
