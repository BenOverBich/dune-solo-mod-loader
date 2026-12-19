using DuneLauncher.Core;
using Xunit;

namespace DuneLauncher.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dsml-" + Guid.NewGuid().ToString("N")[..8]);
    public TempDir() => Directory.CreateDirectory(Path);
    public string Sub(params string[] parts) => System.IO.Path.Combine(new[] { Path }.Concat(parts).ToArray());
    public void Write(string rel, string text)
    {
        var f = Sub(rel.Split('/'));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(f)!);
        File.WriteAllText(f, text);
    }
    public void Mod(string folder, string? modJson = null, bool main = true, string? menuJson = null)
    {
        if (main) Write($"Mods/{folder}/Scripts/main.lua", "print('hi')");
        else Directory.CreateDirectory(Sub("Mods", folder));
        if (modJson != null) Write($"Mods/{folder}/mod.json", modJson);
        if (menuJson != null) Write($"Mods/{folder}/menu.json", menuJson);
    }
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public class CatalogTests
{
    static ModInfo Get(CatalogResult r, string folder) => r.Mods.Single(m => m.Folder == folder);

    [Fact]
    public void PlainFolderModIsReadyWithFolderAsId()
    {
        using var t = new TempDir();
        t.Mod("Plain");
        var m = Get(ModCatalog.Scan(t.Sub("Mods")), "Plain");
        Assert.True(m.IsReady);
        Assert.Equal("Plain", m.Id);
        Assert.Equal("lua", m.Type);
    }

    [Fact]
    public void WpsModJsonIsRead()
    {
        using var t = new TempDir();
        t.Mod("Wps", """
            { "schemaVersion": 2, "id": "my-mod", "name": "My Mod", "version": "2.3.4", "author": "Me", "type": "lua",
              "unknownField": {"a": 1},
              "requires": [ {"id": "wps-launcher", "minVersion": "2.1.1"}, {"id": "ue4ss", "version": "3.0.1"} ],
              "loadAfter": ["other"], "conflicts": ["x"] }
            """);
        var m = Get(ModCatalog.Scan(t.Sub("Mods")), "Wps");
        Assert.True(m.IsReady, m.Reason);
        Assert.Equal("my-mod", m.Id);
        Assert.Equal("My Mod", m.Name);
        Assert.Equal("2.3.4", m.Version);
        Assert.Equal("Me", m.Author);
        Assert.Equal(new[] { "other" }, m.LoadAfter);
    }

    [Fact]
    public void NoMainLuaIsBlocked()
    {
        using var t = new TempDir();
        t.Mod("Empty", main: false);
        var m = Get(ModCatalog.Scan(t.Sub("Mods")), "Empty");
        Assert.Equal(ModStatus.Blocked, m.Status);
        Assert.Contains("main.lua", m.Reason);
    }

    [Theory]
    [InlineData("native")]
    [InlineData("pak")]
    [InlineData("hybrid")]
    public void NonLuaTypesAreBlocked(string type)
    {
        using var t = new TempDir();
        t.Mod("N", $"{{\"type\": \"{type}\"}}");
        var m = Get(ModCatalog.Scan(t.Sub("Mods")), "N");
        Assert.Equal(ModStatus.Blocked, m.Status);
        Assert.Contains("native framework or pak loading", m.Reason);
    }

    [Fact]
    public void MissingRequireIsBlockedButProvidedOnesAreIgnored()
    {
        using var t = new TempDir();
        t.Mod("NeedsMissing", """{"requires": [{"id": "ghost"}]}""");
        t.Mod("NeedsProvided", """{"requires": [{"id": "wps-launcher", "minVersion": "9"}, {"id": "ue4ss"}]}""");
        var r = ModCatalog.Scan(t.Sub("Mods"));
        Assert.Equal(ModStatus.Blocked, Get(r, "NeedsMissing").Status);
        Assert.Contains("ghost", Get(r, "NeedsMissing").Reason);
        Assert.True(Get(r, "NeedsProvided").IsReady);
    }

    [Fact]
    public void ConflictBlocksTheLaterEnabledMod()
    {
        using var t = new TempDir();
        t.Mod("A", """{"id": "a", "conflicts": ["b"]}""");
        t.Mod("B", """{"id": "b"}""");
        var both = ModCatalog.Scan(t.Sub("Mods"));
        Assert.True(Get(both, "A").IsReady);
        Assert.Equal(ModStatus.Blocked, Get(both, "B").Status);
        Assert.Contains("conflicts", Get(both, "B").Reason);
        Assert.Equal(new[] { "A" }, both.Order.Select(m => m.Folder));

        var onlyB = ModCatalog.Scan(t.Sub("Mods"), new HashSet<string> { "b" });
        Assert.True(Get(onlyB, "B").IsReady);
    }

    [Fact]
    public void LoadOrderCycleIsBlocked()
    {
        using var t = new TempDir();
        t.Mod("A", """{"id": "a", "loadAfter": ["b"]}""");
        t.Mod("B", """{"id": "b", "loadAfter": ["a"]}""");
        t.Mod("C", """{"id": "c"}""");
        var r = ModCatalog.Scan(t.Sub("Mods"));
        Assert.Equal(ModStatus.Blocked, Get(r, "A").Status);
        Assert.Equal(ModStatus.Blocked, Get(r, "B").Status);
        Assert.Contains("cycle", Get(r, "A").Reason);
        Assert.Equal(new[] { "C" }, r.Order.Select(m => m.Folder));
    }

    [Fact]
    public void DisablingADependencyBlocksTheDependent()
    {
        using var t = new TempDir();
        t.Mod("Base", """{"id": "base"}""");
        t.Mod("Child", """{"id": "child", "requires": [{"id": "base"}]}""");
        var r = ModCatalog.Scan(t.Sub("Mods"), new HashSet<string> { "child" });
        Assert.Equal(ModStatus.Blocked, Get(r, "Child").Status);
        Assert.Empty(r.Order);
    }
}

