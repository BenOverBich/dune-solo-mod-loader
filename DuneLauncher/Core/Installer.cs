using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DuneLauncher.Core;

public sealed class DryReport
{
    public bool ProxyPresent { get; set; }
    public bool ModsPresent { get; set; }
    public string[] ModsTxt { get; set; } = Array.Empty<string>();
    public bool ProxyGoneAfter { get; set; }
    public bool Ue4ssDirGoneAfter { get; set; }
}

// Installs UE4SS + the ticked mods into the game for one solo session and removes them afterwards.
//
// Why: UE4SS loads through a dwmapi.dll proxy next to the game exe. Left in place, it would also load
// into a BattlEye launch, which is a ban risk. So the proxy exists in the game folder only while this
// loader's solo session runs. If a BattlEye process appears anyway, the game is killed at once.
public sealed class Installer
{
    public const string DefaultGame = @"D:\Steam\steamapps\common\DuneAwakening";
    public const string GameProcess = "DuneSandbox-Win64-Shipping";
    public const string Bootstrap = "DuneSandbox"; // the exe we start; it starts GameProcess and can restart it
    public const int ModTimeout = 120;             // seconds a shipping process gets to show every mustLoad line
    public static readonly string[] BePrograms = { "DuneSandbox_BE", "BEService", "BEService_x64" };

    readonly LoaderPaths paths;
    readonly Action<string> log;
    public string GameDir { get; }
    public string Win64 { get; }
    public string ProxyDst { get; }
    public string Ue4ssDst { get; }
    public string LiveLog => Path.Combine(Ue4ssDst, "UE4SS.log");
    public SaveBackups Saves { get; set; }

    public Installer(LoaderPaths paths, string gameDir, Action<string>? log = null)
    {
        this.paths = paths;
        this.log = log ?? (_ => { });
        GameDir = gameDir;
        Win64 = Path.Combine(gameDir, "DuneSandbox", "Binaries", "Win64");
        ProxyDst = Path.Combine(Win64, "dwmapi.dll");
        Ue4ssDst = Path.Combine(Win64, "ue4ss");
        Saves = new SaveBackups(paths.Saves);
    }

