using System.Runtime.InteropServices;
using VozBridge.App;
using VozBridge.Input;

namespace VozBridge.Insertion;

/// <summary>Insere texto via clipboard + Ctrl+V. Nunca envia Enter nem executa comandos.</summary>
public sealed class TextInserter
{
    private const int ClipboardRetries = 5;
    private const int ClipboardRetryDelayMs = 40;
    private const int ClipboardRestoreDelayMs = 700;

    private readonly UiDispatcher _dispatcher;

    public TextInserter(UiDispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>Motivo da última falha de inserção (diagnóstico no log).</summary>
    public string? LastFailure { get; private set; }

    private bool Fail(string reason)
    {
        LastFailure = reason;
        return false;
    }

    public bool TryInsert(string text, IntPtr target, string pasteChord)
    {
        LastFailure = null;
        if (string.IsNullOrEmpty(text) || target == IntPtr.Zero)
        {
            return Fail("texto vazio ou alvo inválido");
        }

        if (!NativeMethods.IsWindow(target))
        {
            return Fail("a janela de destino foi fechada");
        }

        if (NativeMethods.GetForegroundWindow() != target)
        {
            return Fail("a janela de destino não está em foco");
        }

        string? previous = null;
        var hadPrevious = false;
        try
        {
            if (Clipboard.ContainsText())
            {
                previous = Clipboard.GetText();
                hadPrevious = true;
            }
        }
        catch (Exception ex) when (ex is ExternalException or ThreadStateException)
        {
            Diagnostics.Log.Error("Falha ao ler clipboard anterior", ex);
        }

        if (!TrySetClipboard(text))
        {
            Diagnostics.Log.Error("Falha ao definir clipboard");
            return Fail("o clipboard está travado por outro aplicativo");
        }

        // Recheca o foco imediatamente antes de colar: se mudou, o texto fica no clipboard.
        if (NativeMethods.GetForegroundWindow() != target)
        {
            return Fail("o foco mudou entre copiar e colar");
        }

        if (!SendPasteChord(pasteChord))
        {
            Diagnostics.Log.Error("SendInput falhou ao enviar o atalho de colagem");
            return Fail("SendInput recusado (janela elevada/UIPI?)");
        }

        if (hadPrevious && previous is not null)
        {
            ScheduleClipboardRestore(previous, text);
        }

        return true;
    }

    public static bool TrySetClipboard(string text)
    {
        for (var attempt = 0; attempt < ClipboardRetries; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (Exception ex) when (ex is ExternalException or ThreadStateException)
            {
                if (attempt == ClipboardRetries - 1)
                {
                    return false;
                }

                Thread.Sleep(ClipboardRetryDelayMs);
            }
        }

        return false;
    }

    public static bool SendPasteChord(string pasteChord)
    {
        var withShift = string.Equals(pasteChord, "Ctrl+Shift+V", StringComparison.OrdinalIgnoreCase);
        var inputs = new List<NativeMethods.INPUT>(6)
        {
            NativeMethods.KeyDown(NativeMethods.VK_CONTROL),
        };

        if (withShift)
        {
            inputs.Add(NativeMethods.KeyDown(NativeMethods.VK_SHIFT));
        }

        inputs.Add(NativeMethods.KeyDown((ushort)'V'));
        inputs.Add(NativeMethods.KeyUp((ushort)'V'));

        if (withShift)
        {
            inputs.Add(NativeMethods.KeyUp(NativeMethods.VK_SHIFT));
        }

        inputs.Add(NativeMethods.KeyUp(NativeMethods.VK_CONTROL));

        var array = inputs.ToArray();
        var sent = NativeMethods.SendInput(
            (uint)array.Length,
            array,
            Marshal.SizeOf<NativeMethods.INPUT>());
        if (sent == array.Length)
        {
            return true;
        }

        // Injeção parcial pode deixar Ctrl/Shift presos: solta tudo antes de desistir.
        Diagnostics.Log.Error(
            $"SendInput parcial ({sent}/{array.Length}), erro Win32={Marshal.GetLastWin32Error()}");
        var release = new List<NativeMethods.INPUT>(3);
        if (withShift)
        {
            release.Add(NativeMethods.KeyUp(NativeMethods.VK_SHIFT));
        }

        release.Add(NativeMethods.KeyUp((ushort)'V'));
        release.Add(NativeMethods.KeyUp(NativeMethods.VK_CONTROL));
        var releaseArray = release.ToArray();
        NativeMethods.SendInput(
            (uint)releaseArray.Length,
            releaseArray,
            Marshal.SizeOf<NativeMethods.INPUT>());
        return false;
    }

    private void ScheduleClipboardRestore(string? previousText, string insertedText)
    {
        _ = Task.Delay(ClipboardRestoreDelayMs).ContinueWith(
            _ => _dispatcher.Post(() => RestoreClipboard(previousText, insertedText)),
            TaskScheduler.Default);
    }

    /// <summary>
    /// Devolve o conteúdo anterior do clipboard, mas só se ele existia e o clipboard ainda tem
    /// exatamente o texto que inserimos. A guarda é IsNullOrEmpty de propósito: no WinForms
    /// Clipboard.SetText("") também lança ArgumentNullException('text') — verificado em 2026-12-10 —
    /// então string vazia passava pelo "is not null" do chamador e derrubava o app.
    /// </summary>
    internal static void RestoreClipboard(string? previousText, string insertedText)
    {
        if (string.IsNullOrEmpty(previousText))
        {
            return;
        }

        try
        {
            if (!Clipboard.ContainsText())
            {
                return;
            }

            var atual = Clipboard.GetText() ?? string.Empty;
            if (atual.TrimEnd('\r', '\n') != insertedText.TrimEnd('\r', '\n'))
            {
                return;
            }

            Clipboard.SetText(previousText);
        }
        catch (Exception ex)
        {
            // Nenhuma falha de clipboard pode escapar: perder o "restore" é aceitável, cair não.
            Diagnostics.Log.Error("Falha ao restaurar clipboard", ex);
        }
    }
}