public class LoadOrderTests
{
    static ModInfo M(string folder, string[]? requires = null, string[]? after = null, string[]? before = null) => new()
    {
        Folder = folder, Path = folder, Id = folder.ToLowerInvariant(),
        Requires = (requires ?? Array.Empty<string>()).Select(r => new ModRequire(r, null, null)).ToList(),
        LoadAfter = after ?? Array.Empty<string>(),
        LoadBefore = before ?? Array.Empty<string>(),
    };

    static string[] Order(params ModInfo[] mods) => LoadOrder.Sort(mods).Order.Select(m => m.Folder).ToArray();

    [Fact]
    public void TiesGoByFolderName()
    {
        Assert.Equal(new[] { "A", "B", "C" }, Order(M("C"), M("A"), M("B")));
    }

    [Fact]
    public void RequiresAndLoadAfterPutDependencyFirst()
    {
        Assert.Equal(new[] { "Z", "A" }, Order(M("A", requires: new[] { "z" }), M("Z")));
        Assert.Equal(new[] { "Z", "A" }, Order(M("A", after: new[] { "z" }), M("Z")));
    }

    [Fact]
    public void LoadBeforePutsTheModFirst()
    {
        Assert.Equal(new[] { "Z", "A" }, Order(M("A"), M("Z", before: new[] { "a" })));
    }

    [Fact]
    public void UnknownIdsAreIgnoredAndResultIsStable()
    {
        var mods = new[] { M("B", after: new[] { "nobody" }), M("A") };
        Assert.Equal(new[] { "A", "B" }, Order(mods));
        Assert.Equal(Order(mods), Order(mods.Reverse().ToArray()));
    }
}

public class ModsTxtTests
{
    static readonly string[] Pristine =
    {
        "CheatManagerEnablerMod : 1", "SplitScreenMod : 0", "", "; Built-in keybinds, do not move up!", "Keybinds : 1",
    };

