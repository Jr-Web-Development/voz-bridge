using VozBridge.Audio;
using VozBridge.Config;
using VozBridge.Input;
using VozBridge.Insertion;
using VozBridge.Stt;

namespace VozBridge.App;

/// <summary>
/// Máquina de estados do ditado: alvo capturado no início, áudio em memória,
/// inserção por clipboard e fila quando o alvo não está em foco.
/// </summary>
public sealed class DictationController : IAsyncDisposable
{
    private readonly UiDispatcher _dispatcher;
    private readonly MicrophoneCapture _mic;
    private readonly TextInserter _inserter;
    private readonly PendingQueue _queue;

    private AppSettings _settings;
    private ISttProvider? _provider;
    private TargetWindow? _target;

    /// <summary>Microfone pausado porque o foco está numa janela inválida (shell/desktop/nós).</summary>
    private bool _micPausadoPorFoco;

    /// <summary>Alvo capturado no início da frase corrente, publicado quando a frase é enfileirada.</summary>
    private TargetWindow? _alvoIniciadoFrase;

    /// <summary>Alvos das frases já enfileiradas (FIFO) — cada FinalText consome o seu.</summary>
    private readonly Queue<TargetWindow> _alvosDasFrases = new();
    private readonly object _alvosLock = new();
    private CancellationTokenSource? _sessionCts;
    private DictationState _state = DictationState.Disabled;
    private string _lastInserted = "";
    private readonly Dictionary<string, int> _unknownWords = new(StringComparer.OrdinalIgnoreCase);
    private IntPtr _lastHwnd = IntPtr.Zero;
    private bool _transitioning;

    private DateTimeOffset _ultimoSalvamentoDePalavras = DateTimeOffset.MinValue;

    /// <summary>
    /// Última janela externa válida vista em foco. Permite ativar o ditado pelo menu da bandeja
    /// (quando o foco está na barra de tarefas) usando a janela que o usuário estava usando.
    /// </summary>
    private TargetWindow? _ultimoAlvo;

    /// <summary>Chamado quando a lista de palavras a revisar muda (o app grava no disco).</summary>
    public Action? SettingsChanged { get; set; }

    public DictationController(
        UiDispatcher dispatcher,
        AppSettings settings,
        TextInserter inserter,
        PendingQueue queue)
    {
        _dispatcher = dispatcher;
        _settings = settings;
        _inserter = inserter;
        _queue = queue;
        _mic = new MicrophoneCapture();
        _mic.OnPcm16 += OnPcm16;
        _queue.Changed += () => StateChanged?.Invoke();
    }

    public event Action? StateChanged;

    public event Action<string>? Notify;

    public DictationState State => _state;

    public DictationState EffectiveState => StatusPresenter.Effective(_state, _queue.Count);

    public PendingQueue Queue => _queue;

    public MicrophoneCapture Microphone => _mic;

    public AppSettings Settings => _settings;

    public bool IsDictating => _state is DictationState.Active or DictationState.Connecting;

    /// <summary>Microfone aberto agora (false quando pausado por foco inválido).</summary>
    public bool IsCapturingAudio => _mic.IsRecording;

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        if (!IsDictating && _provider is not null)
        {
            _ = DisposeProviderAsync();
        }

