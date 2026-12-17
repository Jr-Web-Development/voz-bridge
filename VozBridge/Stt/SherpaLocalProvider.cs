using System.Runtime.InteropServices;
using System.Threading.Channels;
using SherpaOnnx;
using VozBridge.Audio;
using VozBridge.Config;

namespace VozBridge.Stt;

/// <summary>
/// STT local com NVIDIA Parakeet TDT 0.6B v3 (ONNX int8 via sherpa-onnx): cobre português e já
/// devolve texto com pontuação e maiúsculas. Áudio fica só em memória (float[] para o recognizer).
/// </summary>
public sealed class SherpaLocalProvider : ISttProvider
{
    internal const string EncoderFile = "parakeet-enc.onnx";
    internal const string DecoderFile = "parakeet-dec.onnx";
    internal const string JoinerFile = "parakeet-join.onnx";
    internal const string TokensFile = "parakeet-tokens.txt";

    /// <summary>
    /// Teto por segmento enviado ao decode. Acima disso o custo cresce e a frase seguinte fica
    /// esperando na fila (o recognizer é serializado); fala contínua é cortada no ponto mais
    /// silencioso próximo do teto.
    /// </summary>
    private const int MaxUtteranceMs = 8_000;

    /// <summary>Janela (antes do teto) onde procuramos o ponto de corte mais silencioso.</summary>
    private const int SplitWindowMs = 3_000;

    /// <summary>Granularidade do corte: 100 ms.</summary>
    private const int SplitBlockMs = 100;

    /// <summary>Silêncio final descartado no envio: o endpointing guarda ~600 ms, só 150 úteis.</summary>
    private const int TailKeepMs = 150;
    private const int PrerollMs = 300;
    private const int MinSpeechMs = 300;

    private readonly ProviderConfig _config;
    private readonly int _endpointingMs;
    private readonly int _speechThreshold;
    private readonly bool _useVad;
    private readonly float _vadThreshold;

    private const int VadWindow = 512;

    /// <summary>Pré-roll do VAD: sem isso o segmento começa sem o ataque da fala e o texto perde
    /// maiúscula inicial e acentuação ("voz Bride" em vez de "Voz Bridge").</summary>
    private const int VadPrerollSamples = MicrophoneCapture.SampleRate * PrerollMs / 1000;

    private const int VadKeepSamples = MicrophoneCapture.SampleRate * 2;
    private readonly List<float> _vadBuffer = new();
    private readonly List<float> _vadRecent = new();
    private long _vadFedTotal;
    private VoiceActivityDetector? _vad;
    private bool _vadFalando;

    /// <summary>
    /// O Silero VAD nativo não é thread-safe. PushAsync pode chegar da thread do microfone e do
    /// drain do pré-buffer (UI) ao mesmo tempo; este lock serializa VAD e segmentação.
    /// </summary>
    private readonly object _feedLock = new();
    private bool _stopped;

