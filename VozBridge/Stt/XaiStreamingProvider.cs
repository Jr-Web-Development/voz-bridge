using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using VozBridge.Config;

namespace VozBridge.Stt;

/// <summary>
/// Transporte streaming do xAI (<c>wss://api.x.ai/v1/stt</c>).
/// Emite texto apenas quando <c>is_final &amp;&amp; speech_final</c>, evitando duplicação de chunks.
/// </summary>
public sealed class XaiStreamingProvider : ISttProvider
{
    private static readonly TimeSpan CreatedTimeout = TimeSpan.FromSeconds(10);
    private static readonly int[] BackoffSeconds = { 1, 2, 5, 10, 30 };

    private readonly ProviderConfig _config;
    private readonly IReadOnlyList<string> _terms;
    private readonly int _endpointingMs;
    private readonly Channel<byte[]> _audio = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(16)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly object _stateGate = new();

    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private Task? _session;
    private Task? _sender;
    private TaskCompletionSource<bool>? _created;
    private TaskCompletionSource<bool>? _done;
    private TaskCompletionSource<bool>? _pendingFinal;
    private volatile bool _ready;
    private volatile bool _accepting;
    private volatile bool _stopping;
    private bool _everReady;
    private bool _disposed;

    public XaiStreamingProvider(ProviderConfig config, IEnumerable<string> terms, int endpointingMs)
    {
        _config = config;
        _terms = terms.ToList();
        _endpointingMs = endpointingMs;
    }

    public string Id => "xai";

    public event Action? UtteranceStarted;

    public event Action? UtteranceEnded;

    public event Action<string>? FinalText;

    public event Action<SttError>? Error;

    public async Task StartAsync(CancellationToken ct)
    {
        _created = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _stopping = false;
        _accepting = true;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var token = _cts.Token;
        _sender = Task.Run(() => SenderLoopAsync(token), CancellationToken.None);
        _session = Task.Run(() => SessionLoopAsync(token), CancellationToken.None);

        try
        {
            await _created!.Task.WaitAsync(CreatedTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _accepting = false;
            await ShutdownAsync().ConfigureAwait(false);
            throw new SttConnectionException("Tempo esgotado ao conectar ao serviço de transcrição (10 s).");
        }
    }

    public ValueTask PushAsync(ReadOnlyMemory<byte> pcm16, CancellationToken ct)
    {
        if (!_accepting || pcm16.IsEmpty)
        {
            return ValueTask.CompletedTask;
        }

        _audio.Writer.TryWrite(pcm16.ToArray());
        return ValueTask.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _stopping = true;
        _accepting = false;
        _audio.Writer.TryComplete();

        // Emergência: a sessão já foi cancelada, então não esperamos finalize/áudio final.
        if (_cts?.IsCancellationRequested == true)
        {
            await ShutdownAsync().ConfigureAwait(false);
            return;
        }

        // Drenar o áudio já enfileirado ANTES de finalizar: senão o PCM final chega depois
        // do `finalize`/`audio.done` e é descartado pelo servidor.
        if (_sender is not null)
        {
            var drained = await Task.WhenAny(_sender, Task.Delay(2000, ct)).ConfigureAwait(false) == _sender;
            if (!drained && !ct.IsCancellationRequested)
            {
                // Não drenou dentro do prazo: não enviamos controle como se o áudio tivesse saído.
                Diagnostics.Log.Error("Timeout ao drenar áudio antes do finalize; encerrando sessão.");
                _ready = false;
                DrainAudioQueue();
                RaiseError("Erro de conexão", fatal: false);
                await ShutdownAsync().ConfigureAwait(false);
                return;
            }
        }

        if (_ws is not { State: WebSocketState.Open })
        {
            await ShutdownAsync().ConfigureAwait(false);
            return;
        }

        _pendingFinal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await SendControlAsync("{\"type\":\"finalize\"}").ConfigureAwait(false);
        await Task.WhenAny(_pendingFinal.Task, Task.Delay(2500, ct)).ConfigureAwait(false);

        await SendControlAsync("{\"type\":\"audio.done\"}").ConfigureAwait(false);
        if (_done is not null)
        {
            await Task.WhenAny(_done.Task, Task.Delay(3000, ct)).ConfigureAwait(false);
        }

        await ShutdownAsync().ConfigureAwait(false);
    }

    private async Task ShutdownAsync()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            // ignorado
        }

