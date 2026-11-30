using VozBridge.Input;

namespace VozBridge.App;

/// <summary>Janela que estava em foco no início do ditado — destino único da inserção.</summary>
public readonly record struct TargetWindow(IntPtr Hwnd, uint Pid, string Title)
{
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

        target = new TargetWindow(hwnd, pid, NativeMethods.WindowTitle(hwnd));
        return true;
    }

    public bool IsForeground() =>
        Hwnd != IntPtr.Zero && NativeMethods.GetForegroundWindow() == Hwnd;

    public bool StillAlive() => Hwnd != IntPtr.Zero && NativeMethods.IsWindow(Hwnd);
}
