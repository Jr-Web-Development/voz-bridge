namespace VozBridge.Stt;

public readonly record struct SttError(string Message, bool Fatal);

/// <summary>Falha ao iniciar a sessão de transcrição; <see cref="AuthFailure"/> indica 401/403.</summary>
public sealed class SttConnectionException : Exception
{
    public SttConnectionException(string message, bool authFailure = false, Exception? inner = null)
        : base(message, inner) => AuthFailure = authFailure;

    public bool AuthFailure { get; }
}

public interface ISttProvider : IAsyncDisposable
{
    string Id { get; }

    /// <summary>Conecta/carrega o modelo; retorna quando está pronto para receber áudio.</summary>
    Task StartAsync(CancellationToken ct);

    /// <summary>Enfileira um frame PCM16; nunca bloqueia a captura.</summary>
    ValueTask PushAsync(ReadOnlyMemory<byte> pcm16, CancellationToken ct);

    /// <summary>Faz flush e encerra a sessão.</summary>
    Task StopAsync(CancellationToken ct);

    /// <summary>Começou uma frase (fala detectada). Usado para fixar a janela de destino.</summary>
    event Action? UtteranceStarted;

    /// <summary>A frase foi fechada e enviada para decodificação.</summary>
    event Action? UtteranceEnded;

    /// <summary>Somente resultados finais.</summary>
    event Action<string>? FinalText;

    event Action<SttError>? Error;
}
