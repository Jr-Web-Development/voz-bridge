namespace VozBridge.Config;

/// <summary>
/// Palavras que nunca devem ser tratadas como erro de digitação: entram e saem das Correções, os
/// termos do vocabulário e tudo que o pacote técnico produz (senão "branch" — saída do pacote —
/// ficaria a uma letra de "branco" e a sugestão automática o reescreveria).
/// </summary>
public static class AllowedVocabulary
{
    public static IEnumerable<string> For(AppSettings settings)
    {
        var palavras = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "VozBridge" };

        void Adicionar(string? valor)
        {
            foreach (var parte in (valor ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var limpa = parte.Trim('.', ',', ';', ':', '!', '?', '"', '\'', '(', ')');
                if (limpa.Length >= 2)
                {
                    palavras.Add(limpa);
                }
            }
        }

        foreach (var termo in settings.Terms)
        {
            Adicionar(termo);
        }

        foreach (var regra in settings.Corrections)
        {
            Adicionar(regra.From);
            Adicionar(regra.To);
        }

        foreach (var regra in TechLexicon.KnownMisrecognitions)
        {
            Adicionar(regra.From);
            Adicionar(regra.To);
        }

        return palavras;
    }
}
