using System.Text;

namespace VozBridge.Diagnostics;

/// <summary>Log textual em %LOCALAPPDATA%\VozBridge\logs. Nunca registra transcrição, áudio ou chaves.</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _appLogPath;

    public static void Info(string message) => Append("INFO", message);

    public static void Error(string message, Exception? ex = null) =>
        Append("ERRO", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    public static string WriteTestLog(string mode, IEnumerable<string> lines)
    {
        try
        {
            Config.AppPaths.EnsureAll();
            var path = Path.Combine(Config.AppPaths.LogsDir, $"test-{Sanitize(mode)}.log");
            var sb = new StringBuilder();
            sb.AppendLine($"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] modo {mode}");
            foreach (var line in lines)
            {
                sb.AppendLine(line);
            }

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return path;
        }
        catch (Exception ex)
        {
            Append("ERRO", $"Falha ao gravar log de teste: {ex.Message}");
            return "";
        }
    }

    private static void Append(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                _appLogPath ??= BuildPath();
                var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] {level} {message}{Environment.NewLine}";
                File.AppendAllText(_appLogPath, line, new UTF8Encoding(false));
            }
        }
        catch
        {
            // Log nunca derruba o app (disco cheio, permissão, etc.).
        }
    }

    private static string BuildPath()
    {
        var dir = Config.AppPaths.LogsDir;
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"app-{DateTimeOffset.Now:yyyyMMdd}.log");
    }

    private static string Sanitize(string value)
    {
        var chars = value.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray();
        return chars.Length == 0 ? "test" : new string(chars);
    }
}
