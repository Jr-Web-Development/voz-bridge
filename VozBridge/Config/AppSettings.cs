using System.Text.Json;
using System.Text.Json.Serialization;

namespace VozBridge.Config;

/// <summary>Configuração de um provedor de transcrição.</summary>
public sealed class ProviderConfig
{
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";
    public string KeyEnv { get; set; } = "";
    public string Language { get; set; } = "pt";
    public bool SendPrompt { get; set; }
    public string ModelPath { get; set; } = "";

    public ProviderConfig Clone() => new()
    {
        BaseUrl = BaseUrl,
        Model = Model,
        KeyEnv = KeyEnv,
        Language = Language,
        SendPrompt = SendPrompt,
        ModelPath = ModelPath,
    };
}

public sealed class CorrectionRule
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";

    public CorrectionRule Clone() => new() { From = From, To = To };
}

public sealed class AppSettings
{
    public const int MaxTerms = 100;
    public const int MaxTermLength = 50;
    public const int MinEndpointingMs = 250;
    public const int MaxEndpointingMs = 1500;
    public const int MinSpeechThreshold = 100;
    public const float MinVadThreshold = 0.05f;
    public const float MaxVadThreshold = 0.95f;
    public const int MaxSpeechThreshold = 2000;
    public const string EmergencyHotkey = "Ctrl+Shift+F9";

    public string ProviderId { get; set; } = "parakeet";
    public string PrimaryHotkey { get; set; } = "F9";
    public string PasteChord { get; set; } = "Ctrl+V";
    public int EndpointingMs { get; set; } = 300;
    public int SpeechThreshold { get; set; } = 350;

    /// <summary>Segmentação por Silero VAD (melhor que RMS em ruído e habilita endpointing curto).</summary>
    public bool UseSileroVad { get; set; } = true;

    public float VadThreshold { get; set; } = 0.3f;

    /// <summary>
    /// Palavras que o reconhecedor devolveu fora do dicionário pt-BR e o usuário ainda não tratou,
    /// com a contagem de ocorrências. Alimenta a lista "Palavras para revisar" em Vocabulário.
    /// </summary>
    public Dictionary<string, int> PendingWords { get; set; } = new();

    /// <summary>Assistente de primeira execução já foi mostrado (não repetir a cada abertura).</summary>
    public bool FirstRunShown { get; set; }

    /// <summary>Aplica sugestões de grafia automaticamente (só erros de 1 letra, ≥5 letras).</summary>
    public bool AutoApplySuggestions { get; set; }

    /// <summary>
    /// Pacote técnico embutido (kamit→commit, Vebop→webhook…). Ligado = aplica sem regras na grade;
    /// o usuário desliga ao copiar as regras para Correções, onde elas ficam editáveis.
    /// </summary>
    public bool EnableTechPack { get; set; } = true;

    /// <summary>
    /// Janela fixa: todo o texto vai para a janela onde o ditado foi ativado (F9), sem trocar de
    /// alvo nem pausar o microfone ao mudar de janela. Ligado por padrão — trocar de alvo por frase
    /// deixava a captura instável.
    /// </summary>
    public bool FixedTargetWindow { get; set; } = true;

    /// <summary>Marcado quando <see cref="Normalize"/> alterou dados (migração) e vale regravar.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeedsSave { get; set; }
    public List<string> Terms { get; set; } = new();
    public List<CorrectionRule> Corrections { get; set; } = new();
    public Dictionary<string, ProviderConfig> Providers { get; set; } = new();

    public ProviderConfig ProviderOrDefault(string id)
    {
        if (Providers.TryGetValue(id, out var cfg))
        {
            return cfg;
        }

        var preset = ProviderPresets.Get(id);
        var created = preset?.Defaults.Clone() ?? ProviderPresets.Get("xai")!.Defaults.Clone();
        Providers[id] = created;
        return created;
    }

    public AppSettings Clone() => new()
    {
        ProviderId = ProviderId,
        PrimaryHotkey = PrimaryHotkey,
        PasteChord = PasteChord,
        EndpointingMs = EndpointingMs,
        SpeechThreshold = SpeechThreshold,
        UseSileroVad = UseSileroVad,
        VadThreshold = VadThreshold,
        FirstRunShown = FirstRunShown,
        PendingWords = new Dictionary<string, int>(PendingWords),
        AutoApplySuggestions = AutoApplySuggestions,
        EnableTechPack = EnableTechPack,
        FixedTargetWindow = FixedTargetWindow,
        Terms = Terms.ToList(),
        Corrections = Corrections.Select(c => c.Clone()).ToList(),
        Providers = Providers.ToDictionary(kv => kv.Key, kv => kv.Value.Clone()),
    };