        var ws = _ws;
        if (ws is not null)
        {
            try
            {
                if (ws.State == WebSocketState.Open)
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", closeCts.Token)
                        .ConfigureAwait(false);
                }
            }
            catch
            {
                // fechar é best-effort
            }

            try
            {
                ws.Dispose();
            }
            catch
            {
                // ignorado
            }
        }

        _ready = false;
        DrainAudioQueue();

        await AwaitQuietly(_sender).ConfigureAwait(false);
        await AwaitQuietly(_session).ConfigureAwait(false);
    }

    private static async Task AwaitQuietly(Task? task)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch
        {
            // encerramento não deve propagar exceções
        }
    }

    private async Task SessionLoopAsync(CancellationToken ct)
    {
        var attempt = 0;
        string? lastError = null;
        while (!ct.IsCancellationRequested && !_stopping)
        {
            try
            {
                await ConnectAsync(ct).ConfigureAwait(false);
                await ReceiveLoopAsync(ct).ConfigureAwait(false);
            }
            catch (SttConnectionException ex) when (ex.AuthFailure)
            {
                _ready = false;
                _accepting = false;
                _created?.TrySetException(ex);
                RaiseError(ex.Message, fatal: true);
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
                Diagnostics.Log.Error("Sessão STT xAI falhou", ex);
            }

            _ready = false;
            if (_stopping || ct.IsCancellationRequested)
            {
                return;
            }

            DrainAudioQueue();

            if (!_everReady)
            {
                var message = string.IsNullOrWhiteSpace(lastError)
                    ? "Não foi possível conectar ao serviço de transcrição."
                    : $"Não foi possível conectar ao serviço de transcrição: {lastError}";
                _accepting = false;
                _created?.TrySetException(new SttConnectionException(message));
                RaiseError(message, fatal: true);
                return;
            }

            RaiseError("Erro de conexão", fatal: false);
            var delay = BackoffSeconds[Math.Min(attempt, BackoffSeconds.Length - 1)];
            attempt++;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delay), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);

        var key = ApiKeyStore.Resolve(_config);
        if (!string.IsNullOrEmpty(key))
        {
            ws.Options.SetRequestHeader("Authorization", $"Bearer {key}");
        }

        try
        {
            await ws.ConnectAsync(BuildUri(), ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ws.Dispose();
            if (IsAuthFailure(ex))
            {
                throw new SttConnectionException(
                    "Credencial inválida ou ausente para o serviço de transcrição (401/403).",
                    authFailure: true,
                    ex);
            }

            throw new SttConnectionException($"Falha ao abrir o websocket: {ex.Message}", inner: ex);
        }

        _ws = ws;
    }

    private Uri BuildUri()
    {
        var baseUrl = string.IsNullOrWhiteSpace(_config.BaseUrl) ? "wss://api.x.ai/v1/stt" : _config.BaseUrl.Trim();
        var sb = new StringBuilder(baseUrl);
        var hasQuery = baseUrl.Contains('?');

        void Add(string key, string value)
        {
            sb.Append(hasQuery ? '&' : '?');
            hasQuery = true;
            sb.Append(key).Append('=').Append(Uri.EscapeDataString(value));
        }

        if (!string.IsNullOrWhiteSpace(_config.Model))
        {
            Add("model", _config.Model);
        }

        Add("encoding", "pcm");
        Add("sample_rate", "16000");
        Add("language", string.IsNullOrWhiteSpace(_config.Language) ? "pt-BR" : _config.Language);
        Add("interim_results", "false");
        Add("endpointing", _endpointingMs.ToString());
        Add("format", "true");

        foreach (var term in _terms)
        {
            if (string.IsNullOrWhiteSpace(term))
            {
                continue;
            }

            Add("keyterm", term);
        }

        return new Uri(sb.ToString());
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var ws = _ws ?? throw new InvalidOperationException("Websocket não conectado.");
        var buffer = new byte[8192];
        var message = new MemoryStream(8192);

        while (!ct.IsCancellationRequested)
        {
            message.SetLength(0);
            ValueWebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                message.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (message.Length == 0)
            {
                continue;
            }

            var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            HandleMessage(text);
        }
    }

    private void HandleMessage(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            Diagnostics.Log.Error("Mensagem STT inválida", ex);
            return;
        }

        using (doc)
        {
            var root = doc.RootElement;
            var type = ReadString(root, "type");
            switch (type)
            {
                case "transcript.created":
                    _ready = true;
                    _everReady = true;
                    _created?.TrySetResult(true);
                    break;

                case "transcript.partial":
                {
                    var isFinal = ReadBool(root, "is_final");
                    var speechFinal = ReadBool(root, "speech_final");
                    var text = ReadString(root, "text");
                    if (isFinal && speechFinal && !string.IsNullOrWhiteSpace(text))
                    {
                        lock (_stateGate)
                        {
                            _pendingFinal?.TrySetResult(true);
                        }

                        FinalText?.Invoke(text!.Trim());
                    }

                    break;
                }

                case "transcript.done":
                    lock (_stateGate)
                    {
                        _done?.TrySetResult(true);
                    }

                    break;

                case "error":
                {
                    var message = ReadString(root, "message")
                        ?? ReadString(root, "error")
                        ?? "Erro do serviço de transcrição.";
                    var fatal = ContainsAuthHint(message);
                    RaiseError(message, fatal);
                    lock (_stateGate)
                    {
                        _done?.TrySetResult(true);
                    }

                    break;
                }
            }
        }
    }

    /// <summary>Lê um campo direto no evento ou aninhado em <c>transcript</c>/<c>data</c>.</summary>
    private static JsonElement? FindField(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (root.TryGetProperty(name, out var direct))
        {
            return direct;
        }

        foreach (var container in new[] { "transcript", "data", "event" })
        {
            if (root.TryGetProperty(container, out var nested) && nested.ValueKind == JsonValueKind.Object &&
                nested.TryGetProperty(name, out var inner))
            {
                return inner;
            }
        }

        return null;
    }

    private static string? ReadString(JsonElement root, string name)
    {
        var field = FindField(root, name);
        return field?.ValueKind switch
        {
            JsonValueKind.String => field.Value.GetString(),
            JsonValueKind.Object => field.Value.ToString(),
            _ => null,
        };
    }

    private static bool ReadBool(JsonElement root, string name)
    {
        var field = FindField(root, name);
        return field?.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => bool.TryParse(field.Value.GetString(), out var parsed) && parsed,
            _ => false,
        };
    }

    private async Task SendControlAsync(string json)
    {
        var ws = _ws;
        if (ws is null || ws.State != WebSocketState.Open)
        {
            return;
        }

        var payload = Encoding.UTF8.GetBytes(json);
        await _sendLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await ws.SendAsync(payload, WebSocketMessageType.Text, true, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao enviar controle STT", ex);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task SenderLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!await _audio.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
                {
                    return;
                }

                while (_audio.Reader.TryRead(out var frame))
                {
                    await SendAudioAsync(frame, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // encerramento normal
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Loop de envio de áudio falhou", ex);
            _ready = false;
        }
    }

    private async Task SendAudioAsync(byte[] frame, CancellationToken ct)
    {
        var ws = _ws;
        if (!_ready || ws is null || ws.State != WebSocketState.Open)
        {
            return; // frames antigos são descartados, nunca acumulam backlog
        }

        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ws.SendAsync(frame, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            _ready = false;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void DrainAudioQueue()
    {
        while (_audio.Reader.TryRead(out _))
        {
            // descarta
        }
    }

    private void RaiseError(string message, bool fatal)
    {
        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        Error?.Invoke(new SttError(message, fatal));
    }

    internal static bool IsAuthFailure(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is HttpRequestException http &&
                http.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            {
                return true;
            }

            if (current is WebSocketException && ContainsAuthHint(current.Message))
            {
                return true;
            }
        }

        return ContainsAuthHint(ex.Message);
    }

    private static bool ContainsAuthHint(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return false;
        }

        return message.Contains("401", StringComparison.Ordinal)
            || message.Contains("403", StringComparison.Ordinal)
            || message.Contains("unauthor", StringComparison.OrdinalIgnoreCase)
            || message.Contains("forbidden", StringComparison.OrdinalIgnoreCase);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _accepting = false;
        _stopping = true;
        await ShutdownAsync().ConfigureAwait(false);
        _cts?.Dispose();
        _sendLock.Dispose();
    }
}
