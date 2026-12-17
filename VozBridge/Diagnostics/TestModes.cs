using System.Collections.Concurrent;
using System.Text;
using VozBridge.Audio;
using VozBridge.Config;
using VozBridge.Input;
using VozBridge.Insertion;
using VozBridge.Stt;

namespace VozBridge.Diagnostics;

/// <summary>Modos de linha de comando: 0 = PASS, 1 = FAIL, 2 = SKIP.</summary>
public static class TestModes
{
    private const int Pass = 0;
    private const int Fail = 1;
    private const int Skip = 2;

    private static readonly string[] AudioExtensions =
    {
        ".wav", ".pcm", ".raw", ".mp3", ".ogg", ".opus", ".flac", ".m4a", ".webm",
    };

    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        var mode = args.FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(mode) || !mode.StartsWith("--", StringComparison.Ordinal))
        {
            return false;
        }

        ConsoleHost.Ensure();
        var lines = new List<string>();

        exitCode = mode switch
        {
            "--help" or "-h" or "--?" => RunHelp(lines),
            "--test-connection" => RunTestConnection(args, lines),
            "--test-mic" => RunTestMic(lines),
            "--test-paste" => RunTestPaste(lines),
            "--test-no-audio" => RunTestNoAudio(lines),
            "--test-decode" => RunTestDecode(args, lines),
            "--test-download" => RunTestDownload(args, lines),
            "--capture-ui" => RunCaptureUi(args, lines),
            "--test-key" => RunTestKey(args, lines),
            "--test-exit" => RunTestExit(lines),
            "--test-model-path" => RunTestModelPath(args, lines),
            "--bench-whisper" => RunBenchWhisper(args, lines),
            "--test-tech-pack" => RunTestTechPack(args, lines),
            "--test-pack-button" => RunTestPackButton(args, lines),
            "--test-suggestions" => RunTestSuggestions(args, lines),
            "--test-clipboard-restore" => RunTestClipboardRestore(lines),
            "--test-split" => RunTestSplit(lines),
            "--test-vad-race" => RunTestVadRace(lines),
#if DEVTOOLS
            "--capture-monitor" => RunCaptureMonitor(args, lines),
#endif
            "--test-pending" => RunTestPending(lines),
            _ => UnknownMode(mode, lines),
        };

        var logPath = Log.WriteTestLog(mode.TrimStart('-'), lines);
        if (!string.IsNullOrEmpty(logPath))
        {
            Console.WriteLine($"log: {logPath}");
        }

        Console.Out.Flush();
        return true;
    }

    private static int UnknownMode(string mode, List<string> lines)
    {
        Line(lines, $"Modo desconhecido: {mode}");
        Line(lines, "Use --help para ver as opções.");
        return Fail;
    }

    private static int RunHelp(List<string> lines)
    {
        Line(lines, "VozBridge — ditado por voz nativo para Windows");
        Line(lines, "");
        Line(lines, "Uso:");
        Line(lines, "  VozBridge.exe                     inicia a bandeja");
        Line(lines, "  VozBridge.exe --test-connection [--provider <id>]   testa o provedor de STT");
        Line(lines, "  VozBridge.exe --test-mic          captura 3 s do microfone");
        Line(lines, "  VozBridge.exe --test-paste        valida clipboard + atalho de colagem");
        Line(lines, "  VozBridge.exe --test-no-audio     garante que nenhum áudio foi gravado");
        Line(lines, "  VozBridge.exe --help              esta ajuda");
        Line(lines, "");
        Line(lines, "Providers: " + string.Join(", ", ProviderPresets.All.Select(p => p.Id)));
        Line(lines, "Saída: 0 = PASS, 1 = FAIL, 2 = SKIP (credencial ou modelo ausente).");
        return Pass;
    }

    private static int RunTestConnection(string[] args, List<string> lines)
    {
        var store = new SettingsStore();
        var settings = store.Load();
        var providerId = ReadOption(args, "--provider") ?? settings.ProviderId;
        var preset = ProviderPresets.Get(providerId);
        if (preset is null)
        {
            Line(lines, $"Provider desconhecido: {providerId}");
            return Fail;
        }

        var config = settings.ProviderOrDefault(preset.Id);
        var keyEnv = config.KeyEnv;
        var keySet = string.IsNullOrWhiteSpace(keyEnv)
            ? false
            : !string.IsNullOrWhiteSpace(ApiKeyStore.Resolve(new ProviderConfig { KeyEnv = keyEnv }));

        Line(lines, $"provider: {preset.Id} ({preset.DisplayName})");
        Line(lines, $"transport: {preset.Transport}");
        Line(lines, $"endpoint: {(string.IsNullOrWhiteSpace(config.BaseUrl) ? "(local)" : config.BaseUrl)}");
        Line(lines, $"model: {(string.IsNullOrWhiteSpace(config.Model) ? "(padrão do servidor)" : config.Model)}");
        Line(lines, $"keyEnv: {keyEnv}={(string.IsNullOrWhiteSpace(keyEnv) ? "N/A" : keySet ? "SET" : "UNSET")}");

        return preset.Transport switch
        {
            SttTransport.OpenAiBatch => TestBatch(config, keySet, lines),
            SttTransport.SherpaLocal => TestParakeet(config, lines),
            _ => TestParakeet(config, lines),
        };
    }

    private static int TestBatch(ProviderConfig config, bool keySet, List<string> lines)
    {
        return RunBlocking(async () =>
        {
            var wav = WavEncoder.ToWav(WavEncoder.Silence(1000), MicrophoneCapture.SampleRate, 1, 16);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            (int Status, string Body) result;
            try
            {
                result = await OpenAiBatchProvider.TestTranscribeAsync(config, wav, timeout.Token);
            }
            catch (Exception ex)
            {
                Line(lines, $"FAIL: falha de rede: {ex.Message}");
                return Fail;
            }

            if (result.Status == 401)
            {
                if (!keySet)
                {
                    Line(lines, "API alcançável, credencial ausente (HTTP 401)");
                    return Skip;
                }

                Line(lines, "FAIL: HTTP 401 — credencial inválida");
                return Fail;
            }

            if (result.Status is 402 or 403)
            {
                var detail = result.Body.Length > 300 ? result.Body[..300] : result.Body;
                var quota = detail.Contains("limit", StringComparison.OrdinalIgnoreCase)
                    || detail.Contains("insufficient", StringComparison.OrdinalIgnoreCase)
                    || detail.Contains("balance", StringComparison.OrdinalIgnoreCase)
                    || detail.Contains("credit", StringComparison.OrdinalIgnoreCase)
                    || detail.Contains("quota", StringComparison.OrdinalIgnoreCase);
                Line(lines, quota
                    ? $"FAIL: HTTP {result.Status} — chave válida, sem crédito/limite: {detail}"
                    : $"FAIL: HTTP {result.Status} — provedor recusou: {detail}");
                return Fail;
            }

            if (result.Status is >= 200 and < 300)
            {
                Line(lines, $"PASS: HTTP {result.Status}");
                return Pass;
            }

            var body = result.Body.Length > 300 ? result.Body[..300] : result.Body;
            Line(lines, $"FAIL: HTTP {result.Status}: {body}");
            return Fail;
        }, lines);
    }

    private static int TestParakeet(ProviderConfig config, List<string> lines)
    {
        return RunBlocking(async () =>
        {
            var path = SherpaLocalProvider.ResolvedModelPath(config);
            Line(lines, $"modelPath: {path}");
            if (!SherpaLocalProvider.ValidateModel(path, out var error))
            {
                Line(lines, $"SKIP: {error}");
                return Skip;
            }

            await using var provider = new SherpaLocalProvider(config, 600, 350);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await provider.StartAsync(timeout.Token);
            }
            catch (Exception ex)
            {
                Line(lines, $"FAIL: {ex.Message}");
                return Fail;
            }

            Line(lines, $"modelo carregado em {sw.Elapsed.TotalSeconds:0.0}s (frio)");

            // Segunda carga na mesma sessão: prova que o cache evita pagar 8 s por ditado.
            await using var second = new SherpaLocalProvider(config, 600, 350);
            var sw2 = System.Diagnostics.Stopwatch.StartNew();
            await second.StartAsync(timeout.Token);
            sw2.Stop();
            Line(lines, $"segunda carga em {sw2.Elapsed.TotalSeconds:0.00}s (deve ser ~0 = cache)");
            await second.StopAsync(CancellationToken.None);
            var frame = WavEncoder.Silence(500);
            for (var i = 0; i < 5; i++)
            {
                await provider.PushAsync(frame, timeout.Token);
            }

            await provider.StopAsync(CancellationToken.None);
            SherpaRecognizerCache.Unload();
            Line(lines, "PASS: Parakeet carregado e áudio de teste processado");
            return Pass;
        }, lines);
    }

    private static int RunTestMic(List<string> lines)
    {
        using var mic = new MicrophoneCapture();
        var frames = 0;
        var peak = 0;
        var pendingFrames = new ConcurrentQueue<byte[]>();

        mic.OnPcm16 += frame =>
        {
            Interlocked.Increment(ref frames);
            pendingFrames.Enqueue(frame);
        };

        try
        {
            mic.Start();
        }
        catch (MicrophoneUnavailableException ex)
        {
            Line(lines, $"FAIL: {ex.Message}");
            Line(lines, "Dica: em sessão RDP/Windows Sandbox ou com microfone desabilitado, o "
                + "dispositivo de entrada pode não existir; verifique Windows → Privacidade → "
                + "Microfone e o dispositivo padrão de gravação.");
            return Fail;
        }

        Line(lines, "dispositivos: " + MicrophoneCapture.DescribeDevices());
        Line(lines, $"backend: {mic.Source}");
        Line(lines, "Capturando 3 s do microfone padrão…");

        var deadline = DateTime.UtcNow.AddSeconds(3);
        var window = 0;
        while (DateTime.UtcNow < deadline)
        {
            window++;
            Thread.Sleep(500);
            long sum = 0;
            long count = 0;
            var windowPeak = 0;
            while (pendingFrames.TryDequeue(out var frame))
            {
                for (var i = 0; i + 1 < frame.Length; i += 2)
                {
                    var sample = (short)(frame[i] | (frame[i + 1] << 8));
                    sum += (long)sample * sample;
                    count++;
                    var abs = Math.Abs((int)sample);
                    if (abs > windowPeak)
                    {
                        windowPeak = abs;
                    }
                }
            }

            if (windowPeak > peak)
            {
                peak = windowPeak;
            }

            var rms = count == 0 ? 0 : (int)Math.Sqrt(sum / (double)count);
            Line(lines, $"t={window * 0.5:0.0}s rms={rms} pico={windowPeak}");
        }

        mic.Stop();

        var observed = Volatile.Read(ref frames);
        Line(lines, $"dispositivo aberto, frames={observed}, pico={peak}");

        if (observed == 0)
        {
            Line(lines, $"FAIL: dispositivo aberto ({mic.Source}) mas nenhum frame recebido "
                + "(driver/formato aceito mas sem dados; teste no host, não em sessão remota).");
            return Fail;
        }

        if (peak < 100)
        {
            Line(lines, "AVISO: silêncio — fale algo e repita o teste.");
        }

        Line(lines, "PASS");
        return Pass;
    }

    private static int RunTestPaste(List<string> lines)
    {
        const string text = "Teste VozBridge: ação, coração, ção! 123.";

        var settings = new SettingsStore().Load();
        var initial = NativeMethods.GetForegroundWindow();
        var initialTitle = NativeMethods.WindowTitle(initial);
        Line(lines, $"Foque a janela de destino. Colando em 5 s na janela: '{initialTitle}'");

        for (var i = 5; i > 0; i--)
        {
            Line(lines, $"{i}…");
            Thread.Sleep(1000);
        }

        var target = NativeMethods.GetForegroundWindow();
        var targetTitle = NativeMethods.WindowTitle(target);
        Line(lines, $"foreground: 0x{target.ToInt64():X} '{targetTitle}'");

        if (target == IntPtr.Zero)
        {
            Line(lines, "FAIL: nenhuma janela ativa.");
            return Fail;
        }

        // Não colar em janela errada: se o foco mudou durante a contagem (ex.: outro app roubou
        // o foco), aborta sem enviar tecla. Antes isso virava PASS e colava no app errado.
        if (initial != target)
        {
            Line(lines,
                $"FAIL: a janela em foco mudou durante a contagem (0x{initial.ToInt64():X} → 0x{target.ToInt64():X}). "
                + "Nada foi colado; foque o destino e repita.");
            return Fail;
        }

        if (!TextInserter.TrySetClipboard(text))
        {
            Line(lines, "FAIL: não foi possível definir o clipboard.");
            return Fail;
        }

        var sent = TextInserter.SendPasteChord(settings.PasteChord);
        Line(lines, $"chord: {settings.PasteChord} enviado={sent} (nenhum Enter é enviado)");

        Thread.Sleep(400);
        var after = NativeMethods.GetForegroundWindow();
        var afterTitle = NativeMethods.WindowTitle(after);
        Line(lines, $"foreground depois: 0x{after.ToInt64():X} '{afterTitle}'");

        var clipboard = "";
        try
        {
            if (Clipboard.ContainsText())
            {
                clipboard = Clipboard.GetText();
            }
        }
        catch (Exception ex)
        {
            Line(lines, $"AVISO: falha ao ler clipboard: {ex.Message}");
        }

        Line(lines, $"clipboard: '{clipboard}'");

        var ok = sent && after == target && clipboard == text;
        if (!ok)
        {
            Line(lines, "FAIL: clipboard/atalho/foco não confirmados.");
            return Fail;
        }

        Line(lines, "PASS: confirme visualmente que o texto apareceu e que nenhuma linha nova foi criada.");
        return Pass;
    }

    /// <summary>
    /// Mede o pipeline real: injeta um WAV 16 kHz mono no provedor (como se fosse o microfone),
    /// espera o endpointing e cronometra até o texto final. Sem depender da voz do usuário.
    /// </summary>
    /// <summary>Baixa o modelo Parakeet (640 MB) — usado para validar a instalação limpa.</summary>
    private static int RunTestDownload(string[] args, List<string> lines)
    {
        var dir = ReadOption(args, "--dir") ?? ProviderPresets.DefaultParakeetModelPath();
        Line(lines, $"destino: {dir}");
        try
        {
            var progress = new Progress<string>(text => Line(lines, $"  {text}"));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var path = ParakeetModelDownloader.EnsureModelAsync(dir, progress, CancellationToken.None)
                .GetAwaiter().GetResult();
            sw.Stop();
            Line(lines, $"PASS: modelo em {path} ({sw.Elapsed.TotalSeconds:0} s)");
            return Pass;
        }
        catch (Exception ex)
        {
            Line(lines, $"FAIL: {ex.Message}");
            return Fail;
        }
    }

    /// <summary>
    /// Gera capturas de tela reais das janelas para a listagem da Store (sem depender de
    /// interação humana): Configurações em cada aba + assistente de primeira execução.
    /// </summary>
    /// <summary>
    /// Prova o armazenamento da chave (DPAPI): grava um valor de teste, lê de volta e apaga.
    /// Nunca imprime a chave — só tamanho e se o valor bate.
    /// </summary>
    private static int RunTestKey(string[] args, List<string> lines)
    {
        var keyEnv = ReadOption(args, "--key-env") ?? "VOZBRIDGE_TEST_KEY";
        const string segredo = "segredo-de-teste-123456";
        try
        {
            ApiKeyStore.Save(keyEnv, segredo);
            var lido = ApiKeyStore.Resolve(new ProviderConfig { KeyEnv = keyEnv });
            var salvou = ApiKeyStore.HasSaved(keyEnv);
            ApiKeyStore.Remove(keyEnv);
            var removido = !ApiKeyStore.HasSaved(keyEnv);
            var ok = lido == segredo && salvou && removido;
            Line(lines,
                $"{(ok ? "PASS" : "FAIL")}: id={keyEnv} salvo={salvou} lido={(lido is null ? "null" : lido.Length + " chars")} "
                + $"bate={(lido == segredo)} removido={removido}");
            return ok ? Pass : Fail;
        }
        catch (Exception ex)
        {
            Line(lines, $"FAIL: {ex.Message}");
            return Fail;
        }
    }

