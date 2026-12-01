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
            : !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(keyEnv));

        Line(lines, $"provider: {preset.Id} ({preset.DisplayName})");
        Line(lines, $"transport: {preset.Transport}");
        Line(lines, $"endpoint: {(string.IsNullOrWhiteSpace(config.BaseUrl) ? "(local)" : config.BaseUrl)}");
        Line(lines, $"model: {(string.IsNullOrWhiteSpace(config.Model) ? "(padrão do servidor)" : config.Model)}");
        Line(lines, $"keyEnv: {keyEnv}={(string.IsNullOrWhiteSpace(keyEnv) ? "N/A" : keySet ? "SET" : "UNSET")}");

        return preset.Transport switch
        {
            SttTransport.XaiStreaming => TestXai(settings, config, keySet, lines),
            SttTransport.OpenAiBatch => TestBatch(config, keySet, lines),
            SttTransport.SherpaLocal => TestParakeet(config, lines),
            SttTransport.WindowsSpeech => TestWindowsSpeech(config, args, lines),
            _ => TestVosk(config, lines),
        };
    }

    private static int TestXai(AppSettings settings, ProviderConfig config, bool keySet, List<string> lines)
    {
        return RunBlocking(async () =>
        {
            await using var provider = new XaiStreamingProvider(config, settings.Terms, settings.EndpointingMs);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            try
            {
                await provider.StartAsync(timeout.Token);
            }
            catch (SttConnectionException ex) when (ex.AuthFailure)
            {
                if (!keySet)
                {
                    Line(lines, "API alcançável, credencial ausente");
                    return Skip;
                }

                Line(lines, $"FAIL: {ex.Message}");
                return Fail;
            }
            catch (Exception ex)
            {
                Line(lines, $"FAIL: {ex.Message}");
                return Fail;
            }

            Line(lines, "evento: transcript.created");

            var silence = WavEncoder.Silence(100);
            for (var i = 0; i < 10; i++)
            {
                await provider.PushAsync(silence, timeout.Token);
                await Task.Delay(100, timeout.Token);
            }

            await provider.StopAsync(CancellationToken.None);
            Line(lines, "PASS: handshake + finalize concluídos");
            return Pass;
        }, lines);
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

    private static int TestVosk(ProviderConfig config, List<string> lines)
    {
        return RunBlocking(async () =>
        {
            var path = string.IsNullOrWhiteSpace(config.ModelPath)
                ? ProviderPresets.DefaultVoskModelPath()
                : config.ModelPath;
            Line(lines, $"modelPath: {path}");
            if (!VoskLocalProvider.ValidateModel(path, out var error))
            {
                Line(lines, $"SKIP: {error}");
                return Skip;
            }

            await using var provider = new VoskLocalProvider(config);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await provider.StartAsync(timeout.Token);
            }
            catch (Exception ex)
            {
                Line(lines, $"FAIL: {ex.Message}");
                return Fail;
            }

            var frame = WavEncoder.Silence(100);
            for (var i = 0; i < 5; i++)
            {
                await provider.PushAsync(frame, timeout.Token);
            }

            await provider.StopAsync(CancellationToken.None);
            VoskModelCache.Unload();
            Line(lines, "PASS: modelo carregado e áudio de teste processado");
            return Pass;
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

    private static int TestWindowsSpeech(ProviderConfig config, string[] args, List<string> lines)
    {
        var idiomas = WindowsSpeechProvider.SupportedLanguages();
        Line(lines, "idiomas instalados no motor do Windows: " + string.Join(", ", idiomas));
        if (!WindowsSpeechProvider.IsSupported())
        {
            Line(lines, "SKIP: nenhum idioma instalado para Windows Speech");
            return Skip;
        }

        return RunBlocking(async () =>
        {
            await using var provider = new WindowsSpeechProvider(config);
            var texto = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            provider.FinalText += t => texto.TrySetResult(t);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            try
            {
                await provider.StartAsync(timeout.Token);
            }
            catch (Exception ex)
            {
                Line(lines, $"FAIL: {ex.Message}");
                return Fail;
            }

            var wav = ReadOption(args, "--wav");
            if (!string.IsNullOrWhiteSpace(wav) && File.Exists(wav))
            {
                Line(lines, $"tocando '{Path.GetFileName(wav)}' nos alto-falantes; o motor vai escutar pelo microfone…");
                var inicio = DateTimeOffset.Now;
                using var player = new System.Media.SoundPlayer(wav);
                player.Play();
                var aguardado = await Task.WhenAny(texto.Task, Task.Delay(TimeSpan.FromSeconds(25)));
                if (aguardado == texto.Task)
                {
                    var duracao = DateTimeOffset.Now - inicio;
                    Line(lines, $"texto final em {duracao.TotalSeconds:0.00} s: {texto.Task.Result}");
                    Line(lines, "PASS (latência do motor do Windows)");
                    await provider.StopAsync(CancellationToken.None);
                    return Pass;
                }

                Line(lines, "FAIL: nenhum texto reconhecido em 25 s (microfone sem eco? volume baixo?)");
                await provider.StopAsync(CancellationToken.None);
                return Fail;
            }

            await Task.Delay(1500, timeout.Token);
            await provider.StopAsync(CancellationToken.None);
            Line(lines, "PASS: motor iniciado (use --wav <arquivo> para medir latência com áudio real)");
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

        Line(lines, $"provider={preset.Id} | wav={Path.GetFileName(wav)} | {pcm.Length / 2.0 / sampleRate:0.0}s @ {sampleRate} Hz");

        return RunBlocking(async () =>
        {
            ISttProvider provider = preset.Transport switch
            {
                SttTransport.SherpaLocal => new SherpaLocalProvider(config, settings.EndpointingMs, settings.SpeechThreshold),
                SttTransport.VoskLocal => new VoskLocalProvider(config),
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
            var limiar = settings.SpeechThreshold;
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