    [Fact]
    public void EnabledInOrderAboveKeybindsAndDisabledSetToZero()
    {
        var lines = ModsTxt.Apply(Pristine, new[] { "B", "A" }, new[] { "Off" });
        Assert.Equal(new[]
        {
            "CheatManagerEnablerMod : 1", "SplitScreenMod : 0", "",
            "B : 1", "A : 1", "Off : 0",
            "; Built-in keybinds, do not move up!", "Keybinds : 1",
        }, lines);
        Assert.Equal("Keybinds : 1", lines[^1]);
    }

    [Fact]
    public void ReapplyingDoesNotDuplicateEntries()
    {
        var once = ModsTxt.Apply(Pristine, new[] { "A" }, new[] { "Off" });
        var twice = ModsTxt.Apply(once, new[] { "Off" }, new[] { "A" });
        Assert.Single(twice, l => l.StartsWith("A "));
        Assert.Contains("A : 0", twice);
        Assert.Contains("Off : 1", twice);
        Assert.Contains("CheatManagerEnablerMod : 1", twice);
    }
}

public class LogDoctorTests
{
    const string Real =
        @"[2026-12-05 12:54:04.5615082] [Lua] [ChoamTank] layout error: ...box\Binaries\Win64\ue4ss\Mods\ChoamTank\Scripts\main.lua:381: [Lua::call_function] lua_pcall returned LUA_ERRRUN => attempt to call a nil value";

    [Fact]
    public void FindsModFileAndLineFromTheRealLog()
    {
        var text = "[2026-12-05 12:54:00.0000000] [Lua] [ChoamTank] loaded\n" + Real + "\nstack traceback:\n\t[C]: in ?\n";
        var report = LogDoctor.Analyze(text, new[] { "ChoamTank" });
        var f = Assert.Single(report.Errors);
        Assert.Equal(("ChoamTank", "main.lua", 381), (f.Mod, f.File, f.Line));
        Assert.StartsWith("[Lua::call_function] lua_pcall returned LUA_ERRRUN", f.Message);
        Assert.Empty(report.DidNotStart);
    }

    [Fact]
    public void PathInTracebackIsUsedAndRepeatsAreReportedOnce()
    {
        var text = "[2026-12-05 12:54:04.1] [Lua] [Foo] boom\nstack traceback:\n\tC:\\g\\Mods\\Foo\\Scripts\\main.lua:7: in function 'x'\n"
            + "[2026-12-05 12:54:05.1] [Lua] [Foo] boom\nstack traceback:\n\tC:\\g\\Mods\\Foo\\Scripts\\main.lua:7: in function 'x'\n";
        var f = Assert.Single(LogDoctor.Analyze(text).Errors);
        Assert.Equal(("Foo", 7), (f.Mod, f.Line));
    }

    [Fact]
    public void CleanLogHasNoFindings()
    {
        var text = "[2026-12-05 12:54:00.0] [Lua] [ChoamTank] loaded\n[2026-12-05 12:54:01.0] [Lua] [DuneCheats] ready\n";
        var report = LogDoctor.Analyze(text, new[] { "ChoamTank", "DuneCheats" });
        Assert.True(report.Clean);
    }

    [Fact]
    public void ModNeverMentionedDidNotStart()
    {
        var text = "[2026-12-05 12:54:00.0] [Lua] [ChoamTank] loaded\n";
        var report = LogDoctor.Analyze(text, new[] { "ChoamTank", "Silent" });
        Assert.Equal(new[] { "Silent" }, report.DidNotStart);
    }

    [Fact]
    public void LongMessagesAreTrimmedTo200()
    {
        var text = @"[2026-12-05 12:54:04.1] [Lua] x Mods\M\Scripts\a.lua:3: error " + new string('z', 500) + "\n";
        Assert.Equal(200, Assert.Single(LogDoctor.Analyze(text).Errors).Message.Length);
    }
}

public class MenuTests
{
    static ModInfo WithMenu(string folder, string json) => new()
    {
        Folder = folder, Path = folder, Id = folder, Menu = ModCatalog.ParseMenu(json, folder),
    };