#if DEVTOOLS
    /// <summary>Captura a janela do monitor (DEV) para prova visual.</summary>
    private static int RunCaptureMonitor(string[] args, List<string> lines)
    {
        var outDir = ReadOption(args, "--out") ?? Path.Combine(Path.GetTempPath(), "vb-monitor");
        outDir = Path.GetFullPath(outDir);
        Directory.CreateDirectory(outDir);

        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);

        try
        {
            var settings = new SettingsStore().Load();
            var dispatcher = new App.UiDispatcher();
            var inserter = new TextInserter(dispatcher);
            var queue = new PendingQueue(inserter);
            var controller = new App.DictationController(dispatcher, settings, inserter, queue);
            using var form = new VozBridge.Ui.DevMonitorForm(controller);
            form.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
            form.Location = new Point(-4000, -4000);
            form.Show();
            System.Windows.Forms.Application.DoEvents();
            form.Atualizar();
            System.Windows.Forms.Application.DoEvents();
            var path = Path.Combine(outDir, "monitor-dev.png");
            SaveBitmap(form, path);
            form.Close();
            Line(lines, $"  monitor-dev.png ({form.Width}x{form.Height})");
            return Pass;
        }
        catch (Exception ex)
        {
            Line(lines, "FAIL: " + ex.Message);
            return Fail;
        }
    }