    /// <summary>Garante faixas válidas e presets ausentes, preservando o que o usuário já configurou.</summary>
    public void Normalize()
    {
        PrimaryHotkey = string.IsNullOrWhiteSpace(PrimaryHotkey) ? "F9" : PrimaryHotkey.Trim();
        PasteChord = PasteChord == "Ctrl+Shift+V" ? "Ctrl+Shift+V" : "Ctrl+V";
        EndpointingMs = Math.Clamp(EndpointingMs, MinEndpointingMs, MaxEndpointingMs);
        SpeechThreshold = Math.Clamp(SpeechThreshold, MinSpeechThreshold, MaxSpeechThreshold);
        VadThreshold = Math.Clamp(VadThreshold, MinVadThreshold, MaxVadThreshold);
        ProviderId = string.IsNullOrWhiteSpace(ProviderId) ? "parakeet" : ProviderId.Trim();
        if (ProviderPresets.Get(ProviderId) is null)
        {
            // Presets removidos (xai streaming / Vosk) migram para o padrão local.
            ProviderId = "parakeet";
        }

        Terms = TextNormalizer.NormalizeTerms(Terms).Terms;

        Corrections = Corrections
            .Where(c => !string.IsNullOrWhiteSpace(c.From))
            .Select(c => new CorrectionRule { From = c.From.Trim(), To = c.To?.Trim() ?? "" })
            .ToList();

        // Nome correto da ferramenta é minúsculo: regras antigas do usuário que apontavam para
        // "Herdr" (grafia errada) passam a apontar para "herdr".
        if (Corrections is { Count: > 0 })
        {
            foreach (var regra in Corrections)
            {
                if (regra.To.Trim().Equals("Herdr", StringComparison.OrdinalIgnoreCase))
                {
                    regra.To = "herdr";
                    NeedsSave = true;
                }
            }
        }

        // Vocabulário antigo trazia "Herder" (grafia errada do app); o nome correto é "herdr".
        if (Terms is { Count: > 0 })
        {
            var normalizados = new List<string>(Terms.Count);
            foreach (var termo in Terms)
            {
                var limpo = (termo ?? "").Trim();
                if (limpo.Length == 0)
                {
                    continue;
                }

                if (limpo.Equals("Herder", StringComparison.OrdinalIgnoreCase) ||
                    limpo.Equals("Herdr", StringComparison.OrdinalIgnoreCase))
                {
                    limpo = "herdr";
                    NeedsSave = true;
                }

                if (!normalizados.Contains(limpo, StringComparer.OrdinalIgnoreCase))
                {
                    normalizados.Add(limpo);
                }
            }

            Terms = normalizados;
        }

        PendingWords ??= new Dictionary<string, int>();
        // Comparação sem caixa: "you" e "You" eram gravados como entradas paralelas.
        var pendentes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in PendingWords
                     .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && kv.Key.Length <= 60 && kv.Value > 0)
                     .OrderByDescending(kv => kv.Value))
        {
            var chave = kv.Key.Trim();
            pendentes[chave] = pendentes.TryGetValue(chave, out var soma) ? Math.Max(soma, kv.Value) : kv.Value;
        }

        PendingWords = pendentes
            .OrderByDescending(kv => kv.Value)
            .Take(200)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        Providers ??= new Dictionary<string, ProviderConfig>();
        // Presets removidos (xai streaming, Vosk) não ficam no arquivo.
        foreach (var chave in Providers.Keys.Where(k => ProviderPresets.Get(k) is null).ToList())
        {
            Providers.Remove(chave);
        }
        foreach (var preset in ProviderPresets.All)
        {
            if (!Providers.ContainsKey(preset.Id))
            {
                Providers[preset.Id] = preset.Defaults.Clone();
            }
        }

        foreach (var (id, cfg) in Providers.ToList())
        {
            if (cfg is null)
            {
                Providers[id] = ProviderPresets.Get(id)?.Defaults.Clone() ?? new ProviderConfig();
                continue;
            }

            cfg.BaseUrl = cfg.BaseUrl?.Trim() ?? "";
            cfg.Model = cfg.Model?.Trim() ?? "";
            cfg.KeyEnv = cfg.KeyEnv?.Trim() ?? "";
            cfg.Language = cfg.Language?.Trim() ?? "";
            cfg.ModelPath = cfg.ModelPath?.Trim() ?? "";
        }

        if (!Providers.ContainsKey(ProviderId))
        {
            ProviderId = "parakeet";
        }
    }
}

/// <summary>Regras de nome de variável de ambiente usada para a chave (nunca o valor).</summary>
public static class KeyEnvRules
{
    private static readonly System.Text.RegularExpressions.Regex NamePattern = new(
        "^[A-Z][A-Z0-9_]{2,63}$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Aceita apenas NOME de variável (UPPER_SNAKE). Valores de chave costumam ser minúsculos,
    /// longos e com prefixos como "sk_"/"oc_" — são recusados para não gravar segredo em disco.
    /// </summary>
    public static bool IsValidName(string? value) =>
        !string.IsNullOrWhiteSpace(value) && NamePattern.IsMatch(value.Trim());
}

public sealed class SettingsJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };
}
