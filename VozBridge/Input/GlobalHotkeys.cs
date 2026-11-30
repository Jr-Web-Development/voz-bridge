using System.Text;

namespace VozBridge.Input;

public readonly record struct HotkeySpec(uint Modifiers, uint VirtualKey, string Text)
{
    public static bool TryParse(string? text, out HotkeySpec spec, out string? error)
    {
        spec = default;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Atalho vazio.";
            return false;
        }

        var modifiers = 0u;
        var parts = text.Split(new[] { '+', ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            error = "Atalho inválido.";
            return false;
        }

        for (var i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].Trim().ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= NativeMethods.MOD_CONTROL;
                    break;
                case "alt":
                    modifiers |= NativeMethods.MOD_ALT;
                    break;
                case "shift":
                    modifiers |= NativeMethods.MOD_SHIFT;
                    break;
                case "win":
                case "windows":
                    modifiers |= NativeMethods.MOD_WIN;
                    break;
                default:
                    error = $"Modificador desconhecido: {parts[i]}.";
                    return false;
            }
        }

        var keyText = parts[^1].Trim();
        if (!TryParseKey(keyText, out var vk, out var normalizedKey))
        {
            error = $"Tecla não suportada: {keyText}.";
            return false;
        }

        var display = new StringBuilder();
        if ((modifiers & NativeMethods.MOD_CONTROL) != 0)
        {
            display.Append("Ctrl+");
        }

        if ((modifiers & NativeMethods.MOD_ALT) != 0)
        {
            display.Append("Alt+");
        }

        if ((modifiers & NativeMethods.MOD_SHIFT) != 0)
        {
            display.Append("Shift+");
        }

        if ((modifiers & NativeMethods.MOD_WIN) != 0)
        {
            display.Append("Win+");
        }

        display.Append(normalizedKey);
        spec = new HotkeySpec(modifiers | NativeMethods.MOD_NOREPEAT, vk, display.ToString());
        return true;
    }

    private static bool TryParseKey(string text, out ushort vk, out string normalized)
    {
        vk = 0;
        normalized = "";
        var upper = text.ToUpperInvariant();

        if (upper.Length >= 2 && upper[0] == 'F' && int.TryParse(upper[1..], out var fn))
        {
            if (fn is >= 1 and <= 24)
            {
                vk = (ushort)(0x70 + fn - 1);
                normalized = $"F{fn}";
                return true;
            }

            return false;
        }

        if (upper.Length == 1)
        {
            var c = upper[0];
            if (c is >= 'A' and <= 'Z')
            {
                vk = (ushort)c;
                normalized = upper;
                return true;
            }

            if (c is >= '0' and <= '9')
            {
                vk = (ushort)c;
                normalized = upper;
                return true;
            }
        }

        if (upper is "SPACE" or "ESPAÇO" or "ESPACO")
        {
            vk = 0x20;
            normalized = "Space";
            return true;
        }

        return false;
    }
}

public sealed record HotkeyRegistrationResult(bool PrimaryOk, bool EmergencyOk, string? Error);

/// <summary>Janela message-only que recebe WM_HOTKEY.</summary>
public sealed class GlobalHotkeys : IDisposable
{
    private const int IdPrimary = 1;
    private const int IdEmergency = 2;
    private const int IdTest = 900;

    private readonly HotkeyWindow _window;
    private HotkeySpec? _primary;
    private bool _emergencyRegistered;

    public GlobalHotkeys()
    {
        _window = new HotkeyWindow(HandleMessage);
    }

    public event Action? PrimaryPressed;

    public event Action? EmergencyPressed;

    public HotkeyRegistrationResult Register(string primaryHotkey)
    {
        UnregisterAll();

        if (!HotkeySpec.TryParse(primaryHotkey, out var spec, out var parseError))
        {
            return new HotkeyRegistrationResult(false, false, parseError);
        }

        var primaryOk = NativeMethods.RegisterHotKey(_window.Handle, IdPrimary, spec.Modifiers, spec.VirtualKey);
        if (primaryOk)
        {
            _primary = spec;
        }

        var emergencySpec = new HotkeySpec(
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
            0x78,
            "Ctrl+Shift+F9");
        _emergencyRegistered = NativeMethods.RegisterHotKey(
            _window.Handle,
            IdEmergency,
            emergencySpec.Modifiers,
            emergencySpec.VirtualKey);

        var error = primaryOk
            ? null
            : $"Não foi possível registrar o atalho {spec.Text}: já está em uso.";
        return new HotkeyRegistrationResult(primaryOk, _emergencyRegistered, error);
    }

    public void UnregisterAll()
    {
        if (_window.Handle == IntPtr.Zero)
        {
            return;
        }

        if (_primary is not null)
        {
            NativeMethods.UnregisterHotKey(_window.Handle, IdPrimary);
            _primary = null;
        }

        if (_emergencyRegistered)
        {
            NativeMethods.UnregisterHotKey(_window.Handle, IdEmergency);
            _emergencyRegistered = false;
        }
    }

    /// <summary>Registra em uma janela descartável apenas para checar disponibilidade da combinação.</summary>
    public static bool TryTestRegister(string hotkey, out string? error)
    {
        error = null;
        if (!HotkeySpec.TryParse(hotkey, out var spec, out var parseError))
        {
            error = parseError;
            return false;
        }

        var window = new HotkeyWindow(NoOpHandler);
        try
        {
            if (NativeMethods.RegisterHotKey(window.Handle, IdTest, spec.Modifiers, spec.VirtualKey))
            {
                NativeMethods.UnregisterHotKey(window.Handle, IdTest);
                return true;
            }

            error = $"Não foi possível registrar o atalho {spec.Text}: já está em uso.";
            return false;
        }
        finally
        {
            window.Destroy();
        }
    }

    private void HandleMessage(ref Message m)
    {
        if (m.Msg != NativeMethods.WM_HOTKEY)
        {
            return;
        }

        var id = m.WParam.ToInt32();
        if (id == IdPrimary)
        {
            PrimaryPressed?.Invoke();
        }
        else if (id == IdEmergency)
        {
            EmergencyPressed?.Invoke();
        }
    }

    public void Dispose()
    {
        UnregisterAll();
        _window.Destroy();
    }

    private delegate void WndMessageHandler(ref Message m);

    private static void NoOpHandler(ref Message m)
    {
    }

    private sealed class HotkeyWindow : NativeWindow
    {
        private readonly WndMessageHandler _onMessage;

        public HotkeyWindow(WndMessageHandler onMessage)
        {
            _onMessage = onMessage;
            CreateHandle(new CreateParams
            {
                Caption = "VozBridge.Hotkeys",
                Parent = NativeMethods.HWND_MESSAGE,
            });
        }

        public void Destroy()
        {
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }

        protected override void WndProc(ref Message m)
        {
            _onMessage(ref m);
            base.WndProc(ref m);
        }
    }
}