#endif

    private static int RunCaptureUi(string[] args, List<string> lines)
    {
        var outDir = ReadOption(args, "--out") ?? Path.Combine(AppPaths.ModelsDir, "..", "capturas");
        outDir = Path.GetFullPath(outDir);
        Directory.CreateDirectory(outDir);

        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);

        try
        {
            // Perfil DEMO: as capturas vão para a Store pública — nunca usar o settings.json real
            // (correções pessoais e caminhos com o nome do usuário vazariam).
            var settings = DemoProfile();
            // A Store exige capturas de no mínimo 1366x768.
            // folga para que a ÁREA da aba (que perde bordas/cabeçalho) fique >= 1366x768
            // folga para a área da aba passar de 1366x768 exigidos pela Store (o rodapé de versão
            // e o cabeçalho das abas consomem altura)
            var largura = 1440;
            var altura = 940;
            using (var form = new Ui.SettingsForm(settings, _ => (true, null)))
            {
                form.ClientSize = new Size(largura, altura);
                form.Show();
                System.Windows.Forms.Application.DoEvents();
                form.ClientSize = new Size(largura, altura);
                System.Windows.Forms.Application.DoEvents();
                var tabs = FindTabControl(form);
                if (tabs is null)
                {
                    Line(lines, "FAIL: TabControl não encontrado");
                    return Fail;
                }

                for (var i = 0; i < tabs.TabPages.Count; i++)
                {
                    tabs.SelectedIndex = i;
                    System.Windows.Forms.Application.DoEvents();
                    var page = tabs.TabPages[i];
                    var nome = $"configuracoes-{i + 1}-{Slug(page.Text)}.png";
                    SaveBitmap(page, Path.Combine(outDir, nome));
                    Line(lines, $"  {nome}");
                }

                // Prova do comportamento em provedor de nuvem: nome fixo, somente leitura.
                using (var nuvem = new Ui.SettingsForm(CloudDemoProfile(), _ => (true, null)))
                {
                    nuvem.ClientSize = new Size(largura, altura);
                    nuvem.Show();
                    System.Windows.Forms.Application.DoEvents();
                    var tabsNuvem = FindTabControl(nuvem);
                    if (tabsNuvem is not null && tabsNuvem.TabPages.Count > 1)
                    {
                        tabsNuvem.SelectedIndex = 1;
                        System.Windows.Forms.Application.DoEvents();
                        SaveBitmap(tabsNuvem.TabPages[1], Path.Combine(outDir, "configuracoes-2b-provedor-nuvem.png"));
                        Line(lines, "  configuracoes-2b-provedor-nuvem.png");
                    }

                    nuvem.Close();
                }

                using (var personalizado = new Ui.SettingsForm(CustomDemoProfile(), _ => (true, null)))
                {
                    personalizado.ClientSize = new Size(largura, altura);
                    personalizado.Show();
                    System.Windows.Forms.Application.DoEvents();
                    var tabsP = FindTabControl(personalizado);
                    if (tabsP is not null && tabsP.TabPages.Count > 1)
                    {
                        tabsP.SelectedIndex = 1;
                        System.Windows.Forms.Application.DoEvents();
                        SaveBitmap(tabsP.TabPages[1], Path.Combine(outDir, "configuracoes-2c-provedor-personalizado.png"));
                        Line(lines, "  configuracoes-2c-provedor-personalizado.png");
                    }

                    personalizado.Close();
                }

                // Prova de que, numa janela menor (simula DPI alto), o conteúdo rola
                // e o rodapé/últimos campos continuam alcançáveis.
                using (var pequena = new Ui.SettingsForm(settings, _ => (true, null)))
                {
                    pequena.ClientSize = new Size(900, 520);
                    pequena.Show();
                    System.Windows.Forms.Application.DoEvents();
                    var tabsPeq = FindTabControl(pequena);
                    if (tabsPeq is not null)
                    {
                        tabsPeq.SelectedIndex = 0;
                        System.Windows.Forms.Application.DoEvents();
                        SaveBitmap(tabsPeq.TabPages[0], Path.Combine(outDir, "configuracoes-1-geral-janela-menor.png"));
                        Line(lines, "  configuracoes-1-geral-janela-menor.png");

                        if (tabsPeq.TabPages.Count > 1)
                        {
                            tabsPeq.SelectedIndex = 1;
                            System.Windows.Forms.Application.DoEvents();
                            SaveBitmap(tabsPeq.TabPages[1], Path.Combine(outDir, "configuracoes-2-provedor-janela-menor.png"));
                            Line(lines, "  configuracoes-2-provedor-janela-menor.png");
                        }
                    }

                    pequena.Close();
                }

                var janela = $"configuracoes-janela.png";
                SaveBitmap(form, Path.Combine(outDir, janela));
                Line(lines, $"  {janela}");
                form.Close();
            }

            // O assistente é um diálogo pequeno: em vez de esticá-lo, ele é centralizado
            // num canvas do tamanho exigido pela Store.
            using (var wizard = new Ui.FirstRunForm(ProviderPresets.DefaultParakeetModelPath()))
            {
                wizard.Show();
                System.Windows.Forms.Application.DoEvents();
                SaveBitmapOnCanvas(wizard, Path.Combine(outDir, "primeira-execucao.png"), 1366, 768);
                Line(lines, "  primeira-execucao.png (canvas 1366x768)");
                wizard.Close();
            }

            using (var ajuda = new Ui.HelpForm())
            {
                ajuda.Show();
                System.Windows.Forms.Application.DoEvents();
                SaveBitmapOnCanvas(ajuda, Path.Combine(outDir, "ajuda.png"), 1366, 768);
                Line(lines, "  ajuda.png (canvas 1366x768)");
                ajuda.Close();
            }

            Line(lines, $"PASS: capturas em {outDir}");
            return Pass;
        }
        catch (Exception ex)
        {
            Line(lines, $"FAIL: {ex.Message}");
            return Fail;
        }
    }

    /// <summary>Perfil demo do preset Personalizado (nome da chave editável).</summary>
    private static AppSettings CustomDemoProfile()
    {
        var settings = DemoProfile();
        settings.ProviderId = "custom";
        return settings;
    }

    /// <summary>Perfil demo de provedor em nuvem (mostra o nome fixo da chave, somente leitura).</summary>
    private static AppSettings CloudDemoProfile()
    {
        var settings = DemoProfile();
        settings.ProviderId = "openrouter";
        return settings;
    }

    /// <summary>Configuração fictícia e neutra, só para as capturas da Store.</summary>
    private static AppSettings DemoProfile()
    {
        var settings = new AppSettings();
        settings.ProviderId = "parakeet";
        settings.Corrections = new List<CorrectionRule>
        {
            new() { From = "webhok", To = "webhook" },
            new() { From = "comit", To = "commit" },
            new() { From = "deploye", To = "deploy" },
            new() { From = "repositorio", To = "repositório" },
        };
        settings.Terms = new List<string>
        {
            "GitHub", "webhook", "commit", "branch", "pull request", "deploy", "terminal", "API",
        };

        settings.PendingWords = new Dictionary<string, int>
        {
            ["webhok"] = 3,
            ["Nilmaros"] = 2,
            ["deploye"] = 1,
        };

        var cfg = settings.ProviderOrDefault("parakeet");
        cfg.ModelPath = @"C:\Modelos\parakeet-tdt-0.6b-v3";
        settings.Providers["parakeet"] = cfg;
        return settings;
    }

    private static System.Windows.Forms.TabControl? FindTabControl(System.Windows.Forms.Control root)
    {
        foreach (System.Windows.Forms.Control child in root.Controls)
        {
            if (child is System.Windows.Forms.TabControl tabs)
            {
                return tabs;
            }

            var found = FindTabControl(child);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>Centraliza a janela num canvas de fundo neutro (a Store exige ≥1366x768).</summary>
    private static void SaveBitmapOnCanvas(
        System.Windows.Forms.Control control, string path, int canvasWidth, int canvasHeight)
    {
        using var canvas = new System.Drawing.Bitmap(canvasWidth, canvasHeight);
        using (var g = System.Drawing.Graphics.FromImage(canvas))
        {
            g.Clear(System.Drawing.Color.FromArgb(243, 243, 243));
            var x = (canvasWidth - control.Width) / 2;
            var y = (canvasHeight - control.Height) / 2;
            using var shot = new System.Drawing.Bitmap(control.Width, control.Height);
            control.DrawToBitmap(shot, new System.Drawing.Rectangle(0, 0, control.Width, control.Height));
            g.DrawImage(shot, new System.Drawing.Point(Math.Max(0, x), Math.Max(0, y)));
        }

        canvas.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void SaveBitmap(System.Windows.Forms.Control control, string path)
    {
        using var bitmap = new System.Drawing.Bitmap(control.Width, control.Height);
        control.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, control.Width, control.Height));
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static string Slug(string text)
    {
        var chars = text.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)
                        != System.Globalization.UnicodeCategory.NonSpacingMark)
            .ToArray();
        return new string(chars).Replace(' ', '-').ToLowerInvariant();
    }

    /// <summary>
    /// Prova a saída da bandeja no pior caso: com o ditado ATIVO (microfone e worker rodando).
    /// Liga o ditado, espera, pede a saída e mede quanto tempo o processo leva para encerrar.
    /// </summary>
    /// <summary>Valida uma pasta de modelo Parakeet (usado para provar a checagem do seletor).</summary>
    /// <summary>Prova que a lista de palavras a revisar sobrevive a salvar/carregar.</summary>
    private static int RunTestPending(List<string> lines)
    {
        var store = new SettingsStore();
        var original = store.Load();
        var backup = original.Clone();
        try
        {
            original.PendingWords["palavraDeTeste"] = 2;
            original.Normalize();
            store.Save(original);

            var relido = new SettingsStore().Load();
            var ok = relido.PendingWords.TryGetValue("palavraDeTeste", out var n) && n == 2;
            Line(lines, $"{(ok ? "PASS" : "FAIL")}: palavraDeTeste={(ok ? n.ToString() : "ausente")} "
                        + $"| total={relido.PendingWords.Count}");
            return ok ? Pass : Fail;
        }
        finally
        {
            backup.Normalize();
            store.Save(backup);
        }
    }

    /// <summary>
    /// Decodifica um WAV com Whisper (sherpa-onnx) para comparar com o Parakeet no mesmo áudio:
    /// mesmo texto esperado, tempo de decode e idioma forçado (pt).
    /// </summary>
    /// <summary>Mostra o efeito do pacote técnico em um texto (sem passar pelo microfone).</summary>
    private static int RunTestTechPack(string[] args, List<string> lines)
    {
        var texto = ReadOption(args, "--text")
                    ?? "Preciso fazer o kamit no brennt principal e abrir um pula request.";
        var depois = TechLexicon.Apply(texto);
        Line(lines, $"  antes:  {texto}");
        Line(lines, $"  depois: {depois}");

        // precedência do usuário: regra própria para "kamit" não pode ser sobrescrita
        var comUsuario = TechLexicon.Apply(texto, new List<CorrectionRule>
        {
            new() { From = "kamit", To = "commit-message" },
        });
        Line(lines, $"  com correção do usuário (kamit → commit-message): {comUsuario}");
        // Caminho real: mesma ordem do controller (Correções do usuário -> pacote, se ligado).
        var cfg = new SettingsStore(ReadOption(args, "--settings")).Load();
        var efetivo = TextNormalizer.Apply(texto, cfg.Corrections).Trim();
        if (cfg.EnableTechPack)
        {
            efetivo = TechLexicon.Apply(efetivo, cfg.Corrections);
        }

        Line(lines, $"  EnableTechPack (settings.json) = {cfg.EnableTechPack}");
        Line(lines, $"  saída efetiva pelo fluxo real: {efetivo}");
        return Pass;
    }

    /// <summary>
    /// Clica o botão "Adicionar pacote de termos técnicos" na SettingsForm real (via reflexão) e
    /// relata quantas regras entraram, se duplicou as já existentes e o estado do checkbox.
    /// </summary>
    private static int RunTestPackButton(string[] args, List<string> lines)
    {
        var settings = new AppSettings();
        settings.Normalize();
        settings.Corrections = new List<CorrectionRule>
        {
            new() { From = "comit", To = "commit" },
            new() { From = "deploye", To = "deploy" },
            new() { From = "vebhok", To = "webhook" },
        };
        settings.EnableTechPack = true;

        using var form = new VozBridge.Ui.SettingsForm(settings, _ => (true, null));
        var metodo = typeof(VozBridge.Ui.SettingsForm)
            .GetMethod("AdicionarPacoteTecnico", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (metodo is null)
        {
            Line(lines, "  FAIL: método AdicionarPacoteTecnico não encontrado");
            return Fail;
        }

        var grid = (DataGridView?)typeof(VozBridge.Ui.SettingsForm)
            .GetField("_correctionsGrid", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.GetValue(form);
        var check = (CheckBox?)typeof(VozBridge.Ui.SettingsForm)
            .GetField("_techPack", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.GetValue(form);
        if (grid is null || check is null)
        {
            Line(lines, "  FAIL: controles não encontrados");
            return Fail;
        }

        metodo.Invoke(form, null);

        var daGrade = grid.Rows.Cast<DataGridViewRow>()
            .Select(r => (r.Cells[0].Value as string ?? "").Trim())
            .Where(v => v.Length > 0)
            .ToList();
        var duplicadas = daGrade.GroupBy(v => v, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList();

        var jaTinha = new[] { "comit", "deploye", "vebhok" };
        var sobrepostas = TechLexicon.KnownMisrecognitions.Count(r => jaTinha.Contains(r.From, StringComparer.OrdinalIgnoreCase));
        var esperado = 3 + TechLexicon.KnownMisrecognitions.Count - sobrepostas;
        Line(lines, $"  regras na grade: {daGrade.Count} (esperado {esperado}: 3 do usuário + {TechLexicon.KnownMisrecognitions.Count} do pacote - {sobrepostas} já existentes)");
        Line(lines, "  duplicadas: " + (duplicadas.Count == 0 ? "nenhuma" : string.Join(", ", duplicadas.Select(g => g.Key))));
        Line(lines, $"  checkbox do pacote automático: {(check.Checked ? "LIGADO" : "desligado (esperado)")}");
        Line(lines, $"  'comit' presente uma vez: {daGrade.Count(v => v.Equals("comit", StringComparison.OrdinalIgnoreCase)) == 1}");

        var ok = duplicadas.Count == 0
                 && !check.Checked
                 && daGrade.Count == esperado;
        return ok ? Pass : Fail;
    }

    /// <summary>
    /// Mostra, para cada palavra fora do dicionário, qual seria a sugestão automática — e confirma
    /// que saídas do pacote (branch, webhook, commit…) NÃO são sugeridas.
    /// </summary>
    private static int RunTestSuggestions(string[] args, List<string> lines)
    {
        var cfg = new SettingsStore(ReadOption(args, "--settings")).Load();
        var texto = ReadOption(args, "--text") ?? "o branch do webhook e o commit";
        var permitidas = new HashSet<string>(AllowedVocabulary.For(cfg), StringComparer.OrdinalIgnoreCase);
        var desconhecidas = SpellingHints.UnknownWords(texto, permitidas);

        Line(lines, $"  texto: {texto}");
        Line(lines, "  fora do dicionário: " + (desconhecidas.Count == 0 ? "nenhuma" : string.Join(", ", desconhecidas)));
        foreach (var palavra in desconhecidas)
        {
            var sugestao = palavra.Length >= 5 ? SpellingHints.SuggestClosest(palavra) : null;
            Line(lines, $"    {palavra} -> {(sugestao is null ? "sem sugestão" : sugestao)}");
        }

        var tecnicosPreservados = new[] { "branch", "webhook", "commit" }
            .All(t => !desconhecidas.Contains(t, StringComparer.OrdinalIgnoreCase));
        Line(lines, $"  termos técnicos preservados: {tecnicosPreservados}");
        return tecnicosPreservados ? Pass : Fail;
    }

    /// <summary>
    /// Regressão do crash ArgumentNullException('text') no restore do clipboard: null/vazio não
    /// podem chegar ao Clipboard.SetText, e um valor válido deve ser devolvido.
    /// </summary>
    private static int RunTestClipboardRestore(List<string> lines)
    {
        string? original = null;
        try
        {
            if (Clipboard.ContainsText())
            {
                original = Clipboard.GetText();
            }
        }
        catch (Exception ex)
        {
            Line(lines, $"  SKIP: clipboard indisponível ({ex.GetType().Name})");
            return Skip;
        }

        var ok = true;
        try
        {
            Clipboard.SetText("texto-inserido");
            VozBridge.Insertion.TextInserter.RestoreClipboard(null, "texto-inserido");
            var ficou = Clipboard.GetText();
            ok &= ficou == "texto-inserido";
            Line(lines, $"  null não mexe no clipboard: {ficou == "texto-inserido"}");

            VozBridge.Insertion.TextInserter.RestoreClipboard("", "texto-inserido");
            ok &= Clipboard.GetText() == "texto-inserido";
            Line(lines, $"  vazio não mexe no clipboard: {Clipboard.GetText() == "texto-inserido"}");

            VozBridge.Insertion.TextInserter.RestoreClipboard("original", "texto-inserido");
            ok &= Clipboard.GetText() == "original";
            Line(lines, $"  valor anterior restaurado: {Clipboard.GetText() == "original"}");
        }
        catch (Exception ex)
        {
            ok = false;
            Line(lines, $"  FAIL: exceção {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            try
            {
                if (!string.IsNullOrEmpty(original))
                {
                    Clipboard.SetText(original);
                }
            }
            catch
            {
                // sem drama: o teste já terminou
            }
        }

        return ok ? Pass : Fail;
    }

    /// <summary>
    /// Prova que fala contínua longa é cortada em segmentos ≤ 8 s nos pontos de silêncio, para o
    /// decode não virar um bloco de vários segundos e travar a frase seguinte na fila.
    /// </summary>
    /// <summary>
    /// Reproduz o crash 0xC0000005 em AcceptWaveform: quadros empurrados por DUAS threads ao mesmo
    /// tempo no mesmo provider (thread de áudio + drain do pré-buffer na UI).
    /// </summary>
    private static int RunTestVadRace(List<string> lines)
    {
        var settings = new SettingsStore().Load();
        var config = settings.ProviderOrDefault("parakeet");
        if (ProviderPresets.TransportOf("parakeet") != SttTransport.SherpaLocal)
        {
            Line(lines, "SKIP: provider parakeet indisponível");
            return Skip;
        }

        return RunBlocking(async () =>
        {
            var provider = new SherpaLocalProvider(config, settings.EndpointingMs, settings.SpeechThreshold,
                true, settings.VadThreshold);
            await using var _ = provider;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            await provider.StartAsync(timeout.Token);

            var frame = new byte[3200]; // 100 ms de silêncio
            var erros = 0;
            var tarefas = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            {
                for (var i = 0; i < 80; i++)
                {
                    try
                    {
                        provider.PushAsync(frame, timeout.Token).GetAwaiter().GetResult();
                    }
                    catch
                    {
                        Interlocked.Increment(ref erros);
                    }
                }
            })).ToArray();
            await Task.WhenAll(tarefas);

            Line(lines, $"  quadros concorrentes: 160 (2 x 80) | erros: {erros}");
            var ok = erros == 0;
            Line(lines, ok
                ? "PASS: VAD alimentado concorrentemente sem falha"
                : "FAIL: PushAsync concorrente lançou exceção");
            return ok ? 0 : 1;
        }, lines);
    }

    private static int RunTestSplit(List<string> lines)
    {
        const int taxa = 16000;
        const int maxMs = 8000;

        // 20 s de "fala" (senoide) com pausas de 200 ms em 7 s e 14 s
        var amostras = new float[taxa * 20];
        for (var i = 0; i < amostras.Length; i++)
        {
            amostras[i] = (float)(0.3 * Math.Sin(2 * Math.PI * 220 * i / taxa));
        }

        foreach (var pausaMs in new[] { 7000, 14000 })
        {
            var inicio = pausaMs * taxa / 1000;
            var fim = inicio + 200 * taxa / 1000;
            for (var i = inicio; i < fim && i < amostras.Length; i++)
            {
                amostras[i] = 0f;
            }
        }

        var partes = VozBridge.Stt.SherpaLocalProvider.SplitLong(amostras, maxMs, taxa);
        var duracoes = partes.Select(p => p.Length * 1000 / taxa).ToList();
        var cortes = new List<int>();
        var acumulado = 0;
        foreach (var parte in partes)
        {
            acumulado += parte.Length;
            cortes.Add(acumulado * 1000 / taxa);
        }

        Line(lines, $"  com pausas -> partes: {partes.Count} ({string.Join(", ", duracoes.Select(d => d + " ms"))})");
        Line(lines, $"  cortes em: {string.Join(", ", cortes.Take(cortes.Count - 1).Select(c => c + " ms"))}");

        // Exigência: o corte tem de cair DENTRO da pausa (7000–7200 e 14000–14200), +-150 ms.
        var cortesValidos = cortes.Take(cortes.Count - 1).ToList();
        var corteOk = cortesValidos.Count == 2
                      && Math.Abs(cortesValidos[0] - 7100) <= 150
                      && Math.Abs(cortesValidos[1] - 14100) <= 150;

        // Tom contínuo, sem pausa plantada: nada de parte minúscula (>=300 ms) nem acima do teto.
        var continuo = new float[taxa * 20];
        for (var i = 0; i < continuo.Length; i++)
        {
            continuo[i] = (float)(0.3 * Math.Sin(2 * Math.PI * 220 * i / taxa));
        }

        var partesContinuas = VozBridge.Stt.SherpaLocalProvider.SplitLong(continuo, maxMs, taxa);
        var duracoesContinuas = partesContinuas.Select(p => p.Length * 1000 / taxa).ToList();
        Line(lines, $"  tom contínuo -> partes: {partesContinuas.Count} ({string.Join(", ", duracoesContinuas.Select(d => d + " ms"))})");

        var ok = corteOk
                 && duracoes.All(d => d <= maxMs)
                 && duracoesContinuas.All(d => d <= maxMs && d >= 300);
        Line(lines, $"  corte dentro da pausa: {corteOk}; contínuo entre 300 ms e {maxMs} ms: {duracoesContinuas.All(d => d <= maxMs && d >= 300)}");
        return ok ? Pass : Fail;
    }

    private static int RunBenchWhisper(string[] args, List<string> lines)
    {
        var dir = ReadOption(args, "--dir");
        var wav = ReadOption(args, "--wav");
        var lang = ReadOption(args, "--lang") ?? "pt";
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) ||
            string.IsNullOrWhiteSpace(wav) || !File.Exists(wav))
        {
            Line(lines, "uso: --bench-whisper --dir <pasta-do-modelo> --wav <arquivo.wav> [--lang pt]");
            return Fail;
        }

        var pcm = ReadWavPcm16(wav, out var sampleRate);
        if (pcm.Length == 0 || sampleRate != 16000)
        {
            Line(lines, $"FAIL: WAV precisa ser PCM 16 kHz mono 16-bit (recebido {sampleRate} Hz)");
            return Fail;
        }

        var samples = new float[pcm.Length / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8)) / 32768f;
        }

        try
        {
            SherpaLocalProvider.PreloadOnnxRuntime();
            // Seleção por NOME conhecido e, no fallback, pelo menor ARQUIVO (int8 é o menor) —
            // nunca por comprimento do caminho.
            static string? Escolher(string dir, string padrao, string? preferido)
            {
                var exato = Directory.GetFiles(dir, padrao)
                    .FirstOrDefault(f => Path.GetFileName(f).Equals(preferido, StringComparison.OrdinalIgnoreCase));
                // fallback: o menor arquivo é o quantizado (int8)
                return exato ?? Directory.GetFiles(dir, padrao)
                    .OrderBy(f => new FileInfo(f).Length)
                    .FirstOrDefault();
            }

            var enc = Escolher(dir, "*encoder*.onnx", "turbo-encoder.int8.onnx");
            var dec = Escolher(dir, "*decoder*.onnx", "turbo-decoder.int8.onnx");
            var tok = Directory.GetFiles(dir, "*tokens*.txt").FirstOrDefault();
            if (enc is null || dec is null || tok is null)
            {
                Line(lines, $"FAIL: modelo incompleto em {dir} (encoder/decoder/tokens)");
                return Fail;
            }

            var config = new SherpaOnnx.OfflineRecognizerConfig();
            config.FeatConfig.SampleRate = 16000;
            config.FeatConfig.FeatureDim = 80;
            config.ModelConfig.Whisper = new SherpaOnnx.OfflineWhisperModelConfig
            {
                Encoder = enc,
                Decoder = dec,
                Language = lang,
                Task = "transcribe",
                TailPaddings = -1,
            };
            config.ModelConfig.Tokens = tok;
            config.ModelConfig.NumThreads = 6;
            config.ModelConfig.Provider = "cpu";
            config.ModelConfig.ModelType = "whisper";

            var carga = System.Diagnostics.Stopwatch.StartNew();
            using var rec = new SherpaOnnx.OfflineRecognizer(config);
            carga.Stop();

            var decode = System.Diagnostics.Stopwatch.StartNew();
            using var stream = rec.CreateStream();
            stream.AcceptWaveform(16000, samples);
            rec.Decode(stream);
            decode.Stop();

            var audioSec = samples.Length / 16000.0;
            var texto = stream.Result.Text?.Trim() ?? "";
            Line(lines, $"  modelo: {Path.GetFileName(enc)} + {Path.GetFileName(dec)} | lang={lang}");
            Line(lines, $"  carga {carga.Elapsed.TotalSeconds:0.0} s · decode {decode.Elapsed.TotalSeconds:0.00} s "
                      + $"para {audioSec:0.0} s de áudio (RTF {decode.Elapsed.TotalSeconds / audioSec:0.00})");
            Line(lines, $"  texto: {texto}");
            return Pass;
        }
        catch (Exception ex)
        {
            Line(lines, $"FAIL: {ex.Message}");
            return Fail;
        }
    }

    private static int RunTestModelPath(string[] args, List<string> lines)
    {
        var dir = ReadOption(args, "--dir") ?? ProviderPresets.DefaultParakeetModelPath();
        var ok = SherpaLocalProvider.ValidateModel(dir, out var erro);
        Line(lines, $"{(ok ? "PASS" : "FAIL")}: {dir} → {(ok ? "modelo Parakeet válido" : erro)}");
        return ok ? Pass : Fail;
    }

    private static int RunTestExit(List<string> lines)
    {
        System.Windows.Forms.Application.EnableVisualStyles();
        var tipo = typeof(VozBridge.App.TrayApplicationContext);
        var ctx = (System.Windows.Forms.ApplicationContext)Activator.CreateInstance(tipo)!;
        var toggle = tipo.GetMethod("ToggleDictation", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var sair = tipo.GetMethod("RequestExit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var liga = new System.Windows.Forms.Timer { Interval = 2500 };
        liga.Tick += (_, _) =>
        {
            liga.Stop();
            Line(lines, "  ditado ligado (F9 simulado)");
            toggle.Invoke(ctx, null);
        };

        var encerra = new System.Windows.Forms.Timer { Interval = 7000 };
        encerra.Tick += (_, _) =>
        {
            encerra.Stop();
            Line(lines, "  saída solicitada durante o ditado");
            sair.Invoke(ctx, null);
        };

        liga.Start();
        encerra.Start();
        System.Windows.Forms.Application.Run(ctx);
        sw.Stop();
        Line(lines, $"PASS: processo encerrou em {sw.Elapsed.TotalSeconds:0.0} s");
        return Pass;
    }

    private static int RunTestDecode(string[] args, List<string> lines)
    {
        var store = new SettingsStore();
        var settings = store.Load();
        var providerId = ReadOption(args, "--provider") ?? settings.ProviderId;
        var wav = ReadOption(args, "--wav");
        if (string.IsNullOrWhiteSpace(wav) || !File.Exists(wav))
        {
            Line(lines, "uso: --test-decode --provider parakeet --wav <arquivo.wav>");
            return Fail;
        }

        var preset = ProviderPresets.Get(providerId);
        if (preset is null)
        {
            Line(lines, $"provider desconhecido: {providerId}");
            return Fail;
        }

        var config = settings.ProviderOrDefault(preset.Id);
        var pcm = ReadWavPcm16(wav, out var sampleRate);
        if (pcm.Length == 0)
        {
            Line(lines, "FAIL: WAV vazio ou formato não suportado (esperado PCM 16 kHz mono 16-bit)");
            return Fail;
        }

        var useVad = args.Contains("--vad") || (settings.UseSileroVad && !args.Contains("--rms"));
        var endpointing = int.TryParse(ReadOption(args, "--endpointing"), out var ep) ? ep : settings.EndpointingMs;
        var limiarFala = settings.SpeechThreshold;
        var vadThreshold = float.TryParse(ReadOption(args, "--vad-threshold"), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var vt) ? vt : settings.VadThreshold;
        Line(lines, $"provider={preset.Id} | wav={Path.GetFileName(wav)} | {pcm.Length / 2.0 / sampleRate:0.0}s @ {sampleRate} Hz | segmentação={(useVad ? "silero-vad" : "rms")} | endpointing={endpointing} ms");

        return RunBlocking(async () =>
        {
            ISttProvider provider = preset.Transport switch
            {
                SttTransport.SherpaLocal => new SherpaLocalProvider(config, endpointing, limiarFala,
                    useVad, vadThreshold),
                _ => throw new InvalidOperationException(
                    $"--test-decode mede apenas provedores locais (recebido {preset.Transport})."),
            };

            await using var _ = provider;

            var chegadas = new List<(DateTimeOffset At, string Text)>();
            provider.FinalText += t => chegadas.Add((DateTimeOffset.Now, t));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));

            var carga = System.Diagnostics.Stopwatch.StartNew();
            await provider.StartAsync(timeout.Token);
            carga.Stop();
            Line(lines, $"carga do modelo: {carga.Elapsed.TotalSeconds:0.0} s");

            // Injeta o WAV em tempo real (100 ms por frame), como se fosse o microfone, e guarda
            // o instante da última fala para medir a latência sentida (endpointing + decode).
            var frame = 3200;
            var limiar = limiarFala;
            DateTimeOffset? ultimaFala = null;
            var duracao = pcm.Length / 2.0 / sampleRate;
            for (var i = 0; i < pcm.Length; i += frame)
            {
                var len = Math.Min(frame, pcm.Length - i);
                var slice = new byte[len];
                Array.Copy(pcm, i, slice, 0, len);
                await provider.PushAsync(slice, timeout.Token);
                if (Rms16(slice) >= limiar)
                {
                    ultimaFala = DateTimeOffset.Now;
                }

                await Task.Delay(100, timeout.Token);
            }

            // 1,5 s de silêncio para fechar a última frase
            var silencio = new byte[frame];
            for (var i = 0; i < 15; i++)
            {
                await provider.PushAsync(silencio, timeout.Token);
                await Task.Delay(100, timeout.Token);
            }

            var limite = DateTimeOffset.Now.AddSeconds(45);
            while (DateTimeOffset.Now < limite)
            {
                await Task.Delay(200, timeout.Token);
            }

            await provider.StopAsync(CancellationToken.None);

            if (chegadas.Count == 0)
            {
                Line(lines, "FAIL: nenhum texto final");
                return Fail;
            }

            for (var i = 0; i < chegadas.Count; i++)
            {
                var (at, text) = chegadas[i];
                var latencia = ultimaFala is null ? 0 : Math.Max(0, (at - ultimaFala.Value).TotalSeconds);
                Line(lines, $"[{i + 1}] +{latencia:0.00} s desde a última fala: {text}");
            }

            Line(lines, $"áudio: {duracao:0.0} s | blocos reconhecidos: {chegadas.Count}");
            return Pass;
        }, lines);
    }

    private static int Rms16(byte[] pcm)
    {
        long soma = 0;
        var n = pcm.Length / 2;
        for (var i = 0; i < n; i++)
        {
            var sample = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
            soma += (long)sample * sample;
        }

        return n == 0 ? 0 : (int)Math.Sqrt(soma / (double)n);
    }

    private static byte[] ReadWavPcm16(string path, out int sampleRate)
    {
        sampleRate = 0;
        var bytes = File.ReadAllBytes(path);
        var offset = 0;
        var length = 0;
        for (var i = 12; i + 8 <= bytes.Length;)
        {
            var id = System.Text.Encoding.ASCII.GetString(bytes, i, 4);
            var size = BitConverter.ToInt32(bytes, i + 4);
            if (id == "fmt ")
            {
                var format = BitConverter.ToInt16(bytes, i + 8);
                var channels = BitConverter.ToInt16(bytes, i + 10);
                var bits = BitConverter.ToInt16(bytes, i + 22);
                sampleRate = BitConverter.ToInt32(bytes, i + 12);
                if (format != 1 || channels != 1 || bits != 16 || sampleRate != 16000)
                {
                    return Array.Empty<byte>();
                }
            }
            else if (id == "data")
            {
                var start = i + 8;
                length = Math.Min(size, bytes.Length - start);
                offset = start;
                break;
            }

            i += 8 + size + (size % 2);
        }

        if (length <= 0)
        {
            return Array.Empty<byte>();
        }

        var pcm = new byte[length];
        Array.Copy(bytes, offset, pcm, 0, length);
        return pcm;
    }

    private static int RunTestNoAudio(List<string> lines)
    {
        var roots = new[]
        {
            AppPaths.LocalDir,
            AppContext.BaseDirectory,
            Path.Combine(Path.GetTempPath(), "VozBridge"),
        };

        var found = new List<string>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Line(lines, $"varrendo: {root}");
            if (!Directory.Exists(root))
            {
                Line(lines, "  (inexistente)");
                continue;
            }

            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    if (AudioExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    {
                        found.Add(file);
                    }
                }
            }
            catch (Exception ex)
            {
                Line(lines, $"  AVISO: falha ao varrer: {ex.Message}");
            }
        }

        if (found.Count == 0)
        {
            Line(lines, "PASS: nenhum arquivo de áudio encontrado.");
            return Pass;
        }

        foreach (var file in found)
        {
            Line(lines, $"  áudio encontrado: {file}");
        }

        Line(lines, "FAIL: arquivos de áudio em disco.");
        return Fail;
    }

    private static string? ReadOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static int RunBlocking(Func<Task<int>> body, List<string> lines)
    {
        try
        {
            return body().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Line(lines, $"FAIL: {ex.GetType().Name}: {ex.Message}");
            return Fail;
        }
    }

    private static void Line(List<string> lines, string text)
    {
        Console.WriteLine(text);
        lines.Add(text);
    }
}
