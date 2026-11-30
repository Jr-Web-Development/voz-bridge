using NAudio.Wave;

namespace VozBridge.Audio;

public sealed class MicrophoneUnavailableException : Exception
{
    public MicrophoneUnavailableException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>Captura PCM16 mono 16 kHz do microfone padrão e entrega frames em memória (nada vai para disco).</summary>
public sealed class MicrophoneCapture : IDisposable
{
    public const int SampleRate = 16000;
    public const int BitsPerSample = 16;
    public const int Channels = 1;
    public const int BufferMilliseconds = 100;
    public const int BytesPerFrame = SampleRate * BufferMilliseconds / 1000 * (BitsPerSample / 8) * Channels;

    private WaveInEvent? _waveIn;
    private bool _started;

    public event Action<byte[]>? OnPcm16;

    public bool IsRecording => _started;

    public void Start()
    {
        if (_started)
        {
            return;
        }

        var waveIn = new WaveInEvent
        {
            WaveFormat = new WaveFormat(SampleRate, BitsPerSample, Channels),
            BufferMilliseconds = BufferMilliseconds,
            NumberOfBuffers = 3,
            DeviceNumber = -1,
        };

        waveIn.DataAvailable += OnDataAvailable;
        waveIn.RecordingStopped += OnRecordingStopped;

        try
        {
            waveIn.StartRecording();
        }
        catch (Exception ex)
        {
            waveIn.DataAvailable -= OnDataAvailable;
            waveIn.RecordingStopped -= OnRecordingStopped;
            waveIn.Dispose();
            throw new MicrophoneUnavailableException(
                $"Não foi possível abrir o microfone: {ex.Message}",
                ex);
        }

        _waveIn = waveIn;
        _started = true;
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0)
        {
            return;
        }

        // O buffer da NAudio é reutilizado: copiar exatamente BytesRecorded.
        var frame = new byte[e.BytesRecorded];
        Buffer.BlockCopy(e.Buffer, 0, frame, 0, e.BytesRecorded);
        OnPcm16?.Invoke(frame);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null)
        {
            Diagnostics.Log.Error("Captura de microfone interrompida", e.Exception);
        }
    }

    public void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        var waveIn = _waveIn;
        _waveIn = null;
        if (waveIn is null)
        {
            return;
        }

        try
        {
            waveIn.StopRecording();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao parar captura", ex);
        }

        waveIn.DataAvailable -= OnDataAvailable;
        waveIn.RecordingStopped -= OnRecordingStopped;
        waveIn.Dispose();
    }

    public void Dispose() => Stop();
}
