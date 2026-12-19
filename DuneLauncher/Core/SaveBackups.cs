using System.Text.RegularExpressions;

namespace DuneLauncher.Core;

public sealed record BackupFile(string Account, string Path, DateTime Time)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

// Solo save backups: saves/<account>/game-yyyyMMdd-HHmmss.db, newest 5 kept per account.
// A plain (unmodded) launch makes the game delete the tank on load, and its own autosave rotation only reaches
// back about an hour, so on 2026-12-06 no copy with tank 955 was left.
public sealed class SaveBackups
{
    public const int Keep = 5;
    readonly string savesDir;
    public string CloudRoot { get; }

    public SaveBackups(string savesDir, string? cloudRoot = null)
    {
        this.savesDir = savesDir;
        CloudRoot = cloudRoot ?? DefaultCloudRoot;
    }

    public static string DefaultCloudRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DuneSandbox", "Saved", "Cloud", "PlayerClientStorage", "FLS_retail");

    public List<(string Account, string Db)> LiveSaves() =>
        Directory.Exists(CloudRoot)
            ? Directory.GetDirectories(CloudRoot).Select(d => (Path.GetFileName(d), Path.Combine(d, "game.db"))).Where(t => File.Exists(t.Item2)).ToList()
            : new();

    // Runs on --dry too (only a file copy), so the step can be checked without starting the game.
    // Returns an error text when a copy fails: the caller must then refuse to launch.
    public string? BackupAll(Action<string> log)
    {
        var saves = LiveSaves();
        if (saves.Count == 0) log($"save backup: no game.db under {CloudRoot}, nothing to back up");
        foreach (var (account, save) in saves)
        {
            var dir = Path.Combine(savesDir, account);
            Directory.CreateDirectory(dir);
            var dst = Path.Combine(dir, $"game-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            try { File.Copy(save, dst, false); }
            catch (Exception e) { return $"save backup failed ({e.Message}); not launching without a copy of {save}."; }
            var old = new DirectoryInfo(dir).GetFiles("game-*.db").OrderByDescending(f => f.Name).Skip(Keep);
            foreach (var f in old) f.Delete();
            log($"save backup: {dst} ({new FileInfo(dst).Length / 1024} KB, keeping newest {Keep})");
        }
        return null;
    }

    // Every .db under saves/<account>, newest first.
    public List<BackupFile> List()
    {
        var list = new List<BackupFile>();
        if (!Directory.Exists(savesDir)) return list;
        foreach (var dir in Directory.GetDirectories(savesDir))
            foreach (var f in Directory.GetFiles(dir, "*.db"))
            {
                var m = Regex.Match(Path.GetFileName(f), @"(\d{8})-(\d{6})");
                var time = m.Success && DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value, "yyyyMMddHHmmss",
                    null, System.Globalization.DateTimeStyles.None, out var t) ? t : File.GetLastWriteTime(f);
                list.Add(new BackupFile(Path.GetFileName(dir), f, time));
            }
        return list.OrderByDescending(b => b.Time).ThenByDescending(b => b.Name).ToList();
    }

    // Needs the game closed. Keeps the current game.db as before-restore-<ts>.db first.
    public string Restore(BackupFile backup)
    {
        if (FileUtil.Running(Installer.GameProcess) || FileUtil.Running(Installer.Bootstrap))
            throw new InvalidOperationException("Close Dune: Awakening first.");
        var live = Path.Combine(CloudRoot, backup.Account, "game.db");
        if (File.Exists(live))
        {
            var keep = Path.Combine(savesDir, backup.Account, $"before-restore-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            File.Copy(live, keep, false);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(live)!);
        File.Copy(backup.Path, live, true);
        return live;
    }
}