        // Trocou para um provedor de nuvem? Libera o modelo local que ficaria ocupando ~1 GB.
        var transport = ProviderPresets.TransportOf(settings.ProviderId);
        if (transport != SttTransport.SherpaLocal)
        {
            ReleaseLocalModels(automatic: true);
        }
    }

    /// <summary>
    /// Solta o modelo local (Parakeet, ~1 GB) da memória. Chamado ao trocar para nuvem,
    /// pelo menu "Liberar modelo da memória" e ao sair. O próximo F9 local recarrega.
    /// </summary>
    public static (double Before, double After) ReleaseLocalModels(bool automatic = false)
    {
        var before = 0.0;
        var after = 0.0;
        try
        {
            using var proc = System.Diagnostics.Process.GetCurrentProcess();
            proc.Refresh();
            before = proc.WorkingSet64 / 1048576.0;

            // Chamado apenas com o ditado parado (menu checa IsDictating).
            SherpaRecognizerCache.Unload();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            proc.Refresh();
            after = proc.WorkingSet64 / 1048576.0;
            Diagnostics.Log.Info(
                $"Modelo local liberado{(automatic ? " (troca para nuvem)" : "")}: RAM {before:F0} → {after:F0} MB.");
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao liberar modelo local", ex);
        }

        return (before, after);
    }

    /// <param name="permitirUltimoAlvo">
    /// Só o menu da bandeja passa true: ali o foco está na barra de tarefas e o alvo é a última
    /// janela externa ativa. O F9 direto mantém a recusa quando não há janela válida em foco.
    /// </param>
    public Task ToggleAsync(bool permitirUltimoAlvo = false) =>
        IsDictating ? StopAsync() : StartAsync(permitirUltimoAlvo);

    public async Task StartAsync(bool permitirUltimoAlvo = false)
    {
        if (_transitioning || IsDictating)
        {
            return;
        }

        if (!TargetWindow.TryCapture(out var target, out var error))
        {
            // Atalho/menu com o foco na bandeja: usa a última janela externa que estava ativa.
            if (permitirUltimoAlvo && _ultimoAlvo is { } anterior
                && TargetWindow.TryValidate(anterior.Hwnd, out var validado, out _))
            {
                target = validado;
                Notify?.Invoke($"Ditado na última janela ativa: {validado.Title}.");
            }
            else
            {
                Notify?.Invoke(error ?? "Janela de destino inválida.");
                return;
            }
        }

        var providerId = _settings.ProviderId;
        var config = _settings.ProviderOrDefault(providerId);
        if (ProviderPresets.RequiresKey(providerId) && !string.IsNullOrWhiteSpace(config.KeyEnv))
        {
            var key = ApiKeyStore.Resolve(config);
            if (string.IsNullOrEmpty(key))
            {
                SetState(DictationState.ConnectionError);
                Notify?.Invoke(KeyEnvRules.IsValidName(config.KeyEnv)
                    ? $"Variável de ambiente {config.KeyEnv} não definida."
                    : "A busca da chave está configurada com um valor, não com o nome da "
                      + "variável. Use o nome (ex.: OPENCODE_API_KEY) e defina a chave com setx.");
                return;
            }
        }

        _transitioning = true;
        _target = target;
        _lastInserted = "";
        _lastHwnd = IntPtr.Zero;
        SetState(DictationState.Connecting);

        _sessionCts?.Dispose();
        _sessionCts = new CancellationTokenSource();
        var ct = _sessionCts.Token;

        var provider = CreateProvider();
        _provider = provider;
        lock (_preBufferLock)
        {
            _providerReady = false;
            _preBuffer.Clear();
        }
        provider.UtteranceStarted += OnUtteranceStarted;
        provider.UtteranceEnded += OnUtteranceEnded;
        provider.FinalText += OnFinalText;
        provider.Error += OnProviderError;

        // Microfone primeiro: o aquecimento do Parakeet leva ~0,3–0,5 s e quem fala logo depois do
        // F9 perdia o início da frase. Os quadros ficam no pré-buffer até o provider ficar pronto.
        try
        {
            _mic.Start();
        }
        catch (MicrophoneUnavailableException ex)
        {
            await DisposeProviderAsync();
            SetState(DictationState.Disabled);
            Notify?.Invoke(ex.Message);
            _transitioning = false;
            return;
        }

        try
        {
            await provider.StartAsync(ct);
        }
        catch (Exception ex)
        {
            var message = ex is SttConnectionException sce
                ? sce.Message
                : $"Falha ao iniciar a transcrição: {ex.Message}";
            Diagnostics.Log.Error("Início do provider falhou", ex);
            _mic.Stop();
            await DisposeProviderAsync();
            SetState(DictationState.ConnectionError);
            Notify?.Invoke(message);
            _transitioning = false;
            return;
        }

        if (ct.IsCancellationRequested)
        {
            _mic.Stop();
            await DisposeProviderAsync();
            SetState(DictationState.Disabled);
            _transitioning = false;
            return;
        }

        // DrainPreBuffer marca _providerReady e libera o pré-buffer sob o mesmo lock (ver OnPcm16).
        DrainPreBuffer();
        SetState(DictationState.Active);
        _transitioning = false;
    }

    public async Task StopAsync()
    {
        if (_transitioning)
        {
            return;
        }

        _transitioning = true;
        lock (_preBufferLock)
        {
            _providerReady = false;
            _preBuffer.Clear();
        }

        try
        {
            _mic.Stop();
        _micPausadoPorFoco = false;
        lock (_alvosLock)
        {
            _alvosDasFrases.Clear();
            _alvoIniciadoFrase = null;
        }

            // Encerramento normal: o flush depende do token da sessão ainda ativo.
            // O cancelamento imediato é exclusivo da parada de emergência.
            var provider = _provider;
            if (provider is not null)
            {
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    await provider.StopAsync(timeout.Token);
                }
                catch (Exception ex)
                {
                    Diagnostics.Log.Error("Falha ao encerrar provider", ex);
                }
            }

            try
            {
                _sessionCts?.Cancel();
            }
            catch
            {
                // ignorado
            }

            await DisposeProviderAsync();
            _target = null;
            if (_unknownWords.Count > 0)
            {
                var resumo = string.Join(", ", _unknownWords.OrderByDescending(kv => kv.Value)
                    .Select(kv => $"{kv.Key} ({kv.Value}x)"));
                Diagnostics.Log.Info($"Palavras suspeitas da sessão: {resumo}");
            }

            SetState(_queue.Count > 0 ? DictationState.AwaitingInsertion : DictationState.Disabled);
        }
        finally
        {
            _transitioning = false;
        }
    }

    public async Task EmergencyStopAsync()
    {
        _transitioning = true;
        try
        {
            try
            {
                _sessionCts?.Cancel();
            }
            catch
            {
                // ignorado
            }

            _mic.Stop();
            lock (_preBufferLock)
            {
                _providerReady = false;
                _preBuffer.Clear();
            }

            var provider = _provider;
            if (provider is not null)
            {
                try
                {
                    await provider.StopAsync(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Diagnostics.Log.Error("Falha no encerramento de emergência", ex);
                }
            }

            await DisposeProviderAsync();
            _target = null;
            if (_unknownWords.Count > 0)
            {
                var resumo = string.Join(", ", _unknownWords.OrderByDescending(kv => kv.Value)
                    .Select(kv => $"{kv.Key} ({kv.Value}x)"));
                Diagnostics.Log.Info($"Palavras suspeitas da sessão: {resumo}");
            }

            SetState(_queue.Count > 0 ? DictationState.AwaitingInsertion : DictationState.Disabled);
            Notify?.Invoke("Ditado interrompido (emergência).");
        }
        finally
        {
            _transitioning = false;
        }
    }

    /// <summary>
    /// Tenta escoar a fila para a janela em foco AGORA. Necessário porque o evento de troca de foco
    /// não dispara quando o alvo já estava em foreground (caso real: 10 textos presos na fila).
    /// </summary>
    public void TryFlushForForeground()
    {
        if (_queue.Count == 0)
        {
            return;
        }

        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero)
        {
            return;
        }

        if (!_queue.Snapshot().Any(item => item.Hwnd == fg))
        {
            return;
        }

        _ = PastePendingAsync(fg);
    }

    /// <summary>Auto-colagem quando a janela com textos pendentes volta a ficar ativa.</summary>
    public void HandleForegroundChanged(IntPtr hwnd)
    {
        // Memoriza a última janela externa válida, mesmo sem fila pendente: é ela que o menu
        // da bandeja vai usar quando o F9 for acionado com o foco na barra de tarefas.
        if (TargetWindow.TryValidate(hwnd, out var valido, out _))
        {
            _ultimoAlvo = valido;

            // Modo fixo: o alvo NÃO muda com o foco e o microfone nunca é fechado/reaberto —
            // reabrir o dispositivo a cada troca de janela era a origem das travadas. Sem return:
            // o fluxo segue até a auto-colagem da fila no fim do método.
            if (IsDictating && _settings.FixedTargetWindow)
            {
                if (_micPausadoPorFoco)
                {
                    try
                    {
                        _mic.Start();
                        _micPausadoPorFoco = false;
                        Diagnostics.Log.Info("Escuta retomada (modo janela fixa).");
                    }
                    catch (Exception ex)
                    {
                        Diagnostics.Log.Error("Falha ao retomar o microfone", ex);
                    }
                }
            }
            // Ditando: o alvo acompanha a janela em foco. Se você muda para outra janela de texto,
            // a próxima fala já vai para ela (antes o texto voltava para a janela original).
            else if (IsDictating)
            {
                if (_target?.Hwnd != valido.Hwnd)
                {
                    _target = valido;
                    Diagnostics.Log.Info($"Alvo atualizado para '{valido.Title}'.");
                }

                if (_micPausadoPorFoco)
                {
                    try
                    {
                        _mic.Start();
                        _micPausadoPorFoco = false;
                        Diagnostics.Log.Info($"Escuta retomada (foco em '{valido.Title}').");
                    }
                    catch (Exception ex)
                    {
                        Diagnostics.Log.Error("Falha ao retomar o microfone", ex);
                    }
                }
            }
        }
        else if (IsDictating && !_micPausadoPorFoco && !_settings.FixedTargetWindow)
        {
            // Foco foi para a barra de tarefas/desktop/nosso app: fecha o microfone, mantendo a
            // sessão de STT viva (nenhum provider é reiniciado).
            try
            {
                _mic.Stop();
                _micPausadoPorFoco = true;
                Diagnostics.Log.Info("Escuta pausada: foco sem janela de destino.");
            }
            catch (Exception ex)
            {
                Diagnostics.Log.Error("Falha ao pausar o microfone", ex);
            }
        }

        if (hwnd == IntPtr.Zero || _queue.Count == 0)
        {
            return;
        }

        if (!_queue.Snapshot().Any(item => item.Hwnd == hwnd))
        {
            return;
        }

        _ = PastePendingAsync(hwnd);
    }

    public Task<int> PasteForActiveWindowAsync() =>
        _queue.PasteForActiveWindowAsync(_settings.PasteChord);

    private async Task PastePendingAsync(IntPtr hwnd)
    {
        var pasted = await _queue.PasteForForegroundAsync(hwnd, _settings.PasteChord);
        if (pasted > 0)
        {
            // Antes isso só aparecia em balão: sem linha no log não dava para provar o flush.
            Diagnostics.Log.Info($"Fila escoada: {pasted} texto(s) colado(s) em '{NativeMethods.WindowTitle(hwnd)}' (restam {_queue.Count}).");
        }
        else
        {
            Diagnostics.Log.Info($"Fila não colada para '{NativeMethods.WindowTitle(hwnd)}' (nenhum item desse alvo ou inserção falhou).");
        }

        StateChanged?.Invoke();
    }

    private ISttProvider CreateProvider()
    {
        var config = _settings.ProviderOrDefault(_settings.ProviderId);
        return ProviderPresets.TransportOf(_settings.ProviderId) switch
        {
            SttTransport.SherpaLocal => new SherpaLocalProvider(
                config,
                _settings.EndpointingMs,
                _settings.SpeechThreshold,
                _settings.UseSileroVad,
                _settings.VadThreshold),
            SttTransport.OpenAiBatch => new OpenAiBatchProvider(
                _settings.ProviderId,
                config,
                _settings.Terms,
                _settings.EndpointingMs,
                _settings.SpeechThreshold),
            _ => throw new InvalidOperationException("transporte não suportado"),
        };
    }

    /// <summary>
    /// Enquanto o provider aquece (Parakeet ~0,3–0,5 s), os quadros ficam neste buffer para que
    /// quem começa a falar logo após o F9 não perca o início da frase. Teto de 3 s.
    /// </summary>
    private readonly List<byte[]> _preBuffer = new();
    private readonly object _preBufferLock = new();
    private bool _providerReady;
    private bool _preBufferOverflowLogged;
    // 10 s: cobre o primeiro F9 enquanto a pré-carga do modelo ainda termina (~11 s observados).
    private const int PreBufferMaxBytes = 10 * 16000 * 2;

    private void OnPcm16(byte[] frame)
    {
        var provider = _provider;
        if (provider is null)
        {
            return;
        }

        // Único lock cobre "guarda no pré-buffer ou envia ao provider". Sem isso a thread do
        // microfone chamava PushAsync (Silero VAD nativo, não thread-safe) no mesmo instante em
        // que a UI esvaziava o pré-buffer — origem do crash 0xC0000005 em AcceptWaveform.
        lock (_preBufferLock)
        {
            if (!_providerReady)
            {
                var total = _preBuffer.Sum(f => f.Length);
                if (total + frame.Length <= PreBufferMaxBytes)
                {
                    _preBuffer.Add(frame);
                }
                else if (!_preBufferOverflowLogged)
                {
                    _preBufferOverflowLogged = true;
                    Diagnostics.Log.Info(
                        "Pré-buffer cheio (10 s): o restante do áudio enquanto o modelo carrega é descartado.");
                }

                return;
            }

            _ = provider.PushAsync(frame, _sessionCts?.Token ?? CancellationToken.None);
        }
    }

    /// <summary>Libera o áudio acumulado antes de o provider ficar pronto, na ordem original.</summary>
    private void DrainPreBuffer()
    {
        var provider = _provider;
        if (provider is null)
        {
            return;
        }

        var pendentes = new List<byte[]>();
        lock (_preBufferLock)
        {
            pendentes = new List<byte[]>(_preBuffer);
            _preBuffer.Clear();
            _preBufferOverflowLogged = false;
            _providerReady = true;

            // Empurra os quadros retidos AINDA sob o lock: nenhum quadro novo chega ao provider
            // antes destes e não existem dois PushAsync simultâneos.
            foreach (var frame in pendentes)
            {
                _ = provider.PushAsync(frame, _sessionCts?.Token ?? CancellationToken.None);
            }
        }

        if (pendentes.Count > 0)
        {
            Diagnostics.Log.Info($"Pré-buffer liberado: {pendentes.Count} quadro(s) anteriores ao aquecimento.");
        }
    }

    /// <summary>
    /// Chamado quando uma frase começa: fixa a janela de destino dela. Trocar de janela no meio da
    /// fala passa a valer só para a próxima frase.
    /// </summary>
    private void OnUtteranceStarted()
    {
        // Modo fixo: a frase pertence à janela em que o ditado foi ativado, mesmo que o foco
        // tenha mudado no meio.
        _alvoIniciadoFrase = _settings.FixedTargetWindow ? _target : _target ?? _ultimoAlvo;
    }

    /// <summary>A frase foi fechada e enfileirada: o alvo dela entra na fila de pareamento.</summary>
    private void OnUtteranceEnded()
    {
        var alvo = _alvoIniciadoFrase;
        _alvoIniciadoFrase = null;
        if (alvo is null)
        {
            return;
        }

        lock (_alvosLock)
        {
            if (_alvosDasFrases.Count >= 8)
            {
                _alvosDasFrases.Dequeue(); // descarta o mais antigo em vez de crescer sem limite
            }

            _alvosDasFrases.Enqueue(alvo.Value);
        }
    }

    private TargetWindow? ProximoAlvoDeFrase()
    {
        lock (_alvosLock)
        {
            return _alvosDasFrases.Count > 0 ? _alvosDasFrases.Dequeue() : null;
        }
    }

    private void OnFinalText(string text)
    {
        var recebidoEm = DateTimeOffset.Now;
        _dispatcher.Post(() => HandleFinalText(text, recebidoEm));
    }

    private void OnProviderError(SttError error)
    {
        void Handle()
        {
            Diagnostics.Log.Info($"Erro do provider: {error.Message} (fatal={error.Fatal})");
            if (error.Fatal)
            {
                SetState(DictationState.ConnectionError);
                Notify?.Invoke(error.Message);
                _ = StopAfterFatalAsync();
                return;
            }

            if (_state is DictationState.Active or DictationState.Connecting)
            {
                SetState(DictationState.ConnectionError);
            }

            Notify?.Invoke(error.Message);
        }

        _dispatcher.Post(Handle);
    }

    private async Task StopAfterFatalAsync()
    {
        if (_transitioning)
        {
            return;
        }

        await StopAsync();
        if (_state == DictationState.Disabled)
        {
            SetState(DictationState.ConnectionError);
        }
    }

    private void HandleFinalText(string raw, DateTimeOffset recebidoEm = default)
    {
        var normalized = TextNormalizer.Apply(raw, _settings.Corrections).Trim();
        // Pacote técnico fixo (termos em inglês que o modelo aportuguesa), aplicado sempre.
        var comTecnicos = _settings.EnableTechPack
            ? TechLexicon.Apply(normalized, _settings.Corrections)
            : normalized;
        if (!string.Equals(comTecnicos, normalized, StringComparison.Ordinal))
        {
            Diagnostics.Log.Info("Pacote técnico aplicado na saída.");
            normalized = comTecnicos;
        }

        if (normalized.Length == 0)
        {
            return;
        }

        if (_state == DictationState.ConnectionError && IsDictating)
        {
            SetState(DictationState.Active);
        }

        var target = _settings.FixedTargetWindow ? _target : ProximoAlvoDeFrase() ?? _target;
        if (target is null)
        {
            return;
        }

        normalized = ApplyAutomaticSuggestions(normalized);
        ReportUnknownWords(normalized);

        var previous = _lastHwnd == target.Value.Hwnd ? _lastInserted : null;
        var text = TextNormalizer.WithSeparation(normalized, previous);

        // Sem pré-checagem de foco: TryInsert já valida o foco primeiro e registra o motivo da
        // falha (LastFailure), evitando curto-circuito que apagava a causa no log.
        if (_inserter.TryInsert(text, target.Value.Hwnd, _settings.PasteChord))
        {
            _lastHwnd = target.Value.Hwnd;
            _lastInserted = text;
            // Sem conteúdo (privacidade): só tamanho e janela, para distinguir "entrou" de "fila".
            // Segunda metade do delay: o provider já logou fala->texto; aqui é texto->inserido.
            var etapa = recebidoEm == default ? 0 : (DateTimeOffset.Now - recebidoEm).TotalMilliseconds;
            Diagnostics.Log.Info(
                $"Texto inserido ({text.Length} caracteres) em '{target.Value.Title}' "
                + $"(etapa de inserção {etapa:0} ms).");
            return;
        }

        // Quando o alvo não está em foco nem chamamos TryInsert (curto-circuito), então LastFailure
        // fica nulo e o log dizia "motivo desconhecido": aqui o motivo é explícito.
        var reason = _inserter.LastFailure ?? "motivo desconhecido";
        Diagnostics.Log.Info($"Inserção não feita ({reason}); texto enfileirado para '{target.Value.Title}'.");
        _queue.Enqueue(text, target.Value);
        SetState(_state);
    }

    /// <summary>
    /// Quando habilitado, troca automaticamente palavras desconhecidas por sugestões de 1 letra
    /// (mínimo 5 letras, para não arriscar em palavra curta). Desligado por padrão.
    /// </summary>
    private string ApplyAutomaticSuggestions(string text)
    {
        if (!_settings.AutoApplySuggestions)
        {
            return text;
        }

        var unknown = SpellingHints.UnknownWords(text, AllowedWords());
        foreach (var word in unknown)
        {
            if (word.Length < 5)
            {
                continue;
            }

            var sugestao = SpellingHints.SuggestClosest(word);
            if (sugestao is null || string.Equals(sugestao, word, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var replaced = ReplaceWholeWord(text, word, sugestao);
            if (!ReferenceEquals(replaced, text))
            {
                Diagnostics.Log.Info($"Sugestão aplicada automaticamente: {word} → {sugestao}");
                text = replaced;
            }
        }

        return text;
    }

    private static string ReplaceWholeWord(string text, string target, string replacement)
    {
        var sb = new System.Text.StringBuilder(text.Length + 8);
        var i = 0;
        var changed = false;
        while (i < text.Length)
        {
            var boundaryBefore = i == 0 || !char.IsLetterOrDigit(text[i - 1]);
            if (boundaryBefore &&
                i + target.Length <= text.Length &&
                string.Compare(text, i, target, 0, target.Length, StringComparison.OrdinalIgnoreCase) == 0 &&
                (i + target.Length == text.Length || !char.IsLetterOrDigit(text[i + target.Length])))
            {
                sb.Append(replacement);
                i += target.Length;
                changed = true;
                continue;
            }

            sb.Append(text[i]);
            i++;
        }

        return changed ? sb.ToString() : text;
    }

    private IEnumerable<string> AllowedWords() => AllowedVocabulary.For(_settings);

    /// <summary>
    /// Registra no log as palavras que não estão na lista pt-BR, para o usuário transformar em
    /// regras de Correção. Não altera o texto (o modelo local não aprende e vocabulário não pega).
    /// </summary>
    private void ReportUnknownWords(string text)
    {
        var unknown = SpellingHints.UnknownWords(text, AllowedWords());
        if (unknown.Count == 0)
        {
            return;
        }

        foreach (var word in unknown)
        {
            _unknownWords[word] = _unknownWords.TryGetValue(word, out var n) ? n + 1 : 1;
            _settings.PendingWords[word] = _unknownWords[word];
        }

        // Grava no máximo a cada 5 s: ditado contínuo não deve escrever JSON a cada palavra.
        if (DateTimeOffset.Now - _ultimoSalvamentoDePalavras > TimeSpan.FromSeconds(5))
        {
            _ultimoSalvamentoDePalavras = DateTimeOffset.Now;
            _settings.Normalize();
            try
            {
                SettingsChanged?.Invoke();
            }
            catch (Exception ex)
            {
                Diagnostics.Log.Error("Falha ao salvar as palavras a revisar", ex);
            }
        }

        // Mostra a sugestão de grafia quando existir (ex.: Tudu -> tudo), para o usuário só
        // confirmar em vez de digitar a correção.
        var detalhes = unknown.Select(w =>
        {
            var sugestao = SpellingHints.SuggestClosest(w);
            if (sugestao is null)
            {
                return w;
            }

            // 4 letras é palpite fraco: sinaliza como "talvez" em vez de afirmar.
            return w.Length <= 4 ? $"{w} (talvez: {sugestao})" : $"{w} (sugestão: {sugestao})";
        });
        Diagnostics.Log.Info($"Palavras fora do dicionário pt-BR: {string.Join(", ", detalhes)}");
    }

    public IReadOnlyDictionary<string, int> UnknownWordSummary => _unknownWords;

    private async Task DisposeProviderAsync()
    {
        var provider = _provider;
        _provider = null;
        if (provider is null)
        {
            return;
        }

        provider.UtteranceStarted -= OnUtteranceStarted;
        provider.UtteranceEnded -= OnUtteranceEnded;
        provider.FinalText -= OnFinalText;
        provider.Error -= OnProviderError;
        try
        {
            await provider.DisposeAsync();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao descartar provider", ex);
        }
    }

    private void SetState(DictationState state)
    {
        _state = state;
        StateChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        _mic.OnPcm16 -= OnPcm16;
        _mic.Dispose();
        await DisposeProviderAsync();
        _sessionCts?.Dispose();
        _sessionCts = null;
    }
}
