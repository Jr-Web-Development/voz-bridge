using System.Text;
using VozBridge.Config;

namespace VozBridge.Stt;

/// <summary>
/// Multipart/form-data escrito à mão: o parser de alguns provedores (OpenRouter) rejeita
/// parâmetros sem aspas, que é exatamente o que <see cref="System.Net.Http.MultipartFormDataContent"/>
/// gera (<c>name=model</c> / <c>filename=audio.wav</c>). Aqui os parâmetros vão sempre entre aspas
/// e o <c>Content-Disposition</c> vem antes do <c>Content-Type</c>, como no curl.
/// </summary>
internal static class MultipartWriter
{
    public static (byte[] Body, string ContentType) Build(
        ProviderConfig config,
        byte[] wav,
        string prompt,
        string fileName = "audio.wav")
    {
        var boundary = "vozbridge-" + Guid.NewGuid().ToString("N");
        using var ms = new MemoryStream(wav.Length + 512);

        void Write(string value) => ms.Write(Encoding.UTF8.GetBytes(value));

        void TextPart(string name, string value)
        {
            Write($"--{boundary}\r\n");
            Write($"Content-Disposition: form-data; name=\"{name}\"\r\n");
            Write("\r\n");
            Write(value);
            Write("\r\n");
        }

        if (!string.IsNullOrWhiteSpace(config.Model))
        {
            TextPart("model", config.Model);
        }

        if (!string.IsNullOrWhiteSpace(config.Language))
        {
            TextPart("language", config.Language);
        }

        if (!string.IsNullOrWhiteSpace(prompt))
        {
            TextPart("prompt", prompt);
        }

        Write($"--{boundary}\r\n");
        Write($"Content-Disposition: form-data; name=\"file\"; filename=\"{fileName}\"\r\n");
        Write("Content-Type: audio/wav\r\n");
        Write("\r\n");
        ms.Write(wav);
        Write("\r\n");
        Write($"--{boundary}--\r\n");

        return (ms.ToArray(), $"multipart/form-data; boundary={boundary}");
    }
}