    [Fact]
    public void KeysAreMergedAndDuplicateOnLaterModIsDropped()
    {
        var a = WithMenu("A", """{"section": "One", "items": [{"key": "1", "label": "a1", "command": "a.one"}, {"key": "g", "label": "a2", "command": "a.two", "toggle": true}]}""");
        var b = WithMenu("B", """{"section": "Two", "items": [{"key": "1", "label": "b1", "command": "b.one"}, {"key": "2", "label": "b2", "command": "b.two"}]}""");
        using var t = new TempDir();
        var ch = new MenuChannel(t.Path, new[] { a, b });
        Assert.Equal(new[] { "One", "Two" }, ch.Sections.Select(s => s.Title));
        Assert.Equal(new[] { "2" }, ch.Sections[1].Items.Select(i => i.Key));
        Assert.Equal("a.one", ch.FindKey("1")!.Command);
        Assert.Equal("a.two", ch.FindKey("G")!.Command);
        var drop = Assert.Single(ch.Dropped);
        Assert.Contains("b1", drop);
    }

    [Fact]
    public void CommandFileFormatAndStatusReply()
    {
        var a = WithMenu("A", """{"items": [{"key": "1", "label": "Go", "command": "a.go"}, {"key": "G", "label": "God", "command": "a.god", "toggle": true}]}""");
        using var t = new TempDir();
        var ch = new MenuChannel(t.Path, new[] { a });
        var cmd = Path.Combine(t.Path, "menu.cmd");

        ch.Press(ch.FindKey("1")!);
        Assert.Equal("1 a.go", File.ReadAllText(cmd));
        ch.Press(ch.FindKey("G")!);
        Assert.Equal("2 a.god on", File.ReadAllText(cmd));
        Assert.True(ch.IsOn("a.god"));
        ch.Press(ch.FindKey("G")!);
        Assert.Equal("3 a.god off", File.ReadAllText(cmd));
        Assert.False(File.Exists(Path.Combine(t.Path, "menu.cmd.tmp")));

        File.WriteAllText(Path.Combine(t.Path, "menu-A.status"), "3|done");
        Assert.True(ch.Poll());
        Assert.False(ch.Poll());
        Assert.Equal("A: done", ch.LastResults().Last());
    }
}

public class InstallerTests
{
    sealed class Fake : IDisposable
    {
        public TempDir Dir = new();
        public LoaderPaths Paths;
        public string Game;
        public Installer Inst;
        public Fake()
        {
            Dir.Write("root/ue4ss/dwmapi.dll", "proxy");
            Dir.Write("root/ue4ss/ue4ss/UE4SS.dll", "dll");
            Dir.Write("root/ue4ss/ue4ss/UE4SS-settings.ini", "EnableHotReloadSystem = 1\nOther = 5\n");
            Dir.Write("root/ue4ss/ue4ss/Mods/mods.txt", "CheatManagerEnablerMod : 1\n\n; Built-in keybinds, do not move up!\nKeybinds : 1\n");
            Dir.Write("root/ue4ss/ue4ss/Mods/Keybinds/Scripts/main.lua", "");
            Dir.Write("root/Mods/Good/Scripts/main.lua", "print(1)");
            Dir.Write("root/Mods/Off/Scripts/main.lua", "print(2)");
            Game = Dir.Sub("game");
            Directory.CreateDirectory(Path.Combine(Game, "DuneSandbox", "Binaries", "Win64"));
            File.WriteAllText(Path.Combine(Game, "DuneSandbox.exe"), "");
            Paths = LoaderPaths.ForRoot(Dir.Sub("root"));
            Inst = new Installer(Paths, Game) { Saves = new SaveBackups(Paths.Saves, Dir.Sub("cloud")) };
        }
        public (IReadOnlyList<ModInfo> Order, IReadOnlyList<ModInfo> Off) Mods()
        {
            var r = ModCatalog.Scan(Paths.Mods, new HashSet<string> { "Good" });
            return (r.Order, r.Mods.Where(m => !r.Order.Contains(m)).ToList());
        }
        public void Dispose() => Dir.Dispose();
    }

