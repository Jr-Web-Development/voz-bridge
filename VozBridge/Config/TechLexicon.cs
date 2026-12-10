namespace VozBridge.Config;

/// <summary>
/// Correções para termos técnicos em inglês que o Parakeet "aportuguesa" na saída. Lista curta e
/// determinística, baseada em testes reais (benchmark Parakeet x Whisper em 2026-12-10):
/// kamit/camita->commit, Vebop/VBOP->webhook, Jithab->GitHub, diploid->deploy, etc.
/// Aplicada sempre na saída e também oferecida como regras editáveis em Correções.
/// </summary>
public static class TechLexicon
{
    public static IReadOnlyList<CorrectionRule> KnownMisrecognitions { get; } = new List<CorrectionRule>
    {
        new() { From = "kamit", To = "commit" },
        new() { From = "camita", To = "commit" },
        new() { From = "comit", To = "commit" },
        new() { From = "vebop", To = "webhook" },
        new() { From = "vebo", To = "webhook" },
        new() { From = "vebup", To = "webhook" },
        new() { From = "vbop", To = "webhook" },
        new() { From = "jithab", To = "GitHub" },
        new() { From = "gitabi", To = "GitHub" },
        new() { From = "brennt", To = "branch" },
        new() { From = "diploid", To = "deploy" },
        new() { From = "deploye", To = "deploy" },
        new() { From = "pula request", To = "pull request" },
        new() { From = "yaze budget", To = "EasyBudget" },
        new() { From = "yazybud", To = "EasyBudget" },
        new() { From = "paraket", To = "Parakeet" },
        new() { From = "herder", To = "Herdr" },
        new() { From = "erd", To = "Herdr" },
    };

    /// <summary>Aplica o pacote por cima das correções do usuário (uma passada cada).</summary>
    public static string Apply(string text) => TextNormalizer.Apply(text, KnownMisrecognitions);
}
