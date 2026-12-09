using System.Text.Json;
using Vosk;
using System.Threading.Channels;
using VozBridge.Config;

namespace VozBridge.Stt;

/// <summary>STT local com Vosk (modelo pequeno pt-BR). Sem Python, sem WSL, sem rede.</summary>
public sealed class VoskLocalProvider : ISttProvider
{
    private readonly ProviderConfig _config;
    // 200 frames de 100 ms (~20 s): se o decode atrasar, o áudio espera em vez de ser jogado
    // fora. Antes eram 32 frames com DropOldest, o que perdia palavras em silêncio.
    private const int MaxQueuedFrames = 200;
    private readonly Channel<byte[]> _audio = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(MaxQueuedFrames)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });

    private int _droppedFrames;

    private Model? _model;
    private VoskRecognizer? _recognizer;
    private CancellationTokenSource? _cts;
    private Task? _worker;
    private bool _nativeAbandoned;
    private bool _disposed;

    public VoskLocalProvider(ProviderConfig config) => _config = config;

    public string Id => "vosk";

    public event Action? UtteranceStarted;

    public event Action? UtteranceEnded;

    public event Action<string>? FinalText;

    public event Action<SttError>? Error;

    public string ResolvedModelPath =>
        string.IsNullOrWhiteSpace(_config.ModelPath)
            ? ProviderPresets.DefaultVoskModelPath()
            : _config.ModelPath.Trim();

    public static bool ValidateModel(string path, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "Caminho do modelo Vosk não configurado.";
            return false;
        }

        if (!Directory.Exists(path))
        {
            error = $"Pasta do modelo Vosk não encontrada: {path}";
            return false;
        }

        // Modelos Vosk usam dois layouts: <modelo>/am/final.mdl (clássico) ou
        // <modelo>/final.mdl na raiz (modelos "small" como vosk-model-small-pt-0.3).
        var classic = Path.Combine(path, "am", "final.mdl");
        var flat = Path.Combine(path, "final.mdl");
        if (!File.Exists(classic) && !File.Exists(flat))
        {
            error = $"Modelo Vosk inválido (falta am/final.mdl ou final.mdl): {path}";
            return false;
        }

        // Crash nativo (access violation) não é capturável: recusar ANTES de carregar.
        var rescore = Path.Combine(path, "rescore");
        if (Directory.Exists(rescore) &&
            (File.Exists(Path.Combine(rescore, "G.carpa")) || File.Exists(Path.Combine(rescore, "G.fst"))))
        {
            error = $"O modelo '{Path.GetFileName(path)}' traz rescore CARPA (rescore/G.carpa), que "
                + "derruba o nativo do Vosk no Windows (0xC0000005). Renomeie a pasta 'rescore' "
                + "para 'rescore.disabled' dentro do modelo e tente de novo.";
            return false;
        }

        return true;
    }

    public Task StartAsync(CancellationToken ct)
    {
        var path = ResolvedModelPath;
        if (!ValidateModel(path, out var error))
        {
            throw new SttConnectionException(error!);
        }

        try
        {
            // Modelo vem do cache: carregar 1,6 GB a cada F9 custaria segundos por ditado.
            _model = VoskModelCache.Get(path);
            _recognizer = new VoskRecognizer(_model, Audio.MicrophoneCapture.SampleRate);
        }
        catch (Exception ex)
        {
            _model = null;
            throw new SttConnectionException($"Falha ao carregar o modelo Vosk: {ex.Message}", inner: ex);
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _worker = Task.Run(() => WorkerLoopAsync(_recognizer, _cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public ValueTask PushAsync(ReadOnlyMemory<byte> pcm16, CancellationToken ct)
    {
        if (pcm16.IsEmpty)
        {
            return ValueTask.CompletedTask;
        }

        // Nunca bloquear o callback de áudio: se a fila encher, conta e avisa uma vez por segundo.
        if (!_audio.Writer.TryWrite(pcm16.ToArray()))
        {
            var dropped = Interlocked.Increment(ref _droppedFrames);
            if (dropped % 10 == 1)
            {
                Diagnostics.Log.Error(
                    $"Decode do Vosk mais lento que o áudio em tempo real: {dropped} frames descartados.");
            }
        }

        return ValueTask.CompletedTask;
    }

    private async Task WorkerLoopAsync(VoskRecognizer recognizer, CancellationToken ct)
    {
        try
        {
            while (await _audio.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                while (_audio.Reader.TryRead(out var frame))
                {
                    if (recognizer.AcceptWaveform(frame, frame.Length))
                    {
                        Emit(recognizer.Result());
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
            Diagnostics.Log.Error("Worker Vosk falhou", ex);
            Error?.Invoke(new SttError($"Falha no reconhecimento local: {ex.Message}", false));
        }
    }

    private void Emit(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                var value = text.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    FinalText?.Invoke(value.Trim());
                }
            }
        }
        catch (JsonException ex)
        {
            Diagnostics.Log.Error("Resultado Vosk inválido", ex);
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _audio.Writer.TryComplete();

        // Worker abandonado pode estar dentro de AcceptWaveform: nunca tocar nas nativas
        // depois disso (nem em chamadas repetidas de StopAsync via DisposeAsync).
        if (_nativeAbandoned)
        {
            return;
        }

        var worker = _worker;
        if (worker is not null)
        {
            try
            {
                await worker.WaitAsync(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Descartar recognizer/model enquanto o worker está dentro de AcceptWaveform
                // seria uso de memória nativa liberada: mantém os recursos até o processo sair.
                Diagnostics.Log.Error(
                    "Worker Vosk não terminou em 3 s; recursos nativos mantidos (sem dispose).");
                _nativeAbandoned = true;
                _worker = null;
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

        if (_recognizer is not null)
        {
            try
            {
                Emit(_recognizer.FinalResult());
            }
            catch (Exception ex)
            {
                Diagnostics.Log.Error("FinalResult Vosk falhou", ex);
            }

            _recognizer.Dispose();
            _recognizer = null;
        }

        // O Model é compartilhado pelo cache: não descartar aqui (só no encerramento).
        _model = null;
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
            Diagnostics.Log.Error("Falha ao descartar provider Vosk", ex);
        }

        _cts?.Dispose();
    }
}
