using Vosk;

namespace VozBridge.Stt;

/// <summary>
/// Cache do <see cref="Model"/> do Vosk por caminho. Sem isso cada F9 recarregaria o modelo
/// do disco: com o "small" (31 MB) passa quase despercebido, mas com o modelo grande de
/// português (1,6 GB) cada ditado pagaria segundos de carga e churn de RAM.
/// </summary>
internal static class VoskModelCache
{
    private static readonly object Gate = new();
    private static Model? _model;
    private static string? _path;

    /// <summary>Retorna o modelo já carregado ou abre o do caminho (descartando o anterior).</summary>
    public static Model Get(string path)
    {
        var full = Path.GetFullPath(path);
        lock (Gate)
        {
            if (_model is not null && string.Equals(_path, full, StringComparison.OrdinalIgnoreCase))
            {
                return _model;
            }

            // Abre o novo antes de descartar o antigo: se falhar, o atual continua válido.
            var model = new Model(full);
            var previous = _model;
            _model = model;
            _path = full;
            previous?.Dispose();
            Diagnostics.Log.Info($"Modelo Vosk carregado em cache: {full}");
            return model;
        }
    }

    /// <summary>Libera o modelo nativo (usar no encerramento do processo).</summary>
    public static void Unload()
    {
        lock (Gate)
        {
            _model?.Dispose();
            _model = null;
            _path = null;
        }
    }
}
