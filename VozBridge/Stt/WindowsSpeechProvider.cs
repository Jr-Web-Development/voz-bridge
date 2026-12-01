using Windows.Globalization;
using Windows.Media.SpeechRecognition;
using VozBridge.Config;

namespace VozBridge.Stt;

/// <summary>
/// Ditado com o motor de fala do Windows (o mesmo do Win+H): streaming, sem modelo local, RAM
/// praticamente nula e resultado quase instantâneo. O reconhecedor abre o microfone por conta
/// própria — nosso <see cref="Audio.MicrophoneCapture"/> não é usado neste transporte.
/// </summary>
public sealed class WindowsSpeechProvider : ISttProvider
{
    private readonly ProviderConfig _config;
    private SpeechRecognizer? _recognizer;
    private TaskCompletionSource<bool>? _stopped;
    private volatile bool _running;
    private volatile bool _wantRunning;
    private int _restarts;
    private bool _disposed;

    public WindowsSpeechProvider(ProviderConfig config) => _config = config;

    public string Id => "windows";

    public event Action<string>? FinalText;

    public event Action<SttError>? Error;

    /// <summary>Idioma pedido ao motor (tag BCP-47), ex.: pt-BR.</summary>
    public string LanguageTag =>
        string.IsNullOrWhiteSpace(_config.Language) ? "pt-BR" : _config.Language.Trim();

    public static bool IsSupported() =>
        SpeechRecognizer.SupportedTopicLanguages.Count > 0;

    public static IReadOnlyList<string> SupportedLanguages() =>
        SpeechRecognizer.SupportedTopicLanguages.Select(l => l.LanguageTag).ToList();