    [Fact]
    public void InstallPutsProxyAndModsInAndUninstallRemovesThem()
    {
        using var f = new Fake();
        var (order, off) = f.Mods();
        var report = f.Inst.Dry(order, off, out var err);
        Assert.Null(err);
        Assert.True(report.ProxyPresent);
        Assert.True(report.ModsPresent);
        Assert.Contains("Good : 1", report.ModsTxt);
        Assert.Contains("Off : 0", report.ModsTxt);
        Assert.True(report.ProxyGoneAfter);
        Assert.True(report.Ue4ssDirGoneAfter);
        Assert.False(File.Exists(Path.Combine(f.Game, "DuneSandbox", "Binaries", "Win64", "dwmapi.dll")));
    }

    [Fact]
    public void InstalledFilesHaveSettingsAndOnlyEnabledMods()
    {
        using var f = new Fake();
        var (order, off) = f.Mods();
        Assert.Null(f.Inst.Install(order, off));
        var ue = f.Inst.Ue4ssDst;
        Assert.Contains("EnableHotReloadSystem = 0", File.ReadAllText(Path.Combine(ue, "UE4SS-settings.ini")));
        Assert.True(File.Exists(Path.Combine(ue, "Mods", "Good", "Scripts", "main.lua")));
        Assert.False(Directory.Exists(Path.Combine(ue, "Mods", "Off")));
        Assert.True(File.Exists(Path.Combine(ue, "Mods", "Keybinds", "Scripts", "main.lua")));
        f.Inst.Uninstall();
        Assert.False(Directory.Exists(ue));
    }

    [Fact]
    public void ForeignDwmapiIsRefusedAndLeftAlone()
    {
        using var f = new Fake();
        var dst = Path.Combine(f.Game, "DuneSandbox", "Binaries", "Win64", "dwmapi.dll");
        File.WriteAllText(dst, "someone else's loader");
        var (order, off) = f.Mods();
        var err = f.Inst.Install(order, off);
        Assert.NotNull(err);
        Assert.Contains("WPS", err);
        Assert.Equal("someone else's loader", File.ReadAllText(dst));
        Assert.False(Directory.Exists(f.Inst.Ue4ssDst));
    }

    [Fact]
    public void SaveBackupIsMadeAndPrunedToFive()
    {
        using var f = new Fake();
        f.Dir.Write("cloud/12345/game.db", "save");
        var accountDir = Path.Combine(f.Paths.Saves, "12345");
        Directory.CreateDirectory(accountDir);
        for (int i = 1; i <= 6; i++) File.WriteAllText(Path.Combine(accountDir, $"game-2020010{i}-000000.db"), "old");
        var (order, off) = f.Mods();
        Assert.Null(f.Inst.Install(order, off));
        var files = Directory.GetFiles(accountDir, "game-*.db").Select(Path.GetFileName).OrderBy(n => n).ToList();
        Assert.Equal(5, files.Count);
        Assert.DoesNotContain("game-20200101-000000.db", files);
        Assert.DoesNotContain("game-20200102-000000.db", files);
        Assert.Contains(files, n => !n!.StartsWith("game-2020"));
    }

    [Fact]
    public void RestoreKeepsTheCurrentSaveFirst()
    {
        using var f = new Fake();
        f.Dir.Write("cloud/12345/game.db", "current");
        f.Dir.Write("root/saves/12345/game-20200101-000000.db", "older");
        var pick = f.Inst.Saves.List().Single();
        f.Inst.Saves.Restore(pick);
        Assert.Equal("older", File.ReadAllText(f.Dir.Sub("cloud", "12345", "game.db")));
        var kept = Directory.GetFiles(f.Dir.Sub("root", "saves", "12345"), "before-restore-*.db").Single();
        Assert.Equal("current", File.ReadAllText(kept));
    }
}
