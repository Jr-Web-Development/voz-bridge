namespace VozBridge.Stt;

/// <summary>Empacota PCM16 em WAV (header RIFF de 44 bytes) inteiramente em memória.</summary>
public static class WavEncoder
{
    public static byte[] ToWav(byte[] pcm, int sampleRate, int channels, int bitsPerSample)
    {
        var blockAlign = (short)(channels * bitsPerSample / 8);
        var byteRate = sampleRate * blockAlign;
        var dataSize = pcm.Length;

        var buffer = new byte[44 + dataSize];
        WriteAscii(buffer, 0, "RIFF");
        WriteInt32(buffer, 4, 36 + dataSize);
        WriteAscii(buffer, 8, "WAVE");
        WriteAscii(buffer, 12, "fmt ");
        WriteInt32(buffer, 16, 16);
        WriteInt16(buffer, 20, 1); // PCM
        WriteInt16(buffer, 22, (short)channels);
        WriteInt32(buffer, 24, sampleRate);
        WriteInt32(buffer, 28, byteRate);
        WriteInt16(buffer, 32, blockAlign);
        WriteInt16(buffer, 34, (short)bitsPerSample);
        WriteAscii(buffer, 36, "data");
        WriteInt32(buffer, 40, dataSize);
        Buffer.BlockCopy(pcm, 0, buffer, 44, dataSize);
        return buffer;
    }

    /// <summary>Silêncio PCM16 do tamanho pedido — usado nos testes de conexão.</summary>
    public static byte[] Silence(int milliseconds, int sampleRate = 16000, int channels = 1) =>
        new byte[milliseconds * sampleRate / 1000 * channels * 2];

    private static void WriteAscii(byte[] buffer, int offset, string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            buffer[offset + i] = (byte)value[i];
        }
    }

    private static void WriteInt32(byte[] buffer, int offset, int value)
    {
        BitConverter.TryWriteBytes(buffer.AsSpan(offset, 4), value);
    }

    private static void WriteInt16(byte[] buffer, int offset, short value)
    {
        BitConverter.TryWriteBytes(buffer.AsSpan(offset, 2), value);
    }
}
