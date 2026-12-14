namespace MatportLauncher;

/// <summary>
/// The runtime was called VIctory before it was BRAVIce (2026-12-01). What an earlier version left on the
/// player's PC keeps working: %LOCALAPPDATA%\victory (translated shaders, pipeline library, SSD cache, the
/// game's saves, logs) moves to %LOCALAPPDATA%\bravice, victory-settings.txt in the port folder becomes
/// bravice-settings.txt, and a port folder that still holds victory.exe is found. The play script and
/// bravice.exe do the same for what starts them another way.
/// </summary>
internal static class Compat
{
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>At start: the old data folder into the new one.</summary>
    public static void AdoptOldNames()
    {
        try { MoveInto(Path.Combine(Local, "victory"), Path.Combine(Local, "bravice")); } catch (Exception) { }
    }

    /// <summary>Moves <paramref name="old"/> to <paramref name="new"/>: whole if that is not there, else each
    /// entry it does not hold (folders merged the same way). What cannot be moved stays.</summary>
    public static void MoveInto(string old, string @new)
    {
        if (!Directory.Exists(old)) return;
        // Renames only (instant on one drive), never a copy; what cannot be renamed stays where it is.
        if (!Directory.Exists(@new) && !File.Exists(@new))
        {
            try { Directory.Move(old, @new); return; } catch (Exception) { }
            try { Directory.CreateDirectory(@new); } catch (Exception) { return; }
        }
        foreach (var entry in new DirectoryInfo(old).EnumerateFileSystemInfos())
        {
            string to = Path.Combine(@new, entry.Name);
            try
            {
                if (entry is DirectoryInfo dir)
                {
                    if (!Directory.Exists(to) && !File.Exists(to)) dir.MoveTo(to);
                    else if (Directory.Exists(to)) MoveInto(dir.FullName, to);
                }
                else if (!File.Exists(to) && !Directory.Exists(to)) ((FileInfo)entry).MoveTo(to);
            }
            catch (Exception) { }
        }
        try { Directory.Delete(old); } catch (Exception) { }
    }

    /// <summary>The F1 menu's file in a port folder; an old victory-settings.txt becomes it (BRAVICE_ keys).</summary>
    public static string SettingsIn(string root)
    {
        string now = Path.Combine(root, "bravice-settings.txt"), old = Path.Combine(root, "victory-settings.txt");
        try
        {
            if (File.Exists(old) && !File.Exists(now))
            {
                var lines = File.ReadAllLines(old).Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"^(\s*)VICTORY_", "$1BRAVICE_"));
                File.WriteAllLines(now, lines, new System.Text.UTF8Encoding(false));
                File.Delete(old);
            }
        }
        catch (Exception) { }
        return now;
    }

    /// <summary>The runtime in a port folder: vodka.exe (BRAVIce on the VODKA base), else an older larp.exe.</summary>
    public static string RuntimeIn(string root)
    {
        string vodka = Path.Combine(root, "target", "release", "vodka.exe");
        string larp = Path.Combine(root, "target", "release", "larp.exe");
        return !File.Exists(vodka) && File.Exists(larp) ? larp : vodka;
    }
}

/// <summary>BRAVIce on the VODKA base: where its own files go, apart from BRAVIce's (%LOCALAPPDATA%\\bravice) and
/// the larp base's (%LOCALAPPDATA%\\bravice-larp, whose saves the play script copies over once).</summary>
internal static class LarpCompat
{
    /// <summary>The folder under %LOCALAPPDATA% for logs, data (saves), the cache and the launcher's own files.</summary>
    public const string AppFolder = "bravice-vodka";

    /// <summary>larp's cache inside a chosen folder: the folder itself, or its "larp" subfolder when it is BRAVIce's
    /// cache (pipelines\\known-pipelines.bin or host-pipelines.bin), whose files are another format; the two
    /// runtimes would otherwise empty each other's DirectStorage store. The play script does the same.</summary>
    public static string LarpCacheIn(string folder) =>
        File.Exists(Path.Combine(folder, "pipelines", "known-pipelines.bin")) || File.Exists(Path.Combine(folder, "pipelines", "host-pipelines.bin"))
            ? Path.Combine(folder, "larp") : folder;
}
