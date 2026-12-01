using System.Text;

namespace VozBridge.Config;

public enum SttTransport
{
    XaiStreaming,
    OpenAiBatch,
    VoskLocal,
    SherpaLocal,
    WindowsSpeech,
}

public sealed record ProviderPreset(
    string Id,
    string DisplayName,
    SttTransport Transport,
    ProviderConfig Defaults);

public static class ProviderPresets
{
    public const string NvidiaBaseUrl = "https://2b940e91-a70e-4483-a958-d50408b96589.invocation.api.nvcf.nvidia.com";
    public const string VoskModelName = "vosk-model-small-pt-0.3";
    public const string VoskModelUrl = "https://alphacephei.com/vosk/models/vosk-model-small-pt-0.3.zip";

    public static IReadOnlyList<ProviderPreset> All { get; } = new List<ProviderPreset>
    {
        new(
            "xai",
            "xAI (streaming)",
            SttTransport.XaiStreaming,
            new ProviderConfig
            {
                BaseUrl = "wss://api.x.ai/v1/stt",
                Model = "grok-voice-transcribe-2.0",
                KeyEnv = "XAI_API_KEY",
                Language = "pt-BR",
                SendPrompt = false,
            }),
        new(
            "opencode",
            "OpenCode Zen",
            SttTransport.OpenAiBatch,
            new ProviderConfig
            {
                BaseUrl = "https://opencode.ai/inference/openai/v1",
                Model = "grok-voice-transcribe-2.0",
                KeyEnv = "OPENCODE_API_KEY",
                Language = "pt",
                SendPrompt = false,
            }),
        new(
            "openrouter",
            "OpenRouter",
            SttTransport.OpenAiBatch,
            new ProviderConfig
            {
                BaseUrl = "https://openrouter.ai/api/v1",
                Model = "x-ai/grok-stt-2.0",
                KeyEnv = "OPENROUTER_API_KEY",
                Language = "pt",
                SendPrompt = true,
            }),
        new(
            "nvidia",
            "NVIDIA NIM",
            SttTransport.OpenAiBatch,
            new ProviderConfig
            {
                BaseUrl = NvidiaBaseUrl,
                Model = "",
                KeyEnv = "NVIDIA_API_KEY",
                Language = "pt-PT",
                SendPrompt = false,
            }),
        new(
            "vosk",
            "Vosk local",
            SttTransport.VoskLocal,
            new ProviderConfig
            {
                BaseUrl = "",
                Model = "",
                KeyEnv = "",
                Language = "pt",
                SendPrompt = false,
                ModelPath = "",
            }),
        new(
            "groq",
            "Groq (whisper-large-v3-turbo)",
            SttTransport.OpenAiBatch,
            new ProviderConfig
            {
                BaseUrl = "https://api.groq.com/openai/v1",
                Model = "whisper-large-v3-turbo",
                KeyEnv = "GROQ_API_KEY",
                Language = "pt",
                SendPrompt = true,
            }),
        new(
            "windows",
            "Windows Speech (pt-BR, instantâneo)",
            SttTransport.WindowsSpeech,
            new ProviderConfig
            {
                BaseUrl = "",
                Model = "",
                KeyEnv = "",
                Language = "pt-BR",
                SendPrompt = false,
                ModelPath = "",
            }),
        new(
            "parakeet",
            "Parakeet local (NVIDIA, com pontuação)",
            SttTransport.SherpaLocal,
            new ProviderConfig
            {
                BaseUrl = "",
                Model = "",
                KeyEnv = "",
                Language = "pt",
                SendPrompt = false,
                ModelPath = "",
            }),
        new(
            "custom",
            "Personalizado (OpenAI-compatível)",
            SttTransport.OpenAiBatch,
            new ProviderConfig
            {
                BaseUrl = "http://127.0.0.1:8000/v1",
                Model = "",
                KeyEnv = "LOCAL_STT_API_KEY",
                Language = "pt",
                SendPrompt = true,
            }),
    };

