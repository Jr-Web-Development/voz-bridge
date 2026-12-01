namespace VozBridge.Stt;

/// <summary>
/// Baixa o Parakeet TDT 0.6B v3 (int8) direto do Hugging Face em
/// %LOCALAPPDATA%\VozBridge\models\parakeet-tdt-0.6b-v3 — necessário na primeira execução,
/// porque o pacote da Store não embute 640 MB de modelo.
/// </summary>
public static class ParakeetModelDownloader
{
    private const string BaseUrl =
        "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/main/";

    /// <summary>Arquivo no repositório, nome local e tamanho mínimo aceitável (download truncado tem que falhar).</summary>
    private static readonly (string Remote, string Local, long MinBytes)[] Files =
    {
        ("encoder.int8.onnx", SherpaLocalProvider.EncoderFile, 600_000_000),
        ("decoder.int8.onnx", SherpaLocalProvider.DecoderFile, 9_000_000),
        ("joiner.int8.onnx", SherpaLocalProvider.JoinerFile, 5_000_000),
        ("tokens.txt", SherpaLocalProvider.TokensFile, 50_000),
    };

    public static async Task<string> EnsureModelAsync(
        string modelDir,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        Directory.CreateDirectory(modelDir);
        if (SherpaLocalProvider.ValidateModel(modelDir, out _))
        {
            progress?.Report("Modelo Parakeet já instalado.");
            return modelDir;
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        foreach (var (remote, local, minBytes) in Files)
        {
            var target = Path.Combine(modelDir, local);
            if (File.Exists(target) && new FileInfo(target).Length >= minBytes)
            {
                progress?.Report($"{local} já presente.");
                continue;
            }

            var temp = target + ".part";
            progress?.Report($"Baixando {local} ({minBytes / 1_000_000} MB+)…");
            using (var response = await http
                       .GetAsync(BaseUrl + remote, HttpCompletionOption.ResponseHeadersRead, ct)
                       .ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var destination = File.Create(temp);
                await source.CopyToAsync(destination, ct).ConfigureAwait(false);
            }

            var size = new FileInfo(temp).Length;
            if (size < minBytes)
            {
                File.Delete(temp);
                throw new IOException($"{local} veio incompleto ({size} bytes); tente novamente.");
            }

            File.Move(temp, target, overwrite: true);
            progress?.Report($"{local} pronto ({size / 1_000_000} MB).");
        }

        if (!SherpaLocalProvider.ValidateModel(modelDir, out var error))
        {
            throw new IOException(error ?? "modelo Parakeet incompleto após o download");
        }

        return modelDir;
    }
}
