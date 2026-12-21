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
    /// <summary>
    /// Nothing: nothing to move. Restored: everything that was to move moved. Conflict: a title folder is in both data
    /// folders, so no saves moved at all. Failed: a move failed (a locked file, a full drive); what did not move stays in
    /// the runner folder and is tried again on the next start.
    /// </summary>
    public enum RestoreResult { Nothing, Restored, Conflict, Failed }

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
    /// a title folder, so a data folder that came with a release is left alone. Nothing is ever overwritten:
    /// <list type="bullet">
    /// <item>When a title folder is in both data folders, no saves move at all (<see cref="RestoreResult.Conflict"/>),
    /// so the runner folder still holds every save made with 3.5.4 if the player picks it as the saves folder.</item>
    /// <item>The cache moves whatever happens to the saves, but only on the same drive: on another drive it is left
    /// where it is, since Vodka rebuilds it and copying gigabytes would hold up the launcher's start.</item>
    /// </list>
    /// </summary>
    public static RestoreResult RestoreFromRunnerFolder(string runnerDir, string savesRoot, Action<string> log,
        bool moveData = true, bool moveCache = true)
    {
        if (SamePath(runnerDir, savesRoot) || !Directory.Exists(runnerDir)) return RestoreResult.Nothing;
        int moved = 0, failed = 0;
        var conflict = false;
        var fromData = Path.Combine(runnerDir, "data");
        var toData = Path.Combine(savesRoot, "data");
        var titles = moveData ? TitleFolders(fromData) : Array.Empty<string>();
        if (titles.Any(t => Directory.Exists(Path.Combine(toData, Path.GetFileName(t))) || File.Exists(Path.Combine(toData, Path.GetFileName(t)))))
            conflict = true;   // checked before anything moves: a partial move would split one player's saves
        else if (titles.Length > 0)
        {
            var (m, f) = MoveAll(fromData, toData, log, removeEmptySource: true);
            moved += m;
            failed += f;
        }

        var fromCache = Path.Combine(runnerDir, "cache");
        if (moveCache && Directory.Exists(fromCache))
        {
            if (!SameDrive(fromCache, savesRoot))
                log($"Left Vodka's cache in {fromCache}: it is on another drive than {savesRoot}, and Vodka rebuilds it there.");
            else
            {
                var (m, f) = MoveAll(runnerDir, savesRoot, log, new[] { "cache" }, removeEmptySource: false);
                moved += m;
                failed += f;
            }
        }

        if (moved > 0) log($"Moved {moved} item(s) of Vodka's saves and cache from {runnerDir} back to {savesRoot}.");
        if (failed > 0) log($"[!!] {failed} item(s) could not be moved from {runnerDir}. They stay there and are tried again on the next start.");
        return conflict ? RestoreResult.Conflict
            : failed > 0 ? RestoreResult.Failed
            : moved > 0 ? RestoreResult.Restored : RestoreResult.Nothing;
    }

    /// <summary>
    /// Moves every entry of <paramref name="from"/> into <paramref name="to"/>, also onto another drive. An entry that
    /// already exists in the target is left where it is. Returns how many entries moved and how many failed.
    /// </summary>
    internal static (int Moved, int Failed) MoveAll(string from, string to, Action<string> log,
        IReadOnlyCollection<string>? onlyNames = null, bool removeEmptySource = true)
    {
        if (!Directory.Exists(from)) return (0, 0);
        int moved = 0, failed = 0;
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
                // FolderTransfer renames on the same drive and copies, then removes, across drives.
                if (Directory.Exists(entry)) FolderTransfer.Move(entry, target, new Progress<(long Done, long Total)>(), 0);
                else File.Move(entry, target);   // File.Move copies across drives by itself
                moved++;
            }
            catch (FolderTransfer.LeftoverException ex)
            {
                // Everything arrived, but part of the old copy could not be removed. Renamed so it is not taken for a
                // second copy of the saves on the next start; nothing in it is deleted.
                moved++;
                var aside = entry + ".leftover-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                try { Directory.Move(entry, aside); log($"Moved {entry} to {target}; the rest of the old copy is kept in {aside}: {ex.Message}"); }
                catch (Exception inner) when (inner is IOException or UnauthorizedAccessException)
                {
                    failed++;
                    log($"[!!] Moved {entry} to {target}, but part of the old copy stays in {entry}: {inner.Message}");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                log($"Could not move {entry}: {ex.Message}");
            }
        }
        if (!removeEmptySource) return (moved, failed);
        try
        {
            if (Directory.GetFileSystemEntries(from).Length == 0) Directory.Delete(from);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log($"Could not remove the empty folder {from}: {ex.Message}");
        }
        return (moved, failed);
    }

    private static bool SameDrive(string a, string b) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);
}
