using System.Text;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace VozBridge.Audio;

public sealed class MicrophoneUnavailableException : Exception
{
    public MicrophoneUnavailableException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// Captura PCM16 mono 16 kHz do microfone padrão e entrega frames em memória (nada vai para disco).
/// Usa MME (WinMM) como caminho principal e cai para WASAPI quando o MME não enumera dispositivo
/// (comum em sessão RDP / Windows Sandbox) ou falha ao abrir.
/// </summary>
public sealed class MicrophoneCapture : IDisposable
{
    public const int SampleRate = 16000;
    public const int BitsPerSample = 16;
    public const int Channels = 1;
    public const int BufferMilliseconds = 100;
    public const int BytesPerFrame = SampleRate * BufferMilliseconds / 1000 * (BitsPerSample / 8) * Channels;

    private IAudioInput? _input;
    private bool _started;

    public event Action<byte[]>? OnPcm16;

    public bool IsRecording => _started;

    /// <summary>Backend efetivamente usado ("MME (WinMM)" ou "WASAPI").</summary>
    public string Source => _input?.Description ?? "(nenhum)";

    public void Start()
    {
        if (_started)
        {
            return;
        }

        Exception? mmeError = null;
        var mmeDevices = 0;
        try
        {
            mmeDevices = WaveInEvent.DeviceCount;
        }
        catch (Exception ex)
        {
            mmeError = ex;
        }

        if (mmeDevices > 0)
        {
            try
            {
                var mme = new MmeInput(OnFrame);
                mme.Start();
                _input = mme;
                _started = true;
                Diagnostics.Log.Info($"Microfone via MME ({mmeDevices} dispositivo(s)).");
                return;
            }
            catch (Exception ex)
            {
                mmeError = ex;
                Diagnostics.Log.Error("Falha ao abrir microfone via MME; tentando WASAPI", ex);
            }
        }
        else
        {
            mmeError ??= new InvalidOperationException("WaveInEvent.DeviceCount = 0 (MME não enumerou entrada)");
        }

        try
        {
            var wasapi = new WasapiInput(OnFrame);
            wasapi.Start();
            _input = wasapi;
            _started = true;
            Diagnostics.Log.Info($"Microfone via WASAPI ({wasapi.DeviceName}).");
        }
        catch (Exception wasapiError)
        {
            throw new MicrophoneUnavailableException(
                $"Não foi possível abrir o microfone. MME: {mmeError?.Message ?? "indisponível"}. " +
                $"WASAPI: {wasapiError.Message}",
                wasapiError);
        }
    }

    private void OnFrame(byte[] frame)
    {
        if (frame.Length > 0)
        {
            OnPcm16?.Invoke(frame);
        }
    }

    public void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        var input = _input;
        _input = null;
        input?.Dispose();
    }

    public void Dispose() => Stop();

    /// <summary>Inventário de dispositivos de entrada (diagnóstico de --test-mic).</summary>
    public static string DescribeDevices()
    {
        var sb = new StringBuilder();
        int mme;
        try
        {
            mme = WaveInEvent.DeviceCount;
        }
        catch (Exception ex)
        {
            mme = 0;
            sb.Append($"MME (WinMM): erro {ex.GetType().Name}");
        }

        if (mme >= 0 && sb.Length == 0)
        {
            sb.Append($"MME (WinMM): {mme} dispositivo(s)");
            for (var i = 0; i < mme; i++)
            {
                try
                {
                    var caps = WaveInEvent.GetCapabilities(i);
                    sb.Append($"; [{i}] {caps.ProductName}");
                }
                catch (Exception ex)
                {
                    sb.Append($"; [{i}] erro {ex.GetType().Name}");
                }
            }
        }

        sb.Append(" | WASAPI: ");
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
            sb.Append($"{devices.Count} dispositivo(s)");
            foreach (var device in devices)
            {
                sb.Append($"; {device.FriendlyName}");
            }
        }
        catch (Exception ex)
        {
            sb.Append($"indisponível ({ex.GetType().Name}: {ex.Message})");
        }

        return sb.ToString();
    }

    private interface IAudioInput : IDisposable
    {
        string Description { get; }
        void Start();
    }

    private sealed class MmeInput : IAudioInput
    {
        private readonly WaveInEvent _waveIn;

        public MmeInput(Action<byte[]> onFrame)
        {
            _waveIn = new WaveInEvent
            {
                WaveFormat = new WaveFormat(SampleRate, BitsPerSample, Channels),
                BufferMilliseconds = BufferMilliseconds,
                NumberOfBuffers = 4,
                DeviceNumber = -1,
            };

            _waveIn.DataAvailable += (_, e) => onFrame(CopyFrame(e));
            _waveIn.RecordingStopped += (_, e) =>
            {
                if (e.Exception is not null)
                {
                    Diagnostics.Log.Error("Captura MME interrompida", e.Exception);
                }
            };
        }

        public string Description => "MME (WinMM)";

        public void Start() => _waveIn.StartRecording();

        public void Dispose()
        {
            try
            {
                _waveIn.StopRecording();
            }
            catch (Exception ex)
            {
                Diagnostics.Log.Error("Falha ao parar captura MME", ex);
            }

            _waveIn.Dispose();
        }
    }

    private sealed class WasapiInput : IAudioInput
    {
        private readonly WasapiCapture _capture;
        private readonly string _deviceName;

        public WasapiInput(Action<byte[]> onFrame)
        {
            using var enumerator = new MMDeviceEnumerator();
            var device = enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console)
                ? enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console)
                : enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
            _deviceName = device.FriendlyName;
            _capture = new WasapiCapture(device)
            {
                WaveFormat = new WaveFormat(SampleRate, BitsPerSample, Channels),
            };

            _capture.DataAvailable += (_, e) => onFrame(CopyFrame(e));
            _capture.RecordingStopped += (_, e) =>
            {
                if (e.Exception is not null)
                {
                    Diagnostics.Log.Error("Captura WASAPI interrompida", e.Exception);
                }
            };
        }

        public string Description => "WASAPI";

        public string DeviceName => _deviceName;

        public void Start() => _capture.StartRecording();

        public void Dispose()
        {
            try
            {
                _capture.StopRecording();
            }
            catch (Exception ex)
            {
                Diagnostics.Log.Error("Falha ao parar captura WASAPI", ex);
            }

            _capture.Dispose();
        }
    }

    /// <summary>O buffer da NAudio é reutilizado: copiar exatamente BytesRecorded.</summary>
    private static byte[] CopyFrame(WaveInEventArgs e)
    {
        var frame = new byte[e.BytesRecorded];
        Buffer.BlockCopy(e.Buffer, 0, frame, 0, e.BytesRecorded);
        return frame;
    }
}
