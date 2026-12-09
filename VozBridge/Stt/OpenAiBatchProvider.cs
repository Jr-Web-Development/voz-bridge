using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Channels;
using VozBridge.Config;

namespace VozBridge.Stt;

/// <summary>
/// STT batch via API OpenAI-compatível (<c>POST {baseUrl}/audio/transcriptions</c>).
/// Segmenta o áudio por silêncio (VAD por RMS) e envia uma utterance por requisição.
/// </summary>
public sealed class OpenAiBatchProvider : ISttProvider
{
    private const int MaxUtteranceMs = 60_000;
    private const int PrerollMs = 300;
    private const int MinSpeechMs = 300;
    private const int MaxPromptChars = 1000;

    /// <summary>Silêncio final descartado antes de enviar (só 150 ms de cauda útil).</summary>
    private const int TailKeepMs = 150;

    private readonly ProviderConfig _config;
    private readonly string _providerId;
    private readonly IReadOnlyList<string> _terms;
    private readonly int _endpointingMs;
    private readonly int _speechThreshold;

    private readonly Channel<byte[]> _utterances = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(8)
        {
            // Utterance já segmentada é fala do usuário: nunca descartar em silêncio.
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

    private HttpClient? _http;
    private Task? _worker;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public OpenAiBatchProvider(
        string providerId,
        ProviderConfig config,
        IEnumerable<string> terms,
        int endpointingMs,
        int speechThreshold)
    {
        _providerId = providerId;
        _config = config;
        _terms = terms.ToList();
        _endpointingMs = endpointingMs;
        _speechThreshold = speechThreshold;
    }

    public string Id => _providerId;

    public event Action? UtteranceStarted;

    public event Action? UtteranceEnded;

    public event Action<string>? FinalText;

    public event Action<SttError>? Error;

    public Task StartAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_config.BaseUrl) ||
            !Uri.TryCreate(_config.BaseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new SttConnectionException("Base URL inválida para transcrição batch.");
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var key = ApiKeyStore.Resolve(_config);
        if (!string.IsNullOrEmpty(key))
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        _worker = Task.Run(() => WorkerLoopAsync(_http, _cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public ValueTask PushAsync(ReadOnlyMemory<byte> pcm16, CancellationToken ct)
    {
        if (pcm16.IsEmpty)
        {
            return ValueTask.CompletedTask;
        }

        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(pcm16.Span);
        if (samples.IsEmpty)
        {
            return ValueTask.CompletedTask;
        }

        long sum = 0;
        var peak = 0;
        foreach (var sample in samples)
        {
            sum += (long)sample * sample;
            var abs = Math.Abs((int)sample);
            if (abs > peak)
            {
                peak = abs;
            }
        }

        var rms = (int)Math.Sqrt(sum / (double)samples.Length);
        var durationMs = samples.Length * 1000 / Audio.MicrophoneCapture.SampleRate;
        var voiced = rms >= _speechThreshold;

        var frameBytes = pcm16.ToArray();

        if (!_inUtterance)
        {
            if (!voiced)
            {
                AddPreroll(frameBytes, durationMs);
                return ValueTask.CompletedTask;
            }

            // Inicia a utterance com o pré-roll acumulado; o frame atual entra uma única vez abaixo.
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
            _lastVoicedAt = DateTimeOffset.Now;
        }
        else
        {
            _silenceMs += durationMs;
        }

        var totalMs = _utterance.Count / 2 * 1000 / Audio.MicrophoneCapture.SampleRate;
        if (totalMs >= MaxUtteranceMs)
        {
            FlushUtterance();
            return ValueTask.CompletedTask;
        }

        if (_silenceMs >= _endpointingMs && _speechMs >= MinSpeechMs)
        {
            FlushUtterance();
        }

        return ValueTask.CompletedTask;
    }

    private void AddPreroll(byte[] frame, int durationMs)
    {
        _preroll.Add(frame);
        _prerollMs += durationMs;
        while (_prerollMs > PrerollMs && _preroll.Count > 1)
        {
            var oldest = _preroll[0];
            _preroll.RemoveAt(0);
            _prerollMs -= oldest.Length / 2 * 1000 / Audio.MicrophoneCapture.SampleRate;
        }
    }

    private void FlushUtterance() => FlushUtteranceCore();

    private void FlushUtteranceCore()
    {
        if (_utterance.Count > 0 && _speechMs >= MinSpeechMs)
        {
            var dropMs = Math.Max(0, _silenceMs - TailKeepMs);
            var dropBytes = dropMs * Audio.MicrophoneCapture.SampleRate / 1000 * 2;
            var keepBytes = Math.Max(0, _utterance.Count - dropBytes) & ~1;
            var pcm = _utterance.GetRange(0, Math.Min(keepBytes, _utterance.Count)).ToArray();
            if (_utterances.Writer.TryWrite(pcm))
            {
                // Pareamento 1:1 com o FinalText correspondente (alvo por frase).
                UtteranceEnded?.Invoke();
            }
            else
            {
                Error?.Invoke(new SttError(
                    "Fila de transcrição cheia: uma frase foi descartada.",
                    false));
            }
        }

        _utterance.Clear();
        _speechMs = 0;
        _silenceMs = 0;
        _inUtterance = false;
        _preroll.Clear();
        _prerollMs = 0;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        FlushUtterance();
        _utterances.Writer.TryComplete();

        var worker = _worker;
        if (worker is not null)
        {
            try
            {
                await worker.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                Diagnostics.Log.Error("Worker batch não terminou em 5 s");
            }
        }

        _http?.Dispose();
        _http = null;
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

    private async Task WorkerLoopAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            while (await _utterances.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                while (_utterances.Reader.TryRead(out var pcm))
                {
                    await TranscribeUtteranceAsync(http, pcm, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // encerramento normal
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Worker batch falhou", ex);
            Error?.Invoke(new SttError($"Falha na transcrição: {ex.Message}", false));
        }
    }

    private async Task TranscribeUtteranceAsync(HttpClient http, byte[] pcm, CancellationToken ct)
    {
        var wav = WavEncoder.ToWav(pcm, Audio.MicrophoneCapture.SampleRate, Audio.MicrophoneCapture.Channels, 16);
        var prompt = BuildPrompt();

        var audioSeconds = pcm.Length / 2.0 / Audio.MicrophoneCapture.SampleRate;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        (int Status, string Body) result;
        try
        {
            using var response = await PostAsync(http, _config, wav, prompt, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            result = ((int)response.StatusCode, body);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Error?.Invoke(new SttError($"Falha de rede na transcrição: {ex.Message}", false));
            return;
        }

        sw.Stop();
        Diagnostics.Log.Info(
            $"Transcrição {Id}: {sw.Elapsed.TotalSeconds:0.00} s para {audioSeconds:0.0} s de áudio "
            + $"(RTF {(audioSeconds > 0 ? sw.Elapsed.TotalSeconds / audioSeconds : 0):0.00}, HTTP {result.Status}).");
        if (_lastVoicedAt is not null)
        {
            Diagnostics.Log.Info(
                $"Delay fala->texto: {(DateTimeOffset.Now - _lastVoicedAt.Value).TotalMilliseconds:0} ms "
                + $"(áudio {audioSeconds * 1000:0} ms).");
        }

        if (result.Status == 401)
        {
            Error?.Invoke(new SttError(
                "Credencial inválida ou ausente para o serviço de transcrição (401).", true));
            return;
        }

        if (result.Status is 402 or 403)
        {
            // 403 do OpenRouter é limite de crédito, não chave inválida: dizer "credencial
            // inválida" nesse caso manda o usuário reconfigurar uma chave que está correta.
            var detail = Truncate(result.Body, 300);
            var quota = detail.Contains("limit", StringComparison.OrdinalIgnoreCase)
                || detail.Contains("quota", StringComparison.OrdinalIgnoreCase)
                || detail.Contains("insufficient", StringComparison.OrdinalIgnoreCase)
                || detail.Contains("balance", StringComparison.OrdinalIgnoreCase)
                || detail.Contains("credit", StringComparison.OrdinalIgnoreCase);
            var message = quota
                ? $"Sem crédito/limite no provedor ({result.Status}). A chave está válida: {detail}"
                : $"Provedor recusou a transcrição ({result.Status}): {detail}";
            Error?.Invoke(new SttError(message, true));
            return;
        }

        if (result.Status is < 200 or >= 300)
        {
            var detail = Truncate(result.Body, 500);
            Error?.Invoke(new SttError($"Serviço de transcrição respondeu {result.Status}: {detail}", false));
            return;
        }

        var text = ExtractText(result.Body);
        if (string.IsNullOrWhiteSpace(text))
        {
            Error?.Invoke(new SttError("Resposta de transcrição sem texto.", false));
            return;
        }

        FinalText?.Invoke(text.Trim());
    }

    private string BuildPrompt()
    {
        if (!_config.SendPrompt || _terms.Count == 0)
        {
            return "";
        }

        var terms = new List<string>();
        var length = 0;
        foreach (var term in _terms)
        {
            if (string.IsNullOrWhiteSpace(term))
            {
                continue;
            }

            if (length + term.Length + 2 > MaxPromptChars)
            {
                break;
            }

            terms.Add(term);
            length += term.Length + 2;
        }

        return string.Join(", ", terms);
    }

    private static string ExtractText(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("text", out var text) &&
                text.ValueKind == JsonValueKind.String)
            {
                return text.GetString() ?? "";
            }
        }
        catch (JsonException ex)
        {
            Diagnostics.Log.Error("Resposta de transcrição inválida", ex);
        }

        return "";
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];

    private static Task<HttpResponseMessage> PostAsync(
        HttpClient http,
        ProviderConfig config,
        byte[] wav,
        string prompt,
        CancellationToken ct)
    {
        var (body, contentType) = MultipartWriter.Build(config, wav, prompt);
        var content = new ByteArrayContent(body);
        content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        var url = $"{config.BaseUrl.TrimEnd('/')}/audio/transcriptions";
        return http.PostAsync(url, content, ct);
    }

    /// <summary>Envio isolado usado pelo <c>--test-connection</c>.</summary>
    public static async Task<(int Status, string Body)> TestTranscribeAsync(
        ProviderConfig config,
        byte[] wav,
        CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var key = ApiKeyStore.Resolve(config);
        if (!string.IsNullOrEmpty(key))
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        using var response = await PostAsync(http, config, wav, "", ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ((int)response.StatusCode, body);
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
            Diagnostics.Log.Error("Falha ao descartar provider batch", ex);
        }

        _cts?.Dispose();
    }
}
