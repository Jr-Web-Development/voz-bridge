using VozBridge.App;

namespace VozBridge.Input;

/// <summary>
/// Observa EVENT_SYSTEM_FOREGROUND para auto-colagem; cai para polling de 250 ms se o hook falhar.
/// Sempre entrega o callback na thread de UI via <see cref="UiDispatcher"/>.
/// </summary>
public sealed class ForegroundWatcher : IDisposable
{
    private readonly UiDispatcher _dispatcher;
    private readonly WinEventDelegate _callback;
    private IntPtr _hook;
    private System.Windows.Forms.Timer? _timer;
    private IntPtr _lastForeground;

    public ForegroundWatcher(UiDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _callback = OnWinEvent;
    }

    public event Action<IntPtr>? ForegroundChanged;

    public bool UsingHook { get; private set; }

    public void Start()
    {
        _lastForeground = NativeMethods.GetForegroundWindow();
        _hook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _callback,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT);

        UsingHook = _hook != IntPtr.Zero;
        if (!UsingHook)
        {
            Diagnostics.Log.Info("SetWinEventHook falhou; usando polling de 250 ms.");
            _timer = new System.Windows.Forms.Timer { Interval = 250 };
            _timer.Tick += (_, _) => PollForeground();
            _timer.Start();
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (eventType != NativeMethods.EVENT_SYSTEM_FOREGROUND || hwnd == IntPtr.Zero)
        {
            return;
        }

        _dispatcher.Post(() => Raise(hwnd));
    }

    private void PollForeground()
    {
        var current = NativeMethods.GetForegroundWindow();
        if (current == _lastForeground)
        {
            return;
        }

        _lastForeground = current;
        if (current != IntPtr.Zero)
        {
            Raise(current);
        }
    }

    private void Raise(IntPtr hwnd)
    {
        _lastForeground = hwnd;
        ForegroundChanged?.Invoke(hwnd);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }

        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Dispose();
            _timer = null;
        }
    }
}
