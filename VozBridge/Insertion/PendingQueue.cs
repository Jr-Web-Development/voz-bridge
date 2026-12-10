using VozBridge.App;
using VozBridge.Input;

namespace VozBridge.Insertion;

public sealed record PendingText(string Text, IntPtr Hwnd, uint Pid, string Title, DateTimeOffset At);

/// <summary>
/// Fila em memória de textos que não puderam ser inseridos no alvo.
/// Todas as operações devem rodar na thread de UI (clipboard + SendInput).
/// </summary>
public sealed class PendingQueue
{
    private const int PasteGapMs = 150;

    private readonly List<PendingText> _items = new();
    private readonly TextInserter _inserter;

    public PendingQueue(TextInserter inserter) => _inserter = inserter;

    public int Count => _items.Count;

    public event Action? Changed;

    public IReadOnlyList<PendingText> Snapshot() => _items.ToList();

    public void Enqueue(string text, TargetWindow target)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _items.Add(new PendingText(text, target.Hwnd, target.Pid, target.Title, DateTimeOffset.Now));
        Diagnostics.Log.Info($"Texto enfileirado para '{target.Title}' (fila={_items.Count}).");
        Changed?.Invoke();
    }

    public int Clear()
    {
        var removed = _items.Count;
        _items.Clear();
        if (removed > 0)
        {
            Changed?.Invoke();
        }

        return removed;
    }

    /// <summary>Cola, em ordem, as entradas cuja janela é o foreground atual; para se o foco mudar.</summary>
    public async Task<int> PasteForForegroundAsync(IntPtr foreground, string pasteChord)
    {
        if (foreground == IntPtr.Zero || _items.Count == 0)
        {
            return 0;
        }

        var elegiveis = _items.Count(i => i.Hwnd == foreground);
        if (elegiveis == 0)
        {
            return 0;
        }

        Diagnostics.Log.Info($"Fila: tentando colar {elegiveis} bloco(s) na janela ativa.");
        var pasted = 0;
        foreach (var item in _items.Where(i => i.Hwnd == foreground).ToList())
        {
            if (NativeMethods.GetForegroundWindow() != foreground)
            {
                break;
            }

            if (_inserter.TryInsert(item.Text, foreground, pasteChord))
            {
                _items.Remove(item);
                pasted++;
            }
            else
            {
                break;
            }

            await Task.Delay(PasteGapMs).ConfigureAwait(true);
        }

        if (pasted > 0)
        {
            Diagnostics.Log.Info($"Fila: {pasted} bloco(s) colado(s); restam {_items.Count}.");
            Changed?.Invoke();
        }
        else
        {
            Diagnostics.Log.Info(
                $"Fila: nenhum bloco colado (foco atual {NativeMethods.GetForegroundWindow()} != alvo {foreground}).");
        }

        return pasted;
    }

    /// <summary>Ação manual do menu: cola na janela ativa agora.</summary>
    public Task<int> PasteForActiveWindowAsync(string pasteChord) =>
        PasteForForegroundAsync(NativeMethods.GetForegroundWindow(), pasteChord);
}
