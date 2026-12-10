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
        new() { From = "herder", To = "herdr" },
        new() { From = "herder app", To = "herdr" },
    };

    /// <summary>
    /// Aplica o pacote, exceto as regras cujo "de" o usuário já definiu em Correções — a escolha
    /// dele tem precedência (nada de sobrescrever em silêncio).
    /// </summary>
    public static string Apply(string text, IReadOnlyList<CorrectionRule>? userCorrections = null)
    {
        if (userCorrections is null || userCorrections.Count == 0)
        {
            return TextNormalizer.Apply(text, KnownMisrecognitions);
        }

        var doUsuario = new HashSet<string>(
            userCorrections.Select(c => c.From.Trim()).Where(f => f.Length > 0),
            StringComparer.OrdinalIgnoreCase);

        var regras = KnownMisrecognitions.Where(r => !doUsuario.Contains(r.From)).ToList();
        return TextNormalizer.Apply(text, regras);
    }
}
