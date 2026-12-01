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

    // These are deliberately independent: Series S changes the console/resolution
    // profile only. Upscaling and frame generation are separate runtime options.
    public string ConsoleProfile { get; set; } = "series-x";
    public string DlssMode { get; set; } = "quality";
    public bool FrameGeneration { get; set; }
    public string FrameGenerationType { get; set; } = "auto";
    public int FrameGenerationMultiplier { get; set; } = 2;

    // The F11 mod menu (play-foxhound.ps1 -Cheats). Off by default, for safety.
    public bool ModMenu { get; set; }

    // Kept for backwards-compatible loading of earlier launcher library files.
    public string MatportProfile { get; set; } = "1";

    public DateTime? LastPlayedUtc { get; set; }
    public int LaunchCount { get; set; }
}

public sealed class LauncherSettings
{
    public string Language { get; set; } = "pt-BR";
    public string MatportRepositoryPath { get; set; } = "";
    // Shaders before the game: auto (first start of a build), always, or never.
    public string PreloadMode { get; set; } = "auto";
    // Where the shaders and pipelines are kept (BRAVICE_CACHE_DIR); empty: %LOCALAPPDATA%\bravice\cache-nv9.
    // Kept apart from the port's folder, so another port (or version) can use those already made.
    public string PipelinesPath { get; set; } = "";
    // Which round of FPS defaults was already put over the options (0: none). Each round runs once and
    // only changes what still holds the old default, so what the user picked stays as they left it.
    public int FpsDefaults { get; set; }
    // When BRA VIce last wrote bravice-settings.txt: a change the F1 menu wrote there after it is the
    // player's newer choice, and is taken (the console, DLSS/FSR, frame generation and its type).
    public DateTime? MenuWrittenUtc { get; set; }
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
            var settings = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(FilePath)) ?? new LauncherSettings();
            foreach (var game in settings.Games.Where(g => g.IsMatport))
            {
                // Migrate the old mutually-exclusive profile selector without
                // losing the user's previous console/upscaling/frame-gen choice.
                switch (game.MatportProfile)
                {
                    case "2": game.DlssMode = "performance"; game.FrameGeneration = true; break;
                    case "3": game.ConsoleProfile = "series-s"; break;
                    case "0": game.FrameGeneration = false; break;
                    case "4":
                        game.ConsoleProfile = "series-s";
                        game.DlssMode = "quality";
                        game.FrameGeneration = true;
                        game.FrameGenerationType = "fsr";
                        break;
                }
                if (game.MatportProfile != "1") game.MatportProfile = "migrated";
            }
            return settings;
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
