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

    /// <summary>The runtime in a port folder: bravice.exe, else an earlier version's victory.exe.</summary>
    public static string RuntimeIn(string root)
    {
        string now = Path.Combine(root, "target", "release", "bravice.exe");
        string old = Path.Combine(root, "target", "release", "victory.exe");
        return !File.Exists(now) && File.Exists(old) ? old : now;
    }
}
