using VozBridge.Config;
using VozBridge.Input;
using VozBridge.Insertion;

namespace VozBridge.App;

/// <summary>Ícone de bandeja, menu, atalhos globais e ciclo de vida da aplicação.</summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly SettingsStore _store = new();
    private readonly UiDispatcher _dispatcher;
    private readonly TextInserter _inserter;
    private readonly PendingQueue _queue;
    private readonly GlobalHotkeys _hotkeys = new();
    private readonly ForegroundWatcher _watcher;
    private readonly NotifyIcon _tray = new();
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _statusItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _toggleItem = new();
    private readonly ToolStripMenuItem _pasteItem = new();
    private readonly ToolStripMenuItem _clearItem = new();

    private readonly DictationController _controller;
    private AppSettings _settings;
    private System.Windows.Forms.Timer? _flushTimer;
    private bool _exiting;

    public TrayApplicationContext()
    {
        AppPaths.EnsureAll();
        _settings = _store.Load();
        // Persiste o estado normalizado na abertura: migra provedores removidos (xai/vosk) e
        // limita valores fora de faixa, para o arquivo não ficar divergente do que o app usa.
        try
        {
            _settings.Normalize();
            _store.Save(_settings);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao normalizar as configurações na abertura", ex);
        }

        Diagnostics.Log.Info(
            $"VozBridge iniciado (pid {Environment.ProcessId}, provider {_settings.ProviderId}, "
            + $"atalho {_settings.PrimaryHotkey}). Ícone na área de notificação; se não aparecer, "
            + "veja a seta de ícones ocultos da barra de tarefas.");
        // Prova de que a configuração lida é a do disco (correções aplicadas por ditado).
        Diagnostics.Log.Info(
            $"Configuração carregada: {_settings.Corrections.Count} correção(ões), "
            + $"{_settings.Terms.Count} termo(s) de vocabulário, endpointing={_settings.EndpointingMs} ms, "
            + $"limiar de fala={_settings.SpeechThreshold}, "
            + (_settings.FixedTargetWindow ? "janela fixa (destino travado no F9)." : "janela acompanha o foco (por frase)."));

        // Criado na thread principal, antes de o loop de mensagens existir.
        _dispatcher = new UiDispatcher();
        _inserter = new TextInserter(_dispatcher);
        _queue = new PendingQueue(_inserter);
        _watcher = new ForegroundWatcher(_dispatcher);
        _controller = new DictationController(_dispatcher, _settings, _inserter, _queue);
        _controller.SettingsChanged = () => _store.Save(_settings);
        _controller.StateChanged += UpdateTray;
        _controller.Notify += ShowBalloon;

        BuildMenu();

        _tray.Icon = Ui.StatusIconFactory.For(DictationState.Disabled);
        _tray.Text = StatusPresenter.Tooltip(StatusPresenter.Describe(DictationState.Disabled));
        _tray.ContextMenuStrip = _menu;
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ToggleDictation(doMenu: true);

        _hotkeys.PrimaryPressed += () => ToggleDictation();
        _hotkeys.EmergencyPressed += EmergencyStop;
        var registration = _hotkeys.Register(_settings.PrimaryHotkey);
        if (!registration.PrimaryOk)
        {
            ShowBalloon(registration.Error ?? "Atalho principal indisponível.");
        }

        if (!registration.EmergencyOk)
        {
            ShowBalloon($"Não foi possível registrar {AppSettings.EmergencyHotkey}: já está em uso.");
        }

        _watcher.ForegroundChanged += _controller.HandleForegroundChanged;
        _watcher.Start();

        // Rede de segurança: se o alvo JÁ estava em foco, o evento de foco nunca dispara e os
        // textos ficavam presos na fila. A cada 3 s tentamos escoar para a janela ativa.
        _flushTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        _flushTimer.Tick += (_, _) => _controller.TryFlushForForeground();
        _flushTimer.Start();

        UpdateTray();

        // Se o provedor é o Parakeet local, carrega o modelo já no início (custo: ~750 MB de RAM)
        // para o primeiro F9 não pagar 7–14 s. Em nuvem nada é carregado.
        if (ProviderPresets.TransportOf(_settings.ProviderId) == SttTransport.SherpaLocal)
        {
            var cfg = _settings.ProviderOrDefault(_settings.ProviderId);
            if (!Stt.SherpaLocalProvider.ValidateModel(Stt.SherpaLocalProvider.ResolvedModelPath(cfg), out _)
                && !_settings.FirstRunShown)
            {
                // Usuário leigo (instalação pela Store): assistente com download em um clique.
                ShowFirstRunWizard(Stt.SherpaLocalProvider.ResolvedModelPath(cfg));
            }
            else if (!Stt.SherpaLocalProvider.ValidateModel(Stt.SherpaLocalProvider.ResolvedModelPath(cfg), out _))
            {
                // Primeira execução (típico de instalação pela Store): o modelo de 640 MB não vem
                // no pacote. Avisa uma vez e deixa o download no botão da aba Provedor.
                Diagnostics.Log.Info("Modelo do Parakeet ausente: download necessário no primeiro uso.");
                _tray.Visible = true;
                _tray.ShowBalloonTip(
                    10000,
                    "VozBridge — modelo do reconhecedor ausente",
                    "Abra Configurações → Provedor e clique em \"Baixar modelo Parakeet (640 MB)\". "
                    + "O download é feito uma vez e usado offline.",
                    ToolTipIcon.Warning);
            }
            else
            {
                Stt.SherpaLocalProvider.PreloadInBackground(cfg);
            }
        }
    }

    private void ShowHelp()
    {
        using var form = new Ui.HelpForm();
        form.ShowDialog();
    }

    private void ShowFirstRunWizard(string modelDir)
    {
        using var form = new Ui.FirstRunForm(modelDir);
        var result = form.ShowDialog();
        _settings.FirstRunShown = true;
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao salvar o estado da primeira execução", ex);
        }

        if (result == DialogResult.OK && form.ModeloBaixado)
        {
            ShowBalloon("Modelo pronto. Abra um campo de texto e aperte F9 para ditar.");
        }

        if (result == DialogResult.OK && form.ModeloBaixado)
        {
            Stt.SherpaLocalProvider.PreloadInBackground(_settings.ProviderOrDefault(_settings.ProviderId));
        }
    }

    private void BuildMenu()
    {
        _statusItem.Text = "Ditado desativado";
        _menu.Items.Add(_statusItem);
        _menu.Items.Add(new ToolStripSeparator());

        _toggleItem.Click += (_, _) => ToggleDictation(doMenu: true);
        _menu.Items.Add(_toggleItem);

        _pasteItem.Click += async (_, _) => await PastePendingAsync();
        _menu.Items.Add(_pasteItem);

        _clearItem.Click += (_, _) => ClearQueue();
        _menu.Items.Add(_clearItem);
        _menu.Items.Add(new ToolStripSeparator());

        var settingsItem = new ToolStripMenuItem("Configurações…");
        settingsItem.Click += (_, _) => OpenSettings();
        _menu.Items.Add(settingsItem);

        var micItem = new ToolStripMenuItem("Testar microfone (3 s)");
        micItem.Click += async (_, _) => await TestMicrophoneAsync();
        _menu.Items.Add(micItem);

        var statsItem = new ToolStripMenuItem("Uso de memória/CPU");
        statsItem.Click += (_, _) => ShowResourceUsage();
        _menu.Items.Add(statsItem);

#if DEVTOOLS
        var monitorItem = new ToolStripMenuItem("Monitor (dev)…");
        monitorItem.Click += (_, _) => ShowDevMonitor();
        _menu.Items.Add(monitorItem);
#endif

        var unloadItem = new ToolStripMenuItem("Liberar modelo da memória");
        unloadItem.Click += (_, _) => ReleaseModels();
        _menu.Items.Add(unloadItem);

        var helpItem = new ToolStripMenuItem("Ajuda e sobre…");
        helpItem.Click += (_, _) => ShowHelp();
        _menu.Items.Add(helpItem);

        _menu.Items.Add(new ToolStripSeparator());
        var exitItem = new ToolStripMenuItem("Sair");
        exitItem.Click += (_, _) => RequestExit();
        _menu.Items.Add(exitItem);

        _menu.Opening += (_, _) => UpdateTray();
    }

    private void ToggleDictation(bool doMenu = false)
    {
        _ = ToggleDictationAsync(doMenu);
    }

    private async Task ToggleDictationAsync(bool doMenu)
    {
        try
        {
            await _controller.ToggleAsync(doMenu);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao alternar ditado", ex);
            ShowBalloon($"Falha ao alternar ditado: {ex.Message}");
        }

        UpdateTray();
    }

    private void EmergencyStop()
    {
        _ = EmergencyStopAsync();
    }

    private async Task EmergencyStopAsync()
    {
        try
        {
            await _controller.EmergencyStopAsync();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha na parada de emergência", ex);
        }

        UpdateTray();
    }

    private async Task PastePendingAsync()
    {
        try
        {
            var pasted = await _controller.PasteForActiveWindowAsync();
            if (pasted == 0)
            {
                ShowBalloon("Nenhum texto pendente para a janela ativa.");
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao colar pendentes", ex);
        }

        UpdateTray();
    }

    private void ClearQueue()
    {
        var removed = _queue.Clear();
        if (removed > 0)
        {
            ShowBalloon($"Fila limpa ({removed} texto(s) descartado(s)).");
        }

        UpdateTray();
    }

    private async void OpenSettings()
    {
        // Pausa o ditado em vez de bloquear a janela: antes o usuário precisava apertar F9 para
        // conseguir configurar qualquer coisa.
        if (_controller.IsDictating)
        {
            try
            {
                await _controller.StopAsync();
                ShowBalloon("Ditado pausado para abrir as configurações.");
            }
            catch (Exception ex)
            {
                Diagnostics.Log.Error("Falha ao pausar o ditado ao abrir Configurações", ex);
            }
        }

        // Relê do disco antes de abrir: edições externas (ou estado em memória antigo) não podem
        // ser sobrescritas quando o usuário salva pela tela.
        try
        {
            _settings = _store.Load();
        // Persiste o estado normalizado na abertura: migra provedores removidos (xai/vosk) e
        // limita valores fora de faixa, para o arquivo não ficar divergente do que o app usa.
        try
        {
            _settings.Normalize();
            _store.Save(_settings);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao normalizar as configurações na abertura", ex);
        }

            _controller.ApplySettings(_settings);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao reler settings.json ao abrir Configurações", ex);
        }

        using var form = new Ui.SettingsForm(_settings, TestHotkeyForForm);
        if (form.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        var updated = form.Result;
        updated.Normalize();
        try
        {
            _store.Save(updated);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao salvar configurações", ex);
            ShowBalloon($"Não foi possível salvar as configurações: {ex.Message}");
            return;
        }

        _settings = updated;
        _controller.ApplySettings(updated);

        var registration = _hotkeys.Register(_settings.PrimaryHotkey);
        if (!registration.PrimaryOk)
        {
            ShowBalloon(registration.Error ?? "Atalho principal indisponível.");
        }

        ShowBalloon("Configurações salvas.");
        UpdateTray();
    }

    /// <summary>Testa a combinação liberando temporariamente os atalhos reais do app.</summary>
    private (bool Ok, string? Error) TestHotkeyForForm(string hotkey)
    {
        _hotkeys.UnregisterAll();
        try
        {
            return GlobalHotkeys.TryTestRegister(hotkey, out var error) ? (true, null) : (false, error);
        }
        finally
        {
            _hotkeys.Register(_settings.PrimaryHotkey);
        }
    }

    private async Task TestMicrophoneAsync()
    {
        if (_controller.Microphone.IsRecording)
        {
            ShowBalloon("O microfone está em uso pelo ditado ativo.");
            return;
        }

        using var mic = new Audio.MicrophoneCapture();
        var frames = 0;
        var peak = 0;
        var peakLock = new object();
        mic.OnPcm16 += frame =>
        {
            Interlocked.Increment(ref frames);
            var localPeak = Peak(frame);
            lock (peakLock)
            {
                if (localPeak > peak)
                {
                    peak = localPeak;
                }
            }
        };

        try
        {
            mic.Start();
        }
        catch (Audio.MicrophoneUnavailableException ex)
        {
            ShowBalloon(ex.Message);
            return;
        }

        ShowBalloon("Testando microfone por 3 s — fale algo.");
        await Task.Delay(3000);
        mic.Stop();

        var count = Volatile.Read(ref frames);
        int observed;
        lock (peakLock)
        {
            observed = peak;
        }

        if (count == 0)
        {
            ShowBalloon("Microfone não entregou áudio. Verifique Privacidade → Microfone.");
            return;
        }

        var hint = observed < 100 ? " (silêncio — fale algo)" : "";
        ShowBalloon($"Microfone OK: {count} frames, pico {observed}{hint}.");
    }

#if DEVTOOLS
    private void ShowDevMonitor()
    {
        using var form = new Ui.DevMonitorForm(_controller);
        form.ShowDialog();
    }
#endif

    private void ShowResourceUsage()
    {
        try
        {
            using var proc = System.Diagnostics.Process.GetCurrentProcess();
            proc.Refresh();
            var ram = proc.WorkingSet64 / 1048576.0;
            var privada = proc.PrivateMemorySize64 / 1048576.0;
            var pico = proc.PeakWorkingSet64 / 1048576.0;
            var cpu = proc.TotalProcessorTime.TotalSeconds;
            var texto = $"RAM {ram:F0} MB (pico {pico:F0} MB, privada {privada:F0} MB) · CPU {cpu:F0} s · {proc.Threads.Count} threads";
            Diagnostics.Log.Info("Uso de recursos: " + texto);
            ShowBalloon(texto);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao medir uso de recursos", ex);
            ShowBalloon("Não foi possível medir o uso de recursos.");
        }
    }

    private void ReleaseModels()
    {
        if (_controller.IsDictating)
        {
            ShowBalloon("Pare o ditado (F9) antes de liberar o modelo.");
            return;
        }

        var (antes, depois) = DictationController.ReleaseLocalModels();
        ShowBalloon($"Modelo liberado: RAM {antes:F0} → {depois:F0} MB. "
            + "O próximo F9 local recarrega (uns segundos a mais).");
    }

    private static int Peak(byte[] pcm)
    {
        var peak = 0;
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var sample = (short)(pcm[i] | (pcm[i + 1] << 8));
            var abs = Math.Abs((int)sample);
            if (abs > peak)
            {
                peak = abs;
            }
        }

        return peak;
    }

    private void UpdateTray()
    {
        var effective = _controller.EffectiveState;
        var description = StatusPresenter.Describe(effective);
        _statusItem.Text = description;
        _toggleItem.Text = _controller.IsDictating
            ? $"Desativar ditado ({_settings.PrimaryHotkey})"
            : $"Ativar ditado ({_settings.PrimaryHotkey})";
        _pasteItem.Text = $"Colar pendente na janela ativa ({_queue.Count})";
        _pasteItem.Enabled = _queue.Count > 0;
        _clearItem.Text = $"Limpar fila ({_queue.Count})";
        _clearItem.Enabled = _queue.Count > 0;
        _tray.Text = StatusPresenter.Tooltip(description);
        _tray.Icon = Ui.StatusIconFactory.For(effective);
    }

    private void ShowBalloon(string message)
    {
        if (_exiting || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        try
        {
            _tray.ShowBalloonTip(3500, "VozBridge", message, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao exibir balão", ex);
        }
    }

    private bool _exitRequested;

    /// <summary>
    /// Saída sem travar a UI: o ícone some primeiro, e as etapas que podem demorar (flush do
    /// ditado, dispose do provider, descarga do modelo nativo) têm limite de tempo. Antes, um
    /// decode em andamento deixava a UI bloqueada esperando o worker e o ícone ficava preso.
    /// </summary>
    private async void RequestExit()
    {
        if (_exitRequested)
        {
            return;
        }

        _exitRequested = true;

        if (_queue.Count > 0)
        {
            var answer = MessageBox.Show(
                $"Há {_queue.Count} textos pendentes. Sair e descartar?",
                "VozBridge",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
            {
                _exitRequested = false;
                return;
            }
        }

        // Feedback imediato: o usuário vê o ícone desaparecer mesmo que o encerramento demore.
        _exiting = true;
        _tray.Visible = false;
        Diagnostics.Log.Info("Saída solicitada: encerrando ditado e liberando recursos.");

        try
        {
            _flushTimer?.Stop();
            _flushTimer?.Dispose();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao parar o timer de flush", ex);
        }

        try
        {
            _hotkeys.UnregisterAll();
            _hotkeys.Dispose();
            _watcher.Dispose();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao liberar atalhos/vigia de foco", ex);
        }

        try
        {
            if (_controller.IsDictating)
            {
                // Espera até o fim: WaitAsync só abandonaria a espera, deixando StopAsync
                // correndo em paralelo com o Dispose (o provider já tem limite interno próprio).
                await _controller.StopAsync();
            }
        }
        catch (Exception ex)
        {
            // Timeout aqui não impede a saída: o processo termina de qualquer forma.
            Diagnostics.Log.Info($"Encerramento do ditado na saída: {ex.GetType().Name}");
        }

        try
        {
            await _controller.DisposeAsync();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Info($"Dispose do controlador na saída: {ex.GetType().Name}");
        }

        // Não descarregar os modelos nativos aqui: o worker de decode pode estar em execução e
        // liberar as caches nativas nesse instante seria use-after-free. O processo está terminando,
        // então o sistema operacional devolve a memória — sem risco e sem travar a saída.
        Diagnostics.Log.Info("Modelos nativos não são descarregados na saída (processo termina).");

        try
        {
            _dispatcher.Dispose();
            _tray.Dispose();
            _menu.Dispose();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao descartar componentes visuais", ex);
        }

        Diagnostics.Log.Info("Encerrando.");
        ExitThread();
    }
}
