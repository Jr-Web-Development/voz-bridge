namespace VozBridge.Config;

public static class AppPaths
{
    public static string AppDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VozBridge");

    public static string LocalDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VozBridge");

    public static string LogsDir => Path.Combine(LocalDir, "logs");

    public static string ModelsDir => Path.Combine(LocalDir, "models");

    public static string SettingsFile => Path.Combine(AppDataDir, "settings.json");

    public static void EnsureAll()
    {
        Directory.CreateDirectory(AppDataDir);
        Directory.CreateDirectory(LocalDir);
        Directory.CreateDirectory(LogsDir);
    }
}

public sealed class SettingsStore
{
    public string FilePath { get; }

    public SettingsStore(string? filePath = null) =>
        FilePath = filePath ?? AppPaths.SettingsFile;

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                var defaults = CreateDefaults();
                Save(defaults);
                return defaults;
            }

            var json = File.ReadAllText(FilePath);
            var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, SettingsJson.Options);
            if (settings is null)
            {
                QuarantineBadFile();
                var defaults = CreateDefaults();
                Save(defaults);
                return defaults;
            }

            settings.Normalize();
            return settings;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or NotSupportedException)
        {
            Diagnostics.Log.Error("Falha ao ler settings.json", ex);
            QuarantineBadFile();
            var defaults = CreateDefaults();
            try
            {
                Save(defaults);
            }
            catch (Exception saveEx)
            {
                Diagnostics.Log.Error("Falha ao gravar settings padrão", saveEx);
            }

            return defaults;
        }
    }

    public void Save(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = System.Text.Json.JsonSerializer.Serialize(settings, SettingsJson.Options);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, json, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public static AppSettings CreateDefaults()
    {
        var settings = new AppSettings
        {
            Terms = new List<string>
            {
                "Herder", "OMP", "Whisper.cpp", "Codex", "OpenAI", "GitHub", "PowerShell",
                "terminal integrado", "API", "commit", "branch", "pull request", "Windows",
                "prompt", "modelo", "transcrição",
            },
            Corrections = new List<CorrectionRule>(),
        };

        foreach (var preset in ProviderPresets.All)
        {
            var cfg = preset.Defaults.Clone();
            if (preset.Id == "vosk")
            {
                cfg.ModelPath = ProviderPresets.DefaultVoskModelPath();
            }

            settings.Providers[preset.Id] = cfg;
        }

        settings.Normalize();
        return settings;
    }

    private void QuarantineBadFile()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return;
            }

            var stamp = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss");
            var target = Path.Combine(
                Path.GetDirectoryName(FilePath) ?? ".",
                $"settings.bad-{stamp}.json");
            File.Move(FilePath, target, overwrite: true);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Falha ao isolar settings.json corrompido", ex);
        }
    }
}
