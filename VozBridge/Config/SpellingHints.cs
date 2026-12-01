namespace VozBridge.Config;

/// <summary>
/// Detector de palavras fora do português: compara o texto final com uma lista de palavras pt-BR e
/// registra no log os termos suspeitos, para o usuário cadastrar em Correções. Não corrige nada —
/// só aponta (o modelo local não aprende e o vocabulário não tem efeito nele).
/// </summary>
public static class SpellingHints
{
    private static readonly object Gate = new();
    private static HashSet<string>? _words;
    private static string? _loadedPath;
    private static bool _loadFailed;

    /// <summary>Termos técnicos que aparecem no uso diário e não estão no dicionário pt-BR.</summary>
    private static readonly HashSet<string> TechAllowList = new(StringComparer.OrdinalIgnoreCase)
    {
        "herdr", "herder", "easybudget", "vozbridge", "omp", "whisper", "whispercpp", "codex", "openai",
        "github", "powershell", "api", "apis", "json", "http", "https", "url", "urls", "webhook", "webhooks",
        "commit", "commits", "branch", "branches", "merge", "pull", "request", "requests", "push", "deploy",
        "prompt", "prompts", "token", "tokens", "backend", "frontend", "log", "logs", "bug", "bugs", "build",
        "docker", "linux", "windows", "wsl", "vosk", "parakeet", "sherpa", "onnx", "runtime", "dataset",
        "claude", "gpt", "llm", "stt", "tts", "asr", "nvidia", "openrouter", "opencode", "sandbox", "clipboard",
        "layout", "cache", "script", "scripts", "plugin", "plugins", "app", "apps", "site", "link", "links",
        "email", "login", "logout", "dashboard", "setup", "backup", "download", "upload", "test", "tests",
        // termos técnicos que aparecem quebrados em duas palavras ou em inglês no meio da fala
        "cut", "over", "cutover", "rollback", "staging", "prod", "deadline", "sprint", "feature", "release",
        "review", "version", "hotfix", "backlog", "board", "kanban", "ok", "okay", "app", "online", "offline",
        "harness", "harnesses", "todo",
    };

    /// <summary>Português informal/falado: válido, só não está na lista formal.</summary>
    private static readonly HashSet<string> InformalPortuguese = new(StringComparer.OrdinalIgnoreCase)
    {
        "tava", "tavam", "tá", "tô", "tamo", "né", "néh", "pra", "pro", "pras", "pros", "cê", "vc", "vcs",
        "tbm", "tb", "pq", "porque", "q", "oq", "beleza", "blz", "aí", "aqui", "tipo", "coisa", "coisas",
        "cara", "gente", "bora", "vamo", "vou", "tô", "tava", "dá", "dó", "pô", "ih", "ah", "eh", "hmm",
        "não", "sim", "tudo", "nada", "muito", "pouco", "depois", "antes", "agora", "hoje", "amanhã", "ontem",
        "fiz", "feito", "fazendo", "falar", "falando", "falei", "olha", "olhei", "viu", "sabe", "sei",
    };

    public static string DefaultWordsPath =>
        Path.Combine(AppPaths.ModelsDir, "spelling", "pt_br_palavras.txt");