    public async Task StartAsync(CancellationToken ct)
    {
        if (!IsSupported())
        {
            throw new SttConnectionException(
                "O motor de fala do Windows não tem nenhum idioma instalado neste sistema.");
        }

        try
        {
            _recognizer = new SpeechRecognizer(new Language(LanguageTag));

            // Ditado livre exige uma restrição de tópico compilada; sem isso o motor recusa o start.
            // Sem isso a sessão contínua morre em ~5 s de silêncio (InitialSilenceTimeout padrão),
            // e o usuário aperta F9, demora a falar e o motor já encerrou.
            _recognizer.Timeouts.InitialSilenceTimeout = TimeSpan.FromMinutes(5);
            _recognizer.Timeouts.BabbleTimeout = TimeSpan.FromMinutes(5);
            _recognizer.Timeouts.EndSilenceTimeout = TimeSpan.FromSeconds(1);

            _recognizer.Constraints.Add(
                new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.Dictation, "dictation"));
            var compilacao = await _recognizer.CompileConstraintsAsync();
            if (compilacao.Status != SpeechRecognitionResultStatus.Success)
            {
                throw new SttConnectionException(
                    $"O motor de fala não compilou as restrições de ditado ({compilacao.Status}).");
            }

            _recognizer.HypothesisGenerated += OnHypothesis;
            _recognizer.ContinuousRecognitionSession.ResultGenerated += OnResultGenerated;
            _recognizer.ContinuousRecognitionSession.Completed += OnCompleted;
            _wantRunning = true;
            _restarts = 0;
            await _recognizer.ContinuousRecognitionSession.StartAsync();
            _running = true;
            Diagnostics.Log.Info(
                $"Windows Speech iniciado (idioma={LanguageTag}, microfone do próprio Windows).");
            LogInputDevices();
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new SttConnectionException(
                "O Windows negou acesso ao microfone para o motor de fala. Verifique "
                + "Configurações → Privacidade → Microfone.",
                inner: ex);
        }
        catch (Exception ex)
        {
            await DisposeRecognizerAsync();
            // HResult em hex: distingue permissão (0x80070005), pacote/identidade e idioma.
            throw new SttConnectionException(
                $"Falha ao iniciar o Windows Speech (HResult 0x{ex.HResult:X8}): {ex.Message}",
                inner: ex);
        }
    }

    private static void LogInputDevices()
    {
        try
        {
            using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(
                NAudio.CoreAudioApi.DataFlow.Capture,
                NAudio.CoreAudioApi.DeviceState.Active);
            var nomes = devices.Select(d => d.FriendlyName).ToList();
            var padrao = enumerator.HasDefaultAudioEndpoint(
                    NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.Role.Multimedia)
                ? enumerator.GetDefaultAudioEndpoint(
                    NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.Role.Multimedia).FriendlyName
                : "(sem padrão)";
            Diagnostics.Log.Info(
                $"[microfones] {nomes.Count}: {string.Join("; ", nomes)} | padrão={padrao}");
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao listar microfones", ex);
        }
    }

    private void OnHypothesis(SpeechRecognizer sender, SpeechRecognitionHypothesisGeneratedEventArgs args)
    {
        var hypothesis = args.Hypothesis;
        if (!string.IsNullOrWhiteSpace(hypothesis?.Text))
        {
            Diagnostics.Log.Info($"[parcial] {hypothesis.Text}");
        }
    }

    private void OnResultGenerated(
        SpeechContinuousRecognitionSession sender,
        SpeechContinuousRecognitionResultGeneratedEventArgs args)
    {
        var result = args.Result;
        Diagnostics.Log.Info(
            $"[resultado] status={result.Status} confiança={result.Confidence} "
            + $"texto='{result.Text}'");

        if (result.Status != SpeechRecognitionResultStatus.Success)
        {
            return;
        }

        var text = result.Text?.Trim();
        if (!string.IsNullOrEmpty(text))
        {
            FinalText?.Invoke(text!);
        }
    }

    private void OnCompleted(SpeechContinuousRecognitionSession sender, SpeechContinuousRecognitionCompletedEventArgs args)
    {
        _running = false;

        if (_wantRunning && args.Status == SpeechRecognitionResultStatus.TimeoutExceeded)
        {
            // Sessão contínua do Windows expira sozinha; enquanto o ditado está ligado, reinicia.
            if (_restarts >= 30)
            {
                Diagnostics.Log.Error($"Windows Speech reiniciou 30 vezes ({args.Status}); desistindo.");
                Error?.Invoke(new SttError(
                    $"Motor de fala do Windows encerrou repetidamente ({args.Status}).", true));
                _stopped?.TrySetResult(true);
                return;
            }

            _restarts++;
            Diagnostics.Log.Info(
                $"Windows Speech encerrou ({args.Status}); reiniciando sessão (tentativa {_restarts}).");
            _ = RestartSessionAsync();
            return;
        }

        if (args.Status != SpeechRecognitionResultStatus.Success)
        {
            Diagnostics.Log.Info($"Windows Speech encerrado com status {args.Status}.");
            Error?.Invoke(new SttError($"Motor de fala do Windows encerrou ({args.Status}).", false));
        }

        _stopped?.TrySetResult(true);
    }

    private async Task RestartSessionAsync()
    {
        try
        {
            await Task.Delay(150).ConfigureAwait(false);
            var recognizer = _recognizer;
            if (!_wantRunning || recognizer is null)
            {
                return;
            }

            await recognizer.ContinuousRecognitionSession.StartAsync();
            _running = true;
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao reiniciar a sessão do Windows Speech", ex);
        }
    }

    /// <summary>Nada a fazer: o áudio é capturado pelo próprio motor do Windows.</summary>
    public ValueTask PushAsync(ReadOnlyMemory<byte> pcm16, CancellationToken ct) => ValueTask.CompletedTask;

    public async Task StopAsync(CancellationToken ct)
    {
        var recognizer = _recognizer;
        if (recognizer is null)
        {
            return;
        }

        _wantRunning = false;
        _stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            if (_running)
            {
                await recognizer.ContinuousRecognitionSession.StopAsync();
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao parar o Windows Speech", ex);
        }

        await Task.WhenAny(_stopped.Task, Task.Delay(1500, ct));
        await DisposeRecognizerAsync();
    }

    private async Task DisposeRecognizerAsync()
    {
        var recognizer = _recognizer;
        _recognizer = null;
        _running = false;
        if (recognizer is null)
        {
            return;
        }

        try
        {
            recognizer.ContinuousRecognitionSession.ResultGenerated -= OnResultGenerated;
            recognizer.ContinuousRecognitionSession.Completed -= OnCompleted;
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao desassinar eventos do Windows Speech", ex);
        }

        try
        {
            recognizer.Dispose();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao descartar o Windows Speech", ex);
        }

        await Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync(CancellationToken.None);
    }
}
