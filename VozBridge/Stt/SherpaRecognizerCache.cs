using SherpaOnnx;

namespace VozBridge.Stt;

/// <summary>
/// Cache do <see cref="OfflineRecognizer"/> do Parakeet. O controlador cria um provider novo a cada
/// F9; sem cache cada ditado pagaria ~7,8 s de carga do modelo antes de abrir o microfone.
/// </summary>
internal static class SherpaRecognizerCache
{
    private static readonly object Gate = new();
    private static readonly object DecodeGate = new();
    private static OfflineRecognizer? _recognizer;
    private static string? _key;

    /// <summary>Serializa o decode (o recognizer é compartilhado entre ditados).</summary>
    public static object DecodeLock => DecodeGate;

    public static OfflineRecognizer Get(string modelPath, int threads, out bool cacheHit)
    {
        var path = Path.GetFullPath(modelPath);
        var key = $"{path}|{threads}";
        lock (Gate)
        {
            if (_recognizer is not null && string.Equals(_key, key, StringComparison.OrdinalIgnoreCase))
            {
                cacheHit = true;
                return _recognizer;
            }

            cacheHit = false;
            SherpaLocalProvider.PreloadOnnxRuntime();

            var config = new OfflineRecognizerConfig();
            config.FeatConfig.SampleRate = Audio.MicrophoneCapture.SampleRate;
            config.FeatConfig.FeatureDim = 80;
            config.ModelConfig.Transducer.Encoder = Path.Combine(path, SherpaLocalProvider.EncoderFile);
            config.ModelConfig.Transducer.Decoder = Path.Combine(path, SherpaLocalProvider.DecoderFile);
            config.ModelConfig.Transducer.Joiner = Path.Combine(path, SherpaLocalProvider.JoinerFile);
            config.ModelConfig.Tokens = Path.Combine(path, SherpaLocalProvider.TokensFile);
            config.ModelConfig.NumThreads = threads;
            config.ModelConfig.Provider = "cpu";
            config.DecodingMethod = "greedy_search";

            var recognizer = new OfflineRecognizer(config);
            var previous = _recognizer;
            _recognizer = recognizer;
            _key = key;
            previous?.Dispose();
            Diagnostics.Log.Info($"Parakeet carregado em cache: {path} (threads={threads})");
            return recognizer;
        }
    }

    /// <summary>Libera as nativas (encerramento do app ou troca de modelo).</summary>
    public static void Unload()
    {
        // DecodeLock primeiro: não descartar o reconhecido nativo enquanto um decode roda.
        lock (DecodeGate)
        {
            lock (Gate)
            {
                _recognizer?.Dispose();
                _recognizer = null;
                _key = null;
            }
        }
    }
}