    /// <summary>Carrega a lista (uma vez) e devolve true se estiver disponível.</summary>
    public static bool TryLoad(out string? error, string? path = null)
    {
        error = null;
        var target = path ?? DefaultWordsPath;

        lock (Gate)
        {
            if (_words is not null && string.Equals(_loadedPath, target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (_loadFailed && string.Equals(_loadedPath, target, StringComparison.OrdinalIgnoreCase))
            {
                error = $"lista de palavras não carregada: {target}";
                return false;
            }

            if (!File.Exists(target))
            {
                _loadFailed = true;
                _loadedPath = target;
                error = $"lista de palavras pt-BR ausente: {target}";
                return false;
            }

            try
            {
                var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in File.ReadLines(target))
                {
                    var w = line.Trim();
                    if (w.Length > 0 && !w.StartsWith('#'))
                    {
                        words.Add(w);
                    }
                }

                _words = words;
                _loadedPath = target;
                _loadFailed = false;
                Diagnostics.Log.Info($"Lista pt-BR carregada: {words.Count} palavras ({target}).");
                return true;
            }
            catch (Exception ex)
            {
                _loadFailed = true;
                _loadedPath = target;
                error = $"falha ao ler {target}: {ex.Message}";
                Diagnostics.Log.Error("Falha ao carregar lista pt-BR", ex);
                return false;
            }
        }
    }

    /// <summary>
    /// Tolera flexões comuns que a lista de palavras não traz (plural, feminino, -mente), para não
    /// poluir o log com falso positivo: "automatizados" → "automatizado".
    /// </summary>
    private static bool IsInflection(HashSet<string> words, string w)
    {
        if (w.Length > 4 && w.EndsWith("mente", StringComparison.OrdinalIgnoreCase))
        {
            var radical = w[..^5];
            if (words.Contains(radical) || words.Contains(radical + "e") || words.Contains(radical + "a"))
            {
                return true;
            }
        }

        var candidatos = new List<string>();
        if (w.EndsWith("ões", StringComparison.OrdinalIgnoreCase) && w.Length > 4)
        {
            candidatos.Add(w[..^3] + "ão");
        }

        if (w.EndsWith("ães", StringComparison.OrdinalIgnoreCase) && w.Length > 4)
        {
            candidatos.Add(w[..^3] + "ão");
        }

        if (w.EndsWith("s", StringComparison.OrdinalIgnoreCase) && w.Length > 3)
        {
            candidatos.Add(w[..^1]);
        }

        if (w.EndsWith("es", StringComparison.OrdinalIgnoreCase) && w.Length > 4)
        {
            candidatos.Add(w[..^2]);
        }

        if (w.EndsWith("a", StringComparison.OrdinalIgnoreCase) && w.Length > 3)
        {
            candidatos.Add(w[..^1] + "o");
        }

        return candidatos.Any(c => words.Contains(c));
    }

    /// <summary>
    /// Sugere a palavra mais próxima do dicionário (distância de edição pequena). Serve para o
    /// caso "Tudu" → "tudo": o usuário só confirma, em vez de digitar a correção à mão.
    /// Termos inventados (nomes, jargão) normalmente não têm sugestão — e isso é esperado.
    /// </summary>
    public static string? SuggestClosest(string word, string? path = null)
    {
        if (word.Length < 3 || !TryLoad(out _, path))
        {
            return null;
        }

        var words = _words!;
        // Palavras com 3 letras ou menos não têm sugestão confiável ("Erd" -> "era").
        if (word.Length < 4)
        {
            return null;
        }

        // Sempre 1 edição: com 2 o palpite vira ruído (ex.: "temporagem" -> "temperarem").
        const int limit = 1;
        var first = char.ToLowerInvariant(word[0]);
        string? best = null;
        var bestDistance = int.MaxValue;

        foreach (var candidate in words)
        {
            if (candidate.Length == 0 || char.ToLowerInvariant(candidate[0]) != first)
            {
                continue;
            }

            if (Math.Abs(candidate.Length - word.Length) > limit)
            {
                continue;
            }

            var distance = BoundedLevenshtein(word, candidate, limit);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
                if (bestDistance == 0)
                {
                    break;
                }
            }
        }

        return bestDistance <= limit ? best : null;
    }

    private static int BoundedLevenshtein(string a, string b, int limit)
    {
        var n = a.Length;
        var m = b.Length;
        if (Math.Abs(n - m) > limit)
        {
            return limit + 1;
        }

        var previous = new int[m + 1];
        var current = new int[m + 1];
        for (var j = 0; j <= m; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= n; i++)
        {
            current[0] = i;
            var rowMin = current[0];
            for (var j = 1; j <= m; j++)
            {
                var cost = char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                current[j] = Math.Min(
                    Math.Min(previous[j] + 1, current[j - 1] + 1),
                    previous[j - 1] + cost);
                rowMin = Math.Min(rowMin, current[j]);
            }

            if (rowMin > limit)
            {
                return limit + 1;
            }

            (previous, current) = (current, previous);
        }

        return previous[m];
    }

    /// <summary>Palavras do texto que não estão na lista nem nos termos conhecidos.</summary>
    public static IReadOnlyList<string> UnknownWords(
        string text,
        IEnumerable<string>? allowed = null,
        string? path = null)
    {
        if (!TryLoad(out _, path) || string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<string>();
        }

        var known = new HashSet<string>(TechAllowList, StringComparer.OrdinalIgnoreCase);
        known.UnionWith(InformalPortuguese);
        if (allowed is not null)
        {
            foreach (var a in allowed)
            {
                if (!string.IsNullOrWhiteSpace(a))
                {
                    known.Add(a.Trim());
                }
            }
        }

        var words = _words!;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (var raw in text.Split(
                     new[] { ' ', '\t', '\n', '\r', ',', '.', ';', ':', '!', '?', '"', '\'', '(', ')', '[', ']', '{', '}', '…', '—', '-', '/' },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            var w = raw.Trim();
            if (w.Length < 3 || w.Any(char.IsDigit))
            {
                continue;
            }

            // siglas curtas em maiúsculas (API, URL) não são erro
            if (w.Length <= 5 && w.All(c => !char.IsLetter(c) || char.IsUpper(c)))
            {
                continue;
            }

            if (known.Contains(w) || words.Contains(w) || IsInflection(words, w))
            {
                continue;
            }

            if (seen.Add(w))
            {
                result.Add(w);
            }
        }

        return result;
    }
}
