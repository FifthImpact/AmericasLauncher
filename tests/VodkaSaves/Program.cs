// SPDX-License-Identifier: GPL-2.0-only
// Vodka's saves across launcher upgrades. Launcher 3.5.4 made the runner folder (%LOCALAPPDATA%\vodka) the saves folder
// too and moved %LOCALAPPDATA%\larp\cache and \data there only on Install / Update. The saves folder is %LOCALAPPDATA%\larp
// again (or the folder the player chose), and the startup repair moves back what 3.5.4 put in the runner folder.
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using Result = AmericasLauncher.Services.VodkaFolderMigration.RestoreResult;

var temp = Directory.CreateTempSubdirectory("AmericasLauncher-vodka-saves-");
var failures = new List<string>();
var log = new List<string>();

try
{
    // ---- Where the launcher points Vodka (LaunchService passes VodkaRootFor(p)\data as LARP_DATA_DIR) ----------------
    var vodka = new RunnerProfile { Id = "vodka" };
    RunnerService.VodkaRoot = "";
    RunnerService.VodkaInstallDir = "";
    Check("default saves folder is DataHome\\larp (portable: LauncherData\\larp)",
        RunnerService.DefaultVodkaRoot == Path.Combine(Paths.DataHome, "larp"));
    Check("no chosen folder: Vodka starts from the default saves folder",
        RunnerService.VodkaRootFor(vodka) == RunnerService.DefaultVodkaRoot);
    Check("saves folder is not the runner folder",
        !string.Equals(RunnerService.VodkaRootFor(vodka), RunnerService.VodkaReleaseDir, StringComparison.OrdinalIgnoreCase));
    RunnerService.VodkaInstallDir = Path.Combine(temp.FullName, "moved-runner");
    Check("moving the runner folder does not move the saves folder",
        RunnerService.VodkaRootFor(vodka) == RunnerService.DefaultVodkaRoot);
    RunnerService.VodkaRoot = @"D:\Games\VodkaSaves";
    Check("a chosen folder is used as it is", RunnerService.VodkaRootFor(vodka) == @"D:\Games\VodkaSaves");
    RunnerService.VodkaRoot = "";
    RunnerService.VodkaInstallDir = "";

    // ---- Fresh install on 3.5.4: the game wrote its saves beside vodka.exe ------------------------------------------
    Scenario("fresh 3.5.4 install", s =>
    {
        s.InstallRelease();
        s.Play(s.Runner, "slot1");
        s.Cache(s.Runner);
        Expect(s, Restore(s, chosen: ""), Result.Restored);
        Check("saves are in larp", s.HasSave(s.Larp, "slot1"));
        Check("cache is in larp", Directory.Exists(Path.Combine(s.Larp, "cache")));
        Check("vodka.exe stays in the runner folder", File.Exists(Path.Combine(s.Runner, "vodka.exe")));
        Check("no data left in the runner folder", !Directory.Exists(Path.Combine(s.Runner, "data")));
        Expect(s, Restore(s, chosen: ""), Result.Nothing);   // the next start has nothing to do
    });

    // ---- 3.5.2 -> 3.5.3 -> 3.5.4 with a chosen folder (3.5.3's Move Vodka folder set VodkaRoot) --------------------
    Scenario("3.5.2 > 3.5.3 > 3.5.4, chosen folder", s =>
    {
        s.Play(s.Larp, "old");                               // 3.5.2: default folder
        Legacy354.MoveAll(s.Larp, s.Custom, _ => { }, new[] { "cache", "data", "mods" });   // 3.5.3: Move Vodka folder
        s.Play(s.Custom, "slot1");                           // 3.5.3 and 3.5.4 both start Vodka from the chosen folder
        s.Run354Install(chosen: s.Custom);                   // 3.5.4 leaves a chosen folder alone
        s.Play(s.Custom, "slot2");
        Expect(s, Restore(s, chosen: s.Custom), Result.Nothing);
        Check("chosen folder keeps every save", s.HasSave(s.Custom, "old") && s.HasSave(s.Custom, "slot1") && s.HasSave(s.Custom, "slot2"));
        Check("nothing was created in larp", !Directory.Exists(s.Larp));
    });

    Scenario("chosen folder, runner folder has saves too", s =>
    {
        s.Play(s.Custom, "mine");
        s.InstallRelease();
        s.Play(s.Runner, "other");
        Expect(s, Restore(s, chosen: s.Custom), Result.Nothing);
        Check("chosen folder untouched", s.HasSave(s.Custom, "mine"));
        Check("runner folder untouched", s.HasSave(s.Runner, "other"));
    });

    // ---- 3.5.3 -> 3.5.4 with the default folder ----------------------------------------------------------------------
    Scenario("3.5.3 > 3.5.4, Install clicked before playing", s =>
    {
        s.Play(s.Larp, "old");
        s.Cache(s.Larp);
        s.Run354Install(chosen: "");                         // 3.5.4 moved larp\cache and larp\data into the runner folder
        Check("(setup) 3.5.4 moved the saves", s.HasSave(s.Runner, "old") && !Directory.Exists(Path.Combine(s.Larp, "data")));
        s.Play(s.Runner, "new");
        Expect(s, Restore(s, chosen: ""), Result.Restored);
        Check("old and new saves are back in larp", s.HasSave(s.Larp, "old") && s.HasSave(s.Larp, "new"));
        Check("cache is back in larp", Directory.Exists(Path.Combine(s.Larp, "cache")));
    });

    Scenario("3.5.3 > 3.5.4, played before Install", s =>
    {
        s.Play(s.Larp, "old");
        s.Play(s.Runner, "new");                             // 3.5.4 started the old build with the runner folder's data
        s.Cache(s.Runner);
        Expect(s, Restore(s, chosen: ""), Result.Conflict);
        Check("larp saves untouched", s.HasSave(s.Larp, "old") && !s.HasSave(s.Larp, "new"));
        Check("3.5.4 saves left in the runner folder", s.HasSave(s.Runner, "new"));
        Check("the cache moves although the saves do not", Directory.Exists(Path.Combine(s.Larp, "cache", "pipelines")));
        Expect(s, Restore(s, chosen: ""), Result.Conflict);   // the next start (after No): still nothing moves
        Check("still nothing overwritten", s.HasSave(s.Larp, "old") && s.HasSave(s.Runner, "new"));
    });

    Scenario("one title in both, another only in the runner folder", s =>
    {
        s.Play(s.Larp, "old");
        s.Play(s.Runner, "new");
        s.Play(s.Runner, "other", title: "0000ABCD");
        Expect(s, Restore(s, chosen: ""), Result.Conflict);
        Check("no saves moved at all", !s.HasSave(s.Larp, "other", "0000ABCD") && !s.HasSave(s.Larp, "new"));
        Check("runner folder keeps every 3.5.4 save (for Yes)", s.HasSave(s.Runner, "new") && s.HasSave(s.Runner, "other", "0000ABCD"));
    });

    Scenario("a save file is locked", s =>
    {
        s.InstallRelease();
        s.Play(s.Runner, "locked");
        using (new FileStream(Path.Combine(s.Runner, "data", "7952987A", "saves", "locked"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Expect(s, Restore(s, chosen: ""), Result.Failed);   // not reported as saves in both folders
            Check("save stays in the runner folder", s.HasSave(s.Runner, "locked"));
            Check("nothing half-moved into larp", !Directory.Exists(Path.Combine(s.Larp, "data", "7952987A")));
        }
        Expect(s, Restore(s, chosen: ""), Result.Restored);     // the next start, with the file free again
        Check("save moved once the file is free", s.HasSave(s.Larp, "locked") && !s.HasSave(s.Runner, "locked"));
    });

    Scenario("3.5.3 > 3.5.4, played, then Install (move skipped)", s =>
    {
        s.Play(s.Larp, "old");
        s.Cache(s.Larp);
        s.Play(s.Runner, "new");
        s.Cache(s.Runner);
        s.Run354Install(chosen: "");                         // data and cache existed, so 3.5.4 moved nothing
        Check("(setup) 3.5.4 moved nothing", s.HasSave(s.Larp, "old"));
        Expect(s, Restore(s, chosen: ""), Result.Conflict);
        Check("nothing overwritten", s.HasSave(s.Larp, "old") && s.HasSave(s.Runner, "new"));
    });

    Scenario("3.5.3 > 3.5.4, Vodka not started on 3.5.4", s =>
    {
        s.Play(s.Larp, "old");
        Expect(s, Restore(s, chosen: ""), Result.Nothing);
        Check("larp untouched", s.HasSave(s.Larp, "old"));
    });

    Scenario("different title folders in both", s =>
    {
        s.Play(s.Larp, "old");
        s.Play(s.Runner, "other", title: "0000ABCD");
        Expect(s, Restore(s, chosen: ""), Result.Restored);
        Check("both titles in larp", s.HasSave(s.Larp, "old") && s.HasSave(s.Larp, "other", "0000ABCD"));
    });

    // ---- The player had chosen %LOCALAPPDATA%\larp itself -----------------------------------------------------------
    Scenario("chosen larp, Install on 3.5.4", s =>
    {
        s.Play(s.Larp, "old");
        var chosen = s.Run354Install(chosen: s.Larp);        // 3.5.4 cleared VodkaRoot and moved the folder
        Check("(setup) 3.5.4 cleared the chosen folder", chosen == "");
        s.Play(s.Runner, "new");
        Expect(s, Restore(s, chosen: chosen), Result.Restored);
        Check("saves back in larp", s.HasSave(s.Larp, "old") && s.HasSave(s.Larp, "new"));
    });

    Scenario("chosen larp (still saved), saves in runner folder", s =>
    {
        s.InstallRelease();
        s.Play(s.Runner, "new");
        Expect(s, Restore(s, chosen: s.Larp + "\\"), Result.Restored);   // the default folder itself is no choice
        Check("saves in larp", s.HasSave(s.Larp, "new"));
    });

    // ---- Other folders -----------------------------------------------------------------------------------------------
    Scenario("release ships a data folder", s =>
    {
        s.InstallRelease();
        Directory.CreateDirectory(Path.Combine(s.Runner, "data", "shaders"));
        Expect(s, Restore(s, chosen: ""), Result.Nothing);
        Check("release data stays beside vodka.exe", Directory.Exists(Path.Combine(s.Runner, "data", "shaders")));
    });

    Scenario("runner folder moved on 3.5.4", s =>
    {
        var moved = Path.Combine(s.Root, "D-Games", "vodka");
        s.Play(moved, "new");
        Expect(s, VodkaFolderMigration.RestoreAtStartup("", s.Larp, moved, log.Add), Result.Restored);
        Check("saves back in larp", s.HasSave(s.Larp, "new"));
    });

    // ---- LARP_DATA_DIR / LARP_CACHE_DIR in the player's launch options: the game uses those folders ------------------
    Scenario("LARP_DATA_DIR set in launch options", s =>
    {
        s.InstallRelease();
        s.Play(s.Runner, "mine");
        s.Cache(s.Runner);
        Expect(s, VodkaFolderMigration.RestoreAtStartup("", s.Larp, s.Runner, log.Add, dataOptionSet: true), Result.Restored);
        Check("saves stay where LARP_DATA_DIR points", s.HasSave(s.Runner, "mine") && !s.HasSave(s.Larp, "mine"));
        Check("cache still moves", Directory.Exists(Path.Combine(s.Larp, "cache")));
    });

    Scenario("LARP_CACHE_DIR set in launch options", s =>
    {
        s.InstallRelease();
        s.Play(s.Runner, "mine");
        s.Cache(s.Runner);
        Expect(s, VodkaFolderMigration.RestoreAtStartup("", s.Larp, s.Runner, log.Add, cacheOptionSet: true), Result.Restored);
        Check("cache stays where LARP_CACHE_DIR points", Directory.Exists(Path.Combine(s.Runner, "cache")) && !Directory.Exists(Path.Combine(s.Larp, "cache")));
        Check("saves still move", s.HasSave(s.Larp, "mine"));
    });

    Scenario("both set in launch options", s =>
    {
        s.InstallRelease();
        s.Play(s.Runner, "mine");
        s.Cache(s.Runner);
        Expect(s, VodkaFolderMigration.RestoreAtStartup("", s.Larp, s.Runner, log.Add, dataOptionSet: true, cacheOptionSet: true), Result.Nothing);
        Check("nothing moved", s.HasSave(s.Runner, "mine") && Directory.Exists(Path.Combine(s.Runner, "cache")) && !Directory.Exists(s.Larp));
    });

    // ---- The notice's Yes: the runner folder becomes the chosen saves folder -----------------------------------------
    Scenario("saves in both, Yes picked in the notice", s =>
    {
        s.Play(s.Larp, "old");
        s.Play(s.Runner, "new");
        Expect(s, Restore(s, chosen: ""), Result.Conflict);
        Expect(s, Restore(s, chosen: s.Runner), Result.Nothing);   // the next start: a chosen folder is left alone
        Check("both sets of saves untouched", s.HasSave(s.Larp, "old") && s.HasSave(s.Runner, "new"));
        RunnerService.VodkaRoot = s.Runner;
        Check("Vodka starts from the runner folder's saves", RunnerService.VodkaRootFor(new RunnerProfile { Id = "vodka" }) == s.Runner);
        RunnerService.VodkaRoot = "";
    });

    // ---- Another drive: the runner folder was moved to another drive on 3.5.4 ----------------------------------------
    // Runs when the build folder and the temp folder are on different drives (CI has one drive: skipped there).
    var otherDrive = Path.Combine(AppContext.BaseDirectory, "vodka-saves-other-drive-" + Guid.NewGuid().ToString("N"));
    if (!string.Equals(Path.GetPathRoot(otherDrive), Path.GetPathRoot(temp.FullName), StringComparison.OrdinalIgnoreCase))
    {
        crossDriveRan = true;
        Scenario("runner folder on another drive", s =>
        {
            try
            {
                s.Play(otherDrive, "far");
                s.Cache(otherDrive);
                Expect(s, VodkaFolderMigration.RestoreAtStartup("", s.Larp, otherDrive, log.Add), Result.Restored);
                Check("saves copied across drives", s.HasSave(s.Larp, "far"));
                Check("cache not copied across drives", !Directory.Exists(Path.Combine(s.Larp, "cache")));
                Check("cache left on the other drive", Directory.Exists(Path.Combine(otherDrive, "cache", "pipelines")));
                Check("no saves left on the other drive", !Directory.Exists(Path.Combine(otherDrive, "data")));
            }
            finally
            {
                try { Directory.Delete(otherDrive, true); } catch (IOException) { }
            }
        });
    }
}
finally
{
    RunnerService.VodkaRoot = "";
    RunnerService.VodkaInstallDir = "";
    try { temp.Delete(true); } catch (IOException) { }
}

if (failures.Count > 0)
{
    foreach (var f in failures) Console.Error.WriteLine("FAIL: " + f);
    foreach (var line in log) Console.Error.WriteLine("  log: " + line);
    return 1;
}
Console.WriteLine("Vodka saves checks passed: paths, fresh 3.5.4, 3.5.2>3.5.3>3.5.4 chosen folder, 3.5.3>3.5.4 default, chosen larp, " +
    "release data, moved runner, launch options, notice Yes, partial duplicate, locked file, " + (crossDriveRan ? "another drive." : "another drive SKIPPED (one drive)."));
return 0;

Result Restore(Setup s, string chosen) => VodkaFolderMigration.RestoreAtStartup(chosen, s.Larp, s.Runner, log.Add);

void Expect(Setup s, Result actual, Result expected) =>
    Check($"result {expected} (was {actual})", actual == expected);

void Check(string what, bool ok)
{
    if (!ok) failures.Add((current ?? "paths") + ": " + what);
}

void Scenario(string name, Action<Setup> body)
{
    current = name;
    var root = Path.Combine(temp.FullName, Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try { body(new Setup(root)); }
    catch (Exception ex) { failures.Add(name + ": threw " + ex); }
    current = null;
}

partial class Program
{
    static string? current;
    static bool crossDriveRan;
}

sealed record Setup(string Root)
{
    public string Larp => Path.Combine(Root, "Local", "larp");
    public string Runner => Path.Combine(Root, "Local", "vodka");
    public string Custom => Path.Combine(Root, "Games", "VodkaSaves");

    /// <summary>A game session: Vodka writes a save in dataRoot\data\TITLE\saves.</summary>
    public void Play(string dataRoot, string save, string title = "7952987A")
    {
        var saves = Path.Combine(dataRoot, "data", title, "saves");
        Directory.CreateDirectory(saves);
        File.WriteAllText(Path.Combine(saves, save), save);
        File.WriteAllText(Path.Combine(dataRoot, "data", title, "settings.ini"), "");
    }

    public void Cache(string dataRoot) => Directory.CreateDirectory(Path.Combine(dataRoot, "cache", "pipelines"));

    public bool HasSave(string dataRoot, string save, string title = "7952987A") =>
        File.Exists(Path.Combine(dataRoot, "data", title, "saves", save));

    public void InstallRelease()
    {
        Directory.CreateDirectory(Runner);
        File.WriteAllText(Path.Combine(Runner, "vodka.exe"), "");
    }

    /// <summary>What 3.5.4's Install / Update did first (MigrateLegacyVodkaFolder). Returns the saved VodkaRoot after it.</summary>
    public string Run354Install(string chosen)
    {
        var isDefault = chosen == "" || string.Equals(Path.GetFullPath(chosen).TrimEnd('\\'), Larp, StringComparison.OrdinalIgnoreCase);
        if (isDefault) Legacy354.MoveAll(Larp, Runner, _ => { }, new[] { "cache", "data" });
        InstallRelease();
        return isDefault ? "" : chosen;
    }
}

/// <summary>VodkaFolderMigration.MoveAll exactly as launcher 3.5.4 shipped it, to reproduce what 3.5.4 left on disk.</summary>
static class Legacy354
{
    public static int MoveAll(string from, string to, Action<string> log, IReadOnlyCollection<string>? onlyNames = null)
    {
        if (!Directory.Exists(from)) return 0;
        Directory.CreateDirectory(to);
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
                if (Directory.Exists(entry)) Directory.Move(entry, target);
                else File.Move(entry, target);
                moved++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"Could not move {entry}: {ex.Message}");
            }
        }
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
}
