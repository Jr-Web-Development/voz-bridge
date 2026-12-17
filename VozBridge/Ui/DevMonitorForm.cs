#if DEVTOOLS
using System.Diagnostics;
using VozBridge.App;

namespace VozBridge.Ui;

/// <summary>
/// Monitor de recursos em tempo real. Compilado SOMENTE com DEVTOOLS (-p:DevTools=true): tanto esta
/// classe quanto o item de menu da bandeja ficam de fora da build publicada na Store.
/// </summary>
internal sealed class DevMonitorForm : Form
{
    private readonly DictationController? _controller;
    private readonly Label _label = new();
    private readonly Label _rodape = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private readonly Process _proc = Process.GetCurrentProcess();
    private DateTime _cpuUltimoEm = DateTime.UtcNow;
    private TimeSpan _cpuUltimo = TimeSpan.Zero;
    private double _cpuPercentual;
    private long _ramInicial;
    private long _heapInicial;

    public DevMonitorForm(DictationController? controller)
    {
        _controller = controller;
        Text = "VozBridge — Monitor (dev)";
        ClientSize = new Size(580, 470);
        MinimumSize = new Size(520, 430);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.FromArgb(24, 26, 30);
        ForeColor = Color.FromArgb(230, 232, 236);

        _label.Dock = DockStyle.Fill;
        _label.Font = new Font("Consolas", 9.5f);
        _label.Padding = new Padding(14, 10, 14, 10);
        _label.ForeColor = ForeColor;
        _label.BackColor = BackColor;
        _label.Text = "Carregando…";

        _rodape.Dock = DockStyle.Bottom;
        _rodape.Height = 28;
        _rodape.Padding = new Padding(14, 0, 14, 0);
        _rodape.TextAlign = ContentAlignment.MiddleLeft;
        _rodape.Font = new Font("Segoe UI", 8f);
        _rodape.ForeColor = Color.FromArgb(150, 156, 166);
        _rodape.BackColor = BackColor;
        _rodape.Text = "Atualiza a cada 0,5 s · janela disponível só na build de desenvolvimento";

        Controls.Add(_label);
        Controls.Add(_rodape);

        _cpuUltimo = _proc.TotalProcessorTime;
        _proc.Refresh();
        _ramInicial = _proc.WorkingSet64;
        _heapInicial = GC.GetTotalMemory(false);

        _timer.Tick += (_, _) => Atualizar();
        Shown += (_, _) => _timer.Start();
        FormClosed += (_, _) => _timer.Dispose();
    }

    /// <summary>Renderiza o quadro atual (também usado pelo modo de teste/captura).</summary>
    internal void Atualizar()
    {
        try
        {
            _proc.Refresh();
            var agora = DateTime.UtcNow;
            var cpu = _proc.TotalProcessorTime;
            var dt = (agora - _cpuUltimoEm).TotalSeconds;
            if (dt > 0.05)
            {
                _cpuPercentual = (cpu - _cpuUltimo).TotalSeconds / dt * 100.0 / Environment.ProcessorCount;
                _cpuUltimoEm = agora;
                _cpuUltimo = cpu;
            }

            var ram = _proc.WorkingSet64 / 1048576.0;
            var privada = _proc.PrivateMemorySize64 / 1048576.0;
            var pico = _proc.PeakWorkingSet64 / 1048576.0;
            var ramInicial = _ramInicial / 1048576.0;
            var heap = GC.GetTotalMemory(false) / 1048576.0;
            var heapInicial = _heapInicial / 1048576.0;
            var alocado = GC.GetTotalAllocatedBytes(false) / 1048576.0;
            var uptime = DateTime.Now - _proc.StartTime;

            var estado = _controller?.State.ToString() ?? "—";
            var microfone = _controller is null ? "—" : (_controller.IsCapturingAudio ? "aberto" : "fechado");
            var provedor = _controller?.Settings.ProviderId ?? "—";
            var fila = _controller?.Queue.Count.ToString() ?? "—";
            var revisar = _controller?.UnknownWordSummary.Count.ToString() ?? "—";
            var correcoes = _controller?.Settings.Corrections.Count.ToString() ?? "—";
            var termos = _controller?.Settings.Terms.Count.ToString() ?? "—";

            _label.Text =
                $"MEMÓRIA\n" +
                $"  RAM atual ............. {ram,7:0.0} MB   (início {ramInicial,6:0.0} MB · Δ {ram - ramInicial:+0.0;-0.0;0.0} MB)\n" +
                $"  Pico de RAM ........... {pico,7:0.0} MB\n" +
                $"  Memória privada ....... {privada,7:0.0} MB\n" +
                $"  Heap gerenciado ....... {heap,7:0.0} MB   (início {heapInicial,6:0.0} MB · Δ {heap - heapInicial:+0.0;-0.0;0.0} MB)\n" +
                $"  Alocado desde o início  {alocado,7:0.0} MB\n" +
                $"  GC (gen 0/1/2) ........ {GC.CollectionCount(0)} / {GC.CollectionCount(1)} / {GC.CollectionCount(2)}\n" +
                $"\n" +
                $"CPU E PROCESSO\n" +
                $"  CPU do processo ....... {_cpuPercentual,5:0.0} %  (de {Environment.ProcessorCount} núcleos)\n" +
                $"  Threads ............... {_proc.Threads.Count}\n" +
                $"  Handles ............... {_proc.HandleCount}\n" +
                $"  Tempo ativo ........... {uptime:hh\\:mm\\:ss}\n" +
                $"\n" +
                $"DITADO\n" +
                $"  Estado ................ {estado}\n" +
                $"  Microfone ............. {microfone}\n" +
                $"  Provedor .............. {provedor}\n" +
                $"  Fila de colagem ....... {fila} texto(s)\n" +
                $"  Palavras a revisar .... {revisar} distinta(s)\n" +
                $"  Correções / termos .... {correcoes} / {termos}\n";
        }
        catch (Exception ex)
        {
            _label.Text = "Falha ao medir: " + ex.Message;
        }
    }
}

#endif