    public static ProviderPreset? Get(string id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public static string DisplayName(string id) => Get(id)?.DisplayName ?? id;

    public static SttTransport TransportOf(string id) => Get(id)?.Transport ?? SttTransport.XaiStreaming;

    public static bool RequiresKey(string id) =>
        TransportOf(id) is not (SttTransport.VoskLocal or SttTransport.SherpaLocal
            or SttTransport.WindowsSpeech);

    public static string DefaultVoskModelPath() =>
        Path.Combine(AppPaths.ModelsDir, VoskModelName);

    public static string DefaultParakeetModelPath() =>
        Path.Combine(AppPaths.ModelsDir, "parakeet-tdt-0.6b-v3");
}

/// <summary>Normalização conservadora do texto final e do vocabulário.</summary>
public static class TextNormalizer
{
    public static (List<string> Terms, int Dropped) NormalizeTerms(IEnumerable<string>? terms)
    {
        var result = new List<string>();
        var dropped = 0;
        if (terms is null)
        {
            return (result, dropped);
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in terms)
        {
            var trimmed = raw?.Trim() ?? "";
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.Length > AppSettings.MaxTermLength || result.Count >= AppSettings.MaxTerms)
            {
                dropped++;
                continue;
            }

            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        return (result, dropped);
    }

    /// <summary>Aplica correções palavra inteira, case-insensitive, uma passada, "from" mais longo primeiro.</summary>
    public static string Apply(string text, IReadOnlyList<CorrectionRule>? corrections)
    {
        if (string.IsNullOrEmpty(text) || corrections is null || corrections.Count == 0)
        {
            return text;
        }

        var rules = corrections
            .Where(c => !string.IsNullOrWhiteSpace(c.From))
            .Select(c => (From: c.From.Trim(), To: c.To ?? ""))
            .OrderByDescending(c => c.From.Length)
            .ToList();

        if (rules.Count == 0)
        {
            return text;
        }

        var sb = new StringBuilder(text.Length + 16);
        var i = 0;
        while (i < text.Length)
        {
            var matched = false;
            if (IsBoundaryBefore(text, i))
            {
                foreach (var (from, to) in rules)
                {
                    if (i + from.Length > text.Length)
                    {
                        continue;
                    }

                    if (string.Compare(text, i, from, 0, from.Length, StringComparison.OrdinalIgnoreCase) != 0)
                    {
                        continue;
                    }

                    if (!IsBoundaryAfter(text, i + from.Length))
                    {
                        continue;
                    }

                    sb.Append(to);
                    i += from.Length;
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                sb.Append(text[i]);
                i++;
            }
        }

        return sb.ToString();
    }

    private static bool IsBoundaryBefore(string text, int index) =>
        index == 0 || !char.IsLetterOrDigit(text[index - 1]);

    private static bool IsBoundaryAfter(string text, int index) =>
        index >= text.Length || !char.IsLetterOrDigit(text[index]);

    /// <summary>Junta dois blocos, inserindo um espaço quando o resultado ficaria colado.</summary>
    public static string Join(string previous, string next)
    {
        if (string.IsNullOrEmpty(previous))
        {
            return next ?? "";
        }

        if (string.IsNullOrEmpty(next))
        {
            return previous;
        }

        return NeedsSeparator(previous, next) ? previous + " " + next : previous + next;
    }

    /// <summary>Fragmento a inserir depois de <paramref name="previous"/> respeitando a regra de junção.</summary>
    public static string WithSeparation(string next, string? previous)
    {
        if (string.IsNullOrEmpty(previous) || string.IsNullOrEmpty(next))
        {
            return next ?? "";
        }

        return NeedsSeparator(previous!, next) ? " " + next : next;
    }

    private static bool NeedsSeparator(string previous, string next)
    {
        var last = previous[^1];
        var first = next[0];
        if (char.IsWhiteSpace(last) || char.IsWhiteSpace(first))
        {
            return false;
        }

        return !IsPunctuation(first);
    }

    private static bool IsPunctuation(char c) =>
        c is '.' or ',' or ';' or ':' or '!' or '?' or ')' or ']' or '}' or '…' or '—' or '-';
}
