using System.Text.Json;

namespace MatportLauncher;

public sealed class GameEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string CoverPath { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public bool Favorite { get; set; }
    public bool IsMatport { get; set; }
    public string MatportProfile { get; set; } = "1";
    public DateTime? LastPlayedUtc { get; set; }
    public int LaunchCount { get; set; }
}

public sealed class LauncherSettings
{
    public string Language { get; set; } = "pt-BR";
    public string MatportRepositoryPath { get; set; } = "";
    public List<GameEntry> Games { get; set; } = [];
}

internal static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MatportVI");
    private static string FilePath => Path.Combine(Folder, "library.json");

    public static LauncherSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new LauncherSettings();
            return JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(FilePath)) ?? new LauncherSettings();
        }
        catch { return new LauncherSettings(); }
    }

    public static void Save(LauncherSettings settings)
    {
        Directory.CreateDirectory(Folder);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, FilePath, true);
    }
}