    private readonly Channel<(float[] Samples, DateTimeOffset SpeechEndedAt, int AudioMs)> _utterances =
        Channel.CreateBounded<(float[], DateTimeOffset, int)>(
        new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });

    private readonly List<byte[]> _preroll = new();
    private readonly List<byte> _utterance = new();
    private int _prerollMs;
    private int _speechMs;
    private int _silenceMs;
    private bool _inUtterance;
    private DateTimeOffset? _lastVoicedAt;

    private OfflineRecognizer? _recognizer;
    private Task? _worker;
    private CancellationTokenSource? _cts;
    private bool _nativeAbandoned;
    private bool _disposed;

    public SherpaLocalProvider(ProviderConfig config, int endpointingMs, int speechThreshold,
        bool useSileroVad = false, float vadThreshold = 0.5f)
    {
        _config = config;
        _endpointingMs = endpointingMs;
        _speechThreshold = speechThreshold;
        _useVad = useSileroVad;
        _vadThreshold = vadThreshold;
    }

    /// <summary>Modelo Silero VAD (~630 KB) baixado para a pasta de modelos do app.</summary>
    public static string SileroVadPath => Path.Combine(AppPaths.ModelsDir, "silero-vad", "silero_vad.onnx");

    public string Id => "parakeet";

    public event Action? UtteranceStarted;

    public event Action? UtteranceEnded;

    public event Action<string>? FinalText;

    public event Action<SttError>? Error;

    /// <summary>Threads de decode: medido, 2..6 rende mais que ProcessorCount-1 neste i7 (HT).</summary>
    public static int DesiredThreads => Math.Clamp(Environment.ProcessorCount - 2, 2, 6);

    public static string ResolvedModelPath(ProviderConfig config) =>
        string.IsNullOrWhiteSpace(config.ModelPath)
            ? Path.Combine(AppPaths.ModelsDir, "parakeet-tdt-0.6b-v3")
            : config.ModelPath.Trim();

    public static bool ValidateModel(string path, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            error = $"Pasta do modelo Parakeet não encontrada: {path}";
            return false;
        }

        foreach (var file in new[] { EncoderFile, DecoderFile, JoinerFile, TokensFile })
        {
            if (!File.Exists(Path.Combine(path, file)))
            {
                error = $"Modelo Parakeet incompleto: falta {file} em {path}";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Carrega a ONNX Runtime do próprio app. Sem isso o sherpa resolve `onnxruntime.dll` no
    /// System32 (Windows ML, 1.17) e falha com "requested API version [28] is not available".
    /// </summary>
    public static void PreloadOnnxRuntime()
    {
        try
        {
            var local = Path.Combine(AppContext.BaseDirectory, "onnxruntime.dll");
            if (!File.Exists(local))
            {
                return;
            }

            NativeLibrary.Load(local);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao pré-carregar onnxruntime.dll", ex);
        }
    }

    /// <summary>
    /// Carrega o modelo em segundo plano no início do app (quando o provedor é local), para o
    /// primeiro F9 já responder na hora em vez de pagar 7–14 s de carga.
    /// </summary>
    private static Task? _preload;

    /// <summary>Pré-carga em andamento (o primeiro F9 espera por ela em vez de recarregar).</summary>
    public static Task? PreloadTask => _preload;

    public static void PreloadInBackground(ProviderConfig config)
    {
        if (!ValidateModel(ResolvedModelPath(config), out var error))
        {
            Diagnostics.Log.Info($"Pré-carga do Parakeet ignorada: {error}");
            return;
        }

        _preload = Task.Run(() =>
        {
            try
            {
                PreloadOnnxRuntime();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var recognizer = SherpaRecognizerCache.Get(ResolvedModelPath(config), DesiredThreads, out var hit);
                sw.Stop();

                // Aquecimento: a primeira inferência paga inicialização preguiçosa do ORT.
                // Precisa do DecodeLock: o mesmo recognizer é compartilhado e um F9 no meio da
                // pré-carga inicia o worker de decode — usar os dois ao mesmo tempo corrompe o nativo.
                var warm = System.Diagnostics.Stopwatch.StartNew();
                lock (SherpaRecognizerCache.DecodeLock)
                {
                    using var stream = recognizer.CreateStream();
                    stream.AcceptWaveform(
                        Audio.MicrophoneCapture.SampleRate,
                        new float[Audio.MicrophoneCapture.SampleRate]); // 1 s de silêncio
                    recognizer.Decode(stream);
                }

                warm.Stop();
                Diagnostics.Log.Info($"Parakeet aquecido em {warm.Elapsed.TotalSeconds:0.0} s (1 s de silêncio).");
                Diagnostics.Log.Info(hit
                    ? "Parakeet já estava em cache na pré-carga."
                    : $"Parakeet pré-carregado em {sw.Elapsed.TotalSeconds:0.0} s (primeiro F9 responde na hora).");
            }
            catch (Exception ex)
            {
                Diagnostics.Log.Error("Falha na pré-carga do Parakeet", ex);
            }
        });
    }

    public async Task StartAsync(CancellationToken ct)
    {
        var path = ResolvedModelPath(_config);
        if (!ValidateModel(path, out var error))
        {
            throw new SttConnectionException(error!);
        }

        PreloadOnnxRuntime();

        try
        {
            // Medido neste i7-8565U (4 núcleos/8 threads): com a máquina ocupada, 8 threads ficou
            // RTF 0,75 e 7 threads 0,52, contra 0,28 em 6 e 0,29 em 4 — hiperthread disputando.
            // Cap em 6 evita o pior caso sem perder o melhor caso em máquina ociosa.
            var threads = DesiredThreads;
            // Se a pré-carga do início do app ainda está rodando, espera por ELA: sem isso o F9
            // disputava o lock do cache e a tela ficava ~11 s sem responder ao primeiro acionamento.
            var preload = _preload;
            if (preload is { IsCompleted: false })
            {
                Diagnostics.Log.Info("Aguardando a pré-carga do Parakeet (primeiro F9 após abrir o app)…");
                // Espera de fato o carregamento E o aquecimento terminarem: só depois o worker
                // pode decodificar (o reconhecedor é compartilhado com a pré-carga).
                try
                {
                    await preload.WaitAsync(TimeSpan.FromSeconds(40), ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Diagnostics.Log.Info($"Pré-carga não concluída antes do ditado ({ex.GetType().Name}); seguindo.");
                }
            }

            // Cache: cada F9 cria um provider novo, e recarregar 640 MB custaria ~8 s por ditado.
            _recognizer = SherpaRecognizerCache.Get(path, threads, out var cacheHit);
            Diagnostics.Log.Info(cacheHit
                ? $"Parakeet reaproveitado do cache (threads={threads})."
                : $"Parakeet carregado do disco (threads={threads}).");
        }
        catch (Exception ex)
        {
            _recognizer = null;
            throw new SttConnectionException($"Falha ao carregar o Parakeet: {ex.Message}", inner: ex);
        }

        if (_useVad)
        {
            if (!File.Exists(SileroVadPath))
            {
                Diagnostics.Log.Info($"Silero VAD indisponível ({SileroVadPath}); seguindo com RMS.");
            }
            else
            {
                try
                {
                    // O VAD decide o corte de fala: MinSilenceDuration é o endpointing.
                    _vad = new VoiceActivityDetector(new VadModelConfig
                    {
                        SileroVad = new SileroVadModelConfig
                        {
                            Model = SileroVadPath,
                            Threshold = _vadThreshold,
                            MinSilenceDuration = _endpointingMs / 1000f,
                            MinSpeechDuration = MinSpeechMs / 1000f,
                            WindowSize = VadWindow,
                            MaxSpeechDuration = 20f,
                        },
                        SampleRate = MicrophoneCapture.SampleRate,
                        NumThreads = 1,
                        Provider = "cpu",
                        Debug = 0,
                    }, 60f);
                    Diagnostics.Log.Info(
                        $"Silero VAD ativo (silêncio mínimo {_endpointingMs} ms, limiar {_vadThreshold:0.00}).");
                }
                catch (Exception ex)
                {
                    _vad = null;
                    Diagnostics.Log.Error("Falha ao iniciar o Silero VAD; seguindo com RMS", ex);
                }
            }
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _worker = Task.Run(() => WorkerLoopAsync(_recognizer, _cts.Token), CancellationToken.None);
    }

    public ValueTask PushAsync(ReadOnlyMemory<byte> pcm16, CancellationToken ct)
    {
        if (pcm16.IsEmpty)
        {
            return ValueTask.CompletedTask;
        }

        lock (_feedLock)
        {
            if (!_stopped)
            {
                PushLocked(pcm16);
            }
        }

        return ValueTask.CompletedTask;
    }

    private void PushLocked(ReadOnlyMemory<byte> pcm16)
    {
        var samples = MemoryMarshal.Cast<byte, short>(pcm16.Span);
        if (samples.IsEmpty)
        {
            return;
        }

        if (_vad is not null)
        {
            FeedVad(samples);
            return;
        }

        long sum = 0;
        foreach (var sample in samples)
        {
            sum += (long)sample * sample;
        }

        var rms = (int)Math.Sqrt(sum / (double)samples.Length);
        var durationMs = samples.Length * 1000 / MicrophoneCapture.SampleRate;
        var voiced = rms >= _speechThreshold;
        var frameBytes = pcm16.ToArray();

        if (!_inUtterance)
        {
            if (!voiced)
            {
                AddPreroll(frameBytes, durationMs);
                return;
            }

            foreach (var prerollFrame in _preroll)
            {
                _utterance.AddRange(prerollFrame);
            }

            _preroll.Clear();
            _prerollMs = 0;
            _inUtterance = true;
            UtteranceStarted?.Invoke();
            _speechMs = 0;
            _silenceMs = 0;
        }

        _utterance.AddRange(frameBytes);

        if (voiced)
        {
            _speechMs += durationMs;
            _silenceMs = 0;
            _lastVoicedAt = DateTimeOffset.Now; // base para medir "delay fala -> texto"
        }
        else
        {
            _silenceMs += durationMs;
        }

        var totalMs = _utterance.Count / 2 * 1000 / MicrophoneCapture.SampleRate;
        if (totalMs >= MaxUtteranceMs || (_silenceMs >= _endpointingMs && _speechMs >= MinSpeechMs))
        {
            FlushUtterance();
        }

        return;
    }

    /// <summary>Enfileira um segmento de fala já cortado (VAD) ou uma utterance fechada por RMS.</summary>
    private void EnqueueUtterance(float[] samples, DateTimeOffset speechEndedAt)
    {
        var partes = SplitLong(samples, MaxUtteranceMs, MicrophoneCapture.SampleRate);
        for (var i = 0; i < partes.Count; i++)
        {
            // Cada parte é uma frase para efeito de pareamento: Started/Ended em pares.
            if (i > 0)
            {
                UtteranceStarted?.Invoke();
            }

            var audioMs = partes[i].Length * 1000 / MicrophoneCapture.SampleRate;
            if (!_utterances.Writer.TryWrite((partes[i], speechEndedAt, audioMs)))
            {
                Error?.Invoke(new SttError("Fila do Parakeet cheia: uma frase foi descartada.", false));
            }

            // Só anuncia o fim quando a frase realmente entrou na fila: o pareamento de alvo
            // (uma janela por frase) depende de 1 Started -> 1 Ended -> 1 FinalText.
            UtteranceEnded?.Invoke();
        }
    }

    /// <summary>
    /// Divide áudio acima de <paramref name="maxMs"/> no bloco de 100 ms mais silencioso dentro da
    /// janela de <see cref="SplitWindowMs"/> que antecede o teto — corte no silêncio não come palavra.
    /// </summary>
    internal static List<float[]> SplitLong(float[] samples, int maxMs, int sampleRate)
    {
        var resultado = new List<float[]>();
        var restante = samples;
        var amostrasPorMs = sampleRate / 1000.0;
        var maxAmostras = (int)(maxMs * amostrasPorMs);
        // Cauda curta não é decodificada sozinha: abaixo disso ela é fundida na parte anterior.
        var minAmostras = (int)(300 * amostrasPorMs);

        while (restante.Length > maxAmostras)
        {
            var bloco = Math.Max(1, (int)(SplitBlockMs * amostrasPorMs));
            var janelaInicio = Math.Max(bloco, maxAmostras - (int)(SplitWindowMs * amostrasPorMs));
            var melhorInicio = maxAmostras - bloco;
            var melhorEnergia = double.MaxValue;

            for (var inicio = janelaInicio; inicio + bloco <= maxAmostras; inicio += bloco)
            {
                double soma = 0;
                for (var i = inicio; i < inicio + bloco; i++)
                {
                    soma += (double)restante[i] * restante[i];
                }

                if (soma < melhorEnergia)
                {
                    melhorEnergia = soma;
                    melhorInicio = inicio;
                }
            }

            var corte = melhorInicio + bloco / 2;
            if (restante.Length - corte < minAmostras)
            {
                corte = restante.Length; // funde a sobra na parte atual
            }

            resultado.Add(restante[..corte]);
            restante = restante[corte..];
        }

        if (restante.Length > 0)
        {
            resultado.Add(restante);
        }

        return resultado;
    }

    private void FeedVad(ReadOnlySpan<short> samples)
    {
        foreach (var sample in samples)
        {
            _vadBuffer.Add(sample / 32768f);
        }

        while (_vadBuffer.Count >= VadWindow)
        {
            var window = new float[VadWindow];
            _vadBuffer.CopyTo(0, window, 0, VadWindow);
            _vadBuffer.RemoveRange(0, VadWindow);
            _vadRecent.AddRange(window);
            _vadFedTotal += VadWindow;
            if (_vadRecent.Count > VadKeepSamples)
            {
                _vadRecent.RemoveRange(0, _vadRecent.Count - VadKeepSamples);
            }

            _vad!.AcceptWaveform(window);
        }

        var falando = _vad!.IsSpeechDetected();
        if (falando && !_vadFalando)
        {
            UtteranceStarted?.Invoke();
        }

        _vadFalando = falando;
        if (falando)
        {
            _lastVoicedAt = DateTimeOffset.Now;
        }

        while (!_vad.IsEmpty())
        {
            var segment = _vad.Front();
            _vad.Pop();
            var segSamples = WithPreroll(segment);
            if (segSamples.Length * 1000 / MicrophoneCapture.SampleRate >= MinSpeechMs)
            {
                EnqueueUtterance(segSamples, _lastVoicedAt ?? DateTimeOffset.Now);
            }
        }
    }

    /// <summary>
    /// Segmento do VAD + os 300 ms imediatamente anteriores (mantidos no buffer recente): o
    /// ataque da fala carrega a capitalização e o contexto que o transducer usa para pontuar.
    /// </summary>
    private float[] WithPreroll(SpeechSegment segment)
    {
        var seg = segment.Samples ?? Array.Empty<float>();
        var oldest = _vadFedTotal - _vadRecent.Count;
        var from = Math.Max(oldest, segment.Start - VadPrerollSamples);
        var to = Math.Min(_vadFedTotal, segment.Start);
        if (to <= from)
        {
            return seg;
        }

        var count = (int)(to - from);
        var combined = new float[count + seg.Length];
        _vadRecent.CopyTo((int)(from - oldest), combined, 0, count);
        seg.CopyTo(combined, count);
        return combined;
    }

    private void AddPreroll(byte[] frame, int durationMs)
    {
        _preroll.Add(frame);
        _prerollMs += durationMs;
        while (_prerollMs > PrerollMs && _preroll.Count > 1)
        {
            var oldest = _preroll[0];
            _preroll.RemoveAt(0);
            _prerollMs -= oldest.Length / 2 * 1000 / MicrophoneCapture.SampleRate;
        }
    }

    private void FlushUtterance()
    {
        if (_utterance.Count > 0 && _speechMs >= MinSpeechMs)
        {
            // Corta o silêncio da cauda: o transducer paga por segundo de áudio enviado.
            var dropMs = Math.Max(0, _silenceMs - TailKeepMs);
            var dropBytes = dropMs * Audio.MicrophoneCapture.SampleRate / 1000 * 2;
            var keepBytes = Math.Max(0, _utterance.Count - dropBytes) & ~1;
            var pcmBytes = _utterance.GetRange(0, Math.Min(keepBytes, _utterance.Count)).ToArray();
            var audioMs = pcmBytes.Length / 2 * 1000 / Audio.MicrophoneCapture.SampleRate;
            var pcm = pcmBytes;
            var samples = new float[pcm.Length / 2];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8)) / 32768f;
            }

            EnqueueUtterance(samples, _lastVoicedAt ?? DateTimeOffset.Now);
        }

        _utterance.Clear();
        _speechMs = 0;
        _silenceMs = 0;
        _inUtterance = false;
        _preroll.Clear();
        _prerollMs = 0;
    }

    private async Task WorkerLoopAsync(OfflineRecognizer recognizer, CancellationToken ct)
    {
        try
        {
            while (await _utterances.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                while (_utterances.Reader.TryRead(out var item))
                {
                    var text = await Task.Run(() => Decode(recognizer, item.Samples), ct).ConfigureAwait(false);
                    var atraso = (DateTimeOffset.Now - item.SpeechEndedAt).TotalMilliseconds;
                    Diagnostics.Log.Info(
                        $"Delay fala->texto: {atraso:0} ms (áudio {item.AudioMs} ms, threads={DesiredThreads}).");
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        FinalText?.Invoke(text);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // encerramento normal
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Worker do Parakeet falhou", ex);
            Error?.Invoke(new SttError($"Falha no reconhecimento local: {ex.Message}", false));
        }
    }

    private static string Decode(OfflineRecognizer recognizer, float[] samples)
    {
        // Recognizer compartilhado pelo cache: um decode por vez.
        lock (SherpaRecognizerCache.DecodeLock)
        {
            using var stream = recognizer.CreateStream();
            stream.AcceptWaveform(MicrophoneCapture.SampleRate, samples);
            recognizer.Decode(stream);
            return stream.Result.Text?.Trim() ?? "";
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        lock (_feedLock)
        {
            _stopped = true;

            if (_vad is not null)
            {
                try
                {
                    _vad.Flush();
                    while (!_vad.IsEmpty())
                    {
                        var segment = _vad.Front();
                        _vad.Pop();
                        var segSamples = WithPreroll(segment);
                        if (segSamples.Length * 1000 / MicrophoneCapture.SampleRate >= MinSpeechMs)
                        {
                            EnqueueUtterance(segSamples, _lastVoicedAt ?? DateTimeOffset.Now);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Diagnostics.Log.Error("Falha ao descarregar o Silero VAD", ex);
                }

                _vad.Dispose();
                _vad = null;
            }
        }

        _utterances.Writer.TryComplete();

        if (_nativeAbandoned)
        {
            return;
        }

        var worker = _worker;
        if (worker is not null)
        {
            try
            {
                await worker.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _nativeAbandoned = true;
                _worker = null;
                Diagnostics.Log.Error(
                    "Worker do Parakeet não terminou; recognizer nativo mantido (sem dispose).");
                try
                {
                    _cts?.Cancel();
                }
                catch
                {
                    // ignorado
                }

                return;
            }
        }

        // Recognizer pertence ao cache: não descartar aqui.
        _recognizer = null;
        _worker = null;

        try
        {
            _cts?.Cancel();
        }
        catch
        {
            // ignorado
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao descartar o Parakeet", ex);
        }

        _cts?.Dispose();
    }
}
