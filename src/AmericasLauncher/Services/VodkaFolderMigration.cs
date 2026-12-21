using System;
using System.IO;
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

/// <summary>
/// Launcher 3.5.4 made Vodka's runner folder (%LOCALAPPDATA%\vodka) its saves folder too, and moved the saves and cache
/// there only on Install / Update. Saves are kept in Vodka's saves folder again (%LOCALAPPDATA%\larp by default); this
/// puts back what 3.5.4 moved, or what a game started by 3.5.4 wrote, into the runner folder.
/// </summary>
public static class VodkaFolderMigration
{
    public enum RestoreResult { Nothing, Restored, Conflict }

    /// <summary>A title folder in Vodka's data folder (data\7952987A): it holds the saves and settings of one game.</summary>
    private static readonly Regex TitleFolder = new("^[0-9A-Fa-f]{8}$", RegexOptions.CultureInvariant);

    /// <summary>The title folders in <paramref name="data"/>.</summary>
    public static string[] TitleFolders(string data)
    {
        try
        {
            return Directory.Exists(data)
                ? Directory.GetDirectories(data).Where(d => TitleFolder.IsMatch(Path.GetFileName(d))).ToArray()
                : Array.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// The startup repair. <paramref name="chosenRoot"/> is the saved Vodka saves folder ("" when none was chosen). A
    /// folder the player chose (D:\Games\VodkaSaves) is left alone, and so is the runner folder then; choosing the default
    /// folder itself (%LOCALAPPDATA%\larp) counts as no choice.
    /// <paramref name="dataOptionSet"/> and <paramref name="cacheOptionSet"/>: the player's Vodka launch options set
    /// LARP_DATA_DIR or LARP_CACHE_DIR. The game then uses that folder whatever the saves folder is (LaunchService keeps
    /// the player's value), so the data or cache is left where it is: moving it would hide it from the game.
    /// </summary>
    public static RestoreResult RestoreAtStartup(string chosenRoot, string defaultRoot, string runnerDir, Action<string> log,
        bool dataOptionSet = false, bool cacheOptionSet = false)
    {
        if (!string.IsNullOrWhiteSpace(chosenRoot) && !SamePath(chosenRoot, defaultRoot)) return RestoreResult.Nothing;
        return RestoreFromRunnerFolder(runnerDir, defaultRoot, log, moveData: !dataOptionSet, moveCache: !cacheOptionSet);
    }

    /// <summary>
    /// Moves runnerDir\data and runnerDir\cache into <paramref name="savesRoot"/>. The data folder moves only when it holds
    /// a title folder, so a data folder that came with a release is left alone. Entries that already exist in the saves
    /// folder are never overwritten: a title folder found in both places is a <see cref="RestoreResult.Conflict"/>
    /// and both copies stay where they are.
    /// </summary>
    public static RestoreResult RestoreFromRunnerFolder(string runnerDir, string savesRoot, Action<string> log,
        bool moveData = true, bool moveCache = true)
    {
        if (SamePath(runnerDir, savesRoot) || !Directory.Exists(runnerDir)) return RestoreResult.Nothing;
        var moved = 0;
        var fromData = Path.Combine(runnerDir, "data");
        if (moveData && TitleFolders(fromData).Length > 0)
        {
            moved += MoveAll(fromData, Path.Combine(savesRoot, "data"), log, removeEmptySource: true);
            if (TitleFolders(fromData).Length > 0)
            {
                log($"[!!] Saves were found in both {fromData} and {Path.Combine(savesRoot, "data")}. Nothing was overwritten.");
                return RestoreResult.Conflict;
            }
        }
        // The cache can be rebuilt: a cache already in the saves folder wins, and the one in the runner folder stays.
        if (moveCache) moved += MoveAll(runnerDir, savesRoot, log, new[] { "cache" }, removeEmptySource: false);
        if (moved > 0) log($"Moved {moved} item(s) of Vodka's saves and cache from {runnerDir} back to {savesRoot}.");
        return moved > 0 ? RestoreResult.Restored : RestoreResult.Nothing;
    }

    /// <summary>
    /// Moves every entry of <paramref name="from"/> into <paramref name="to"/>, also onto another drive. An entry that
    /// already exists in the target is left where it is. Returns how many entries were moved.
    /// </summary>
    public static int MoveAll(string from, string to, Action<string> log, IReadOnlyCollection<string>? onlyNames = null,
        bool removeEmptySource = true)
    {
        if (!Directory.Exists(from)) return 0;
        var moved = 0;
        foreach (var entry in Directory.GetFileSystemEntries(from))
        {
            var name = Path.GetFileName(entry);
            if (onlyNames != null && !onlyNames.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            var target = Path.Combine(to, name);
            if (File.Exists(target) || Directory.Exists(target))
            {
                log($"Left {entry} in place: {target} already exists.");
                continue;
            }
            try
            {
                Directory.CreateDirectory(to);
                var sameDrive = string.Equals(Path.GetPathRoot(Path.GetFullPath(entry)), Path.GetPathRoot(Path.GetFullPath(target)),
                    StringComparison.OrdinalIgnoreCase);
                if (Directory.Exists(entry))
                {
                    if (sameDrive) Directory.Move(entry, target);
                    else FolderTransfer.Move(entry, target, new Progress<(long Done, long Total)>(), FolderTransfer.Measure(entry));
                }
                else File.Move(entry, target);   // File.Move copies across drives by itself
                moved++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"Could not move {entry}: {ex.Message}");
            }
        }
        if (!removeEmptySource) return moved;
        try
        {
            if (Directory.GetFileSystemEntries(from).Length == 0) Directory.Delete(from);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log($"Could not remove the empty folder {from}: {ex.Message}");
        }
        return moved;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);
}
