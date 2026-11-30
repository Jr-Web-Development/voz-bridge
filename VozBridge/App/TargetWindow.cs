using VozBridge.Input;

namespace VozBridge.App;

/// <summary>Janela que estava em foco no início do ditado — destino único da inserção.</summary>
public readonly record struct TargetWindow(IntPtr Hwnd, uint Pid, string Title)
{
    /// <summary>Janelas do shell que nunca são destino válido de colagem.</summary>
    private static readonly string[] ShellClasses =
    {
        "NotifyIconOverflowWindow", // flyout dos ícones ocultos da bandeja
        "TopLevelWindowForOverflowXamlIsland",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "Windows.UI.Core.CoreWindow",
    };

    public static bool TryCapture(out TargetWindow target, out string? error)
    {
        target = default;
        error = null;

        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            error = "Nenhuma janela ativa para receber o texto.";
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == (uint)Environment.ProcessId)
        {
            error = "Foque a janela de destino antes de ativar o ditado.";
            return false;
        }

        var windowClass = NativeMethods.WindowClass(hwnd);
        if (ShellClasses.Contains(windowClass, StringComparer.OrdinalIgnoreCase))
        {
            // Acontece quando o F9 é apertado com o flyout da bandeja em foco: o texto iria
            // para uma janela do próprio shell e nunca apareceria no campo desejado.
            error = "A janela em foco é a barra de tarefas / área de notificação. "
                + "Clique na janela de destino antes de ativar o ditado.";
            return false;
        }

        target = new TargetWindow(hwnd, pid, NativeMethods.WindowTitle(hwnd));
        return true;
    }

    public bool IsForeground() =>
        Hwnd != IntPtr.Zero && NativeMethods.GetForegroundWindow() == Hwnd;

    public bool StillAlive() => Hwnd != IntPtr.Zero && NativeMethods.IsWindow(Hwnd);
}