    // The owner's install first, then every Steam library listed in libraryfolders.vdf.
    public static string? FindGame()
    {
        var candidates = new List<string> { DefaultGame };
        var steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
            ?? Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        if (steam != null)
        {
            candidates.Add(Path.Combine(steam, "steamapps", "common", "DuneAwakening"));
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    candidates.Add(Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), "steamapps", "common", "DuneAwakening"));
        }
        return candidates.FirstOrDefault(c => File.Exists(Path.Combine(c, "DuneSandbox.exe")));
    }

    public static bool IsGameDir(string dir) => File.Exists(Path.Combine(dir, "DuneSandbox.exe"));

    // Null when it is fine to install.
    public string? Preflight()
    {
        if (!Directory.Exists(Win64)) return $"game not found at {Win64}";
        if (!File.Exists(paths.ProxySource)) return $"UE4SS missing at {paths.Ue4ssPristine}";
        if (FileUtil.Running(GameProcess) || BePrograms.Any(FileUtil.Running))
            return "Dune is already running. Close it first.";
        // A dwmapi.dll that isn't ours means someone else's loader; don't touch it.
        if (File.Exists(ProxyDst) && FileUtil.Hash(ProxyDst) != FileUtil.Hash(paths.ProxySource))
            return $"{ProxyDst} exists and is not our UE4SS proxy. Another loader (WPS?) left its dwmapi.dll; remove it or run that loader's uninstall.";
        return null;
    }

    public void Uninstall()
    {
        if (FileUtil.Running(GameProcess) || FileUtil.Running(Bootstrap)) { log("game still running; leaving files in place, run Clean up later."); return; }
        if (File.Exists(ProxyDst) && FileUtil.Hash(ProxyDst) == FileUtil.Hash(paths.ProxySource)) File.Delete(ProxyDst);
        if (Directory.Exists(Ue4ssDst)) Directory.Delete(Ue4ssDst, true);
    }

    // Clean up: only uninstall. Returns an error text, or null.
    public string? Clean()
    {
        var err = Preflight();
        if (err != null) return err;
        Uninstall();
        return null;
    }

    // Everything up to and including the copy into the game folder. Null on success, else why not.
    // order: enabled Ready mods in load order. disabled: other player mods, written as ": 0".
    public string? Install(IReadOnlyList<ModInfo> order, IReadOnlyList<ModInfo> disabled)
    {
        var err = Preflight();
        if (err != null) return err;
        Uninstall();

        // Refuse to launch with a mod that won't load: without ChoamTank the game deletes the deprecated tank
        // on load (lost tank 955 this way on 2026-12-05 to a stray `end)`).
        if (paths.CheckLua != null)
        {
            try
            {
                var check = Process.Start(new ProcessStartInfo("python", $"-X utf8 \"{paths.CheckLua}\" \"{paths.Mods}\"") { UseShellExecute = false });
                check!.WaitForExit();
                if (check.ExitCode != 0)
                    return "a mod script has a syntax error (see above); not launching, or the game would delete the tank.";
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            { return $"could not run the Lua syntax check ({e.Message}); not launching."; }
        }

        // Back up the solo save before every real launch, newest 5 kept per account. Restore: game closed, copy a
        // backup over game.db (the Restore a save button does that).
        err = Saves.BackupAll(log);
        if (err != null) return err;

        // Stage: first run copies the pristine UE4SS; later runs keep its cache and settings. Player mods are
        // replaced from the Mods folder every launch, so mods the player removed or unticked don't linger.
        var stage = paths.Stage;
        if (!Directory.Exists(stage)) FileUtil.CopyDir(paths.PristineUe4ssDir, stage);
        var modsDir = Path.Combine(stage, "Mods");
        var builtIns = Directory.GetDirectories(Path.Combine(paths.PristineUe4ssDir, "Mods")).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in Directory.GetDirectories(modsDir))
            if (!builtIns.Contains(Path.GetFileName(dir))) Directory.Delete(dir, true);
        var pristineTxt = Path.Combine(paths.PristineUe4ssDir, "Mods", "mods.txt");
        if (File.Exists(pristineTxt)) File.Copy(pristineTxt, Path.Combine(modsDir, "mods.txt"), true);
        foreach (var mod in order) FileUtil.CopyDir(mod.Path, Path.Combine(modsDir, mod.Folder));
        ModsTxt.Write(Path.Combine(modsDir, "mods.txt"), order.Select(m => m.Folder).ToList(), disabled.Select(m => m.Folder));
        // Settings we own, reapplied every launch (the stage is overwritten from the game folder on exit).
        // Hot reload off: once ChoamTank grew load-time patches and NotifyOnNewObject hooks, Ctrl+R crashed the game
        // inside UE4SS within a second (2026-12-05, three times). Test changes from a fresh launch instead.
        IniFile.Set(Path.Combine(stage, "UE4SS-settings.ini"), "EnableHotReloadSystem", "0");

        File.Copy(paths.ProxySource, ProxyDst, true);
        FileUtil.CopyDir(stage, Ue4ssDst);
        log($"installed UE4SS + {(order.Count == 0 ? "no mods" : string.Join(", ", order.Select(m => m.Folder)))}");
        return null;
    }

    // --dry: install, check, uninstall without starting the game.
    public DryReport Dry(IReadOnlyList<ModInfo> order, IReadOnlyList<ModInfo> disabled, out string? error)
    {
        var report = new DryReport();
        error = Install(order, disabled);
        if (error != null) return report;
        report.ProxyPresent = File.Exists(ProxyDst);
        report.ModsPresent = order.All(m => File.Exists(Path.Combine(Ue4ssDst, "Mods", m.Folder, "Scripts", "main.lua")));
        report.ModsTxt = File.ReadAllLines(Path.Combine(Ue4ssDst, "Mods", "mods.txt")).Where(l => l.Contains(':')).ToArray();
        Uninstall();
        report.ProxyGoneAfter = !File.Exists(ProxyDst);
        report.Ue4ssDirGoneAfter = !Directory.Exists(Ue4ssDst);
        log($"dry: proxy {(report.ProxyPresent ? "present" : "MISSING")}, mods {(report.ModsPresent ? "present" : "MISSING")}");
        log("dry: mods.txt -> " + string.Join(" | ", report.ModsTxt));
        log($"dry: after uninstall proxy {(report.ProxyGoneAfter ? "gone" : "STILL THERE")}, ue4ss dir {(report.Ue4ssDirGoneAfter ? "gone" : "STILL THERE")}");
        return report;
    }

    // Install, launch, wait, uninstall. Returns the exit code (0 ok, 1 refused, 3 BattlEye, 4 never started,
    // 5 a mod did not load). onStarted gets the menu directory once the game is launched; onTick runs every 200 ms
    // while the session lasts.
    public int Run(IReadOnlyList<ModInfo> order, IReadOnlyList<ModInfo> disabled, Action<string>? onStarted = null, Action? onTick = null)
    {
        var error = Install(order, disabled);
        if (error != null) { log(error); return 1; }

        // The menu channel: the mods read <Mods>/menu.cmd and answer in <Mods>/menu-<Mod>.status (see MenuChannel).
        var menuDir = Path.Combine(Ue4ssDst, "Mods");
        File.WriteAllText(Path.Combine(menuDir, "menu.cmd"), "0 none");

        // Each mod that declares mustLoad must show that line in the process's UE4SS.log; with none, no guard.
        var guards = order.Where(m => !string.IsNullOrEmpty(m.Menu?.MustLoad)).Select(m => (m.Folder, Line: m.Menu!.MustLoad!)).ToList();

        int exit = 0;
        try
        {
            log("launching solo without BattlEye...");
            var start = new ProcessStartInfo(Path.Combine(GameDir, "DuneSandbox.exe"), "-nobattleye")
            { WorkingDirectory = GameDir, UseShellExecute = false };
            start.Environment["DUNE_MENU_DIR"] = menuDir;
            Process.Start(start);

            var started = false;
            for (int t = 0; t < 180 && !started; t++)
            {
                if (BePrograms.Any(FileUtil.Running)) { KillGame("BattlEye started"); exit = 3; break; }
                started = FileUtil.Running(GameProcess);
                Thread.Sleep(1000);
            }
            if (!started && exit == 0) { log("game never started."); exit = 4; }

            // The session lasts while either exe runs, not just the first shipping process: on 2026-12-10 the game
            // restarted itself (shipping exe gone at 11:49, a new one from the bootstrapper at 11:50). The launcher took
            // the first exit as the end, removed UE4SS, and the second, unmodded process deleted tank 1582 on world entry.
            // So the session ends only after neither exe has run for 20 s, and every shipping process must show
            // each mustLoad line in its own UE4SS.log within ModTimeout or it is killed before it can reach a world.
            if (started && exit == 0)
            {
                onStarted?.Invoke(menuDir);
                var seen = new Dictionary<int, HashSet<string>>();
                for (int quiet = 0; quiet < 10;)
                {
                    if (BePrograms.Any(FileUtil.Running)) { KillGame("BattlEye started"); exit = 3; break; }
                    var bad = guards.Count == 0 ? null : Process.GetProcessesByName(GameProcess).FirstOrDefault(p => !ModsLoaded(p, guards, seen));
                    if (bad != null)
                    {
                        KillGame($"a mod didn't load within {ModTimeout} s (game pid {bad.Id}), so the game would delete the tank on world entry");
                        exit = 5;
                        break;
                    }
                    // Poll keys and mod replies every 200 ms; processes are checked every 2 s.
                    for (int t = 0; t < 10; t++) { onTick?.Invoke(); Thread.Sleep(200); }
                    quiet = FileUtil.Running(GameProcess) || FileUtil.Running(Bootstrap) ? 0 : quiet + 1;
                }
            }
            // The exe can take a moment to release the DLL after the window closes.
            for (int t = 0; t < 30 && (FileUtil.Running(GameProcess) || FileUtil.Running(Bootstrap)); t++) Thread.Sleep(1000);
        }
        finally
        {
            // Keep the run's cache and log, then pull everything out of the game folder.
            if (Directory.Exists(Ue4ssDst))
            {
                FileUtil.CopyDir(Ue4ssDst, paths.Stage);
                if (File.Exists(LiveLog))
                {
                    var logs = Directory.CreateDirectory(paths.Logs).FullName;
                    File.Copy(LiveLog, Path.Combine(logs, $"UE4SS-{DateTime.Now:yyyyMMdd-HHmmss}.log"), true);
                }
            }
            Uninstall();
            log("game closed; UE4SS removed from the game folder.");
        }
        return exit;
    }

    // Kills the bootstrapper too, or it could start a fresh shipping process behind us.
    void KillGame(string why)
    {
        log($"{why}. Killing the game.");
        foreach (var name in new[] { Bootstrap, GameProcess })
            foreach (var p in Process.GetProcessesByName(name)) { try { p.Kill(true); p.WaitForExit(10000); } catch { } }
    }

    // True once this process's UE4SS.log shows every mustLoad line, or while it is still inside ModTimeout. UE4SS
    // rewrites the log at each process start, so the log counts only if its first timestamp is from this process.
    // ChoamTank logs "loaded" about 10 s after start (2026-12-10 12:22); world entry takes far longer than ModTimeout.
    bool ModsLoaded(Process p, List<(string Name, string Line)> guards, Dictionary<int, HashSet<string>> seen)
    {
        if (!seen.TryGetValue(p.Id, out var done)) seen[p.Id] = done = new HashSet<string>();
        if (done.Count == guards.Count) return true;
        DateTime start;
        try { start = p.StartTime; } catch { return true; } // exited between listing and reading: nothing to guard
        var text = LogDoctor.ReadLive(LiveLog);
        var first = Regex.Match(text, @"\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)");
        if (first.Success && DateTime.Parse(first.Groups[1].Value) >= start.AddSeconds(-10))
            foreach (var (name, line) in guards)
                if (text.Contains(line) && done.Add(name)) log($"{name} loaded in game pid {p.Id}.");
        return done.Count == guards.Count || DateTime.Now - start < TimeSpan.FromSeconds(ModTimeout);
    }
}
