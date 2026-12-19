using DuneLauncher.Core;

namespace DuneLauncher;

// Headless mode: --list, --clean, --dry, --game "<dir>" (and a plain launch when only --game is given).
static class Cli
{
    public static int Run(string[] args, LoaderPaths paths)
    {
        var state = LoaderState.Load(paths.StateFile);
        var catalog = ModCatalog.Scan(paths.Mods, null);
        catalog = ModCatalog.Scan(paths.Mods, state.EnabledIds(catalog.Mods));

        if (args.Contains("--list")) return List(paths, catalog);

        string? gameDir = null;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--game") gameDir = args[i + 1];
        gameDir ??= state.GameDir is { } g && Installer.IsGameDir(g) ? g : Installer.FindGame();
        if (gameDir == null) return Fail("Dune: Awakening not found in any Steam library. Run with --game \"<folder holding DuneSandbox.exe>\".");

        var installer = new Installer(paths, gameDir, Console.WriteLine);
        if (args.Contains("--clean"))
        {
            var err = installer.Clean();
            if (err != null) return Fail(err);
            Console.WriteLine("clean: UE4SS removed from the game folder.");
            return 0;
        }

        var order = catalog.Order;
        var others = catalog.Mods.Where(m => !order.Contains(m)).ToList();
        if (args.Contains("--dry"))
        {
            var report = installer.Dry(order, others, out var error);
            if (error != null) return Fail(error);
            return report.ProxyPresent && report.ModsPresent && report.ProxyGoneAfter && report.Ue4ssDirGoneAfter ? 0 : 1;
        }

        var exit = installer.Run(order, others);
        if (exit != 0) Console.Error.WriteLine($"{Branding.ProductName}: session ended with code {exit}.");
        return exit;
    }

    static int List(LoaderPaths paths, CatalogResult catalog)
    {
        Console.WriteLine($"{Branding.ProductName} {Branding.Version}, mods in {paths.Mods}");
        foreach (var m in catalog.Mods)
        {
            var status = m.IsReady ? "Ready" : $"Blocked: {m.Reason}";
            var tick = m.Enabled ? "on " : "off";
            Console.WriteLine($"  [{tick}] {m.Folder} ({m.DisplayName} {m.Version}): {status}");
            foreach (var p in m.Problems) Console.WriteLine($"        problem: {p}");
        }
        Console.WriteLine("Load order: " + (catalog.Order.Count == 0 ? "(none)" : string.Join(", ", catalog.Order.Select(m => m.Folder))));
        var menu = new MenuChannel(Path.GetTempPath(), catalog.Order);
        foreach (var d in menu.Dropped) Console.WriteLine($"  problem: {d}");
        return 0;
    }

    static int Fail(string msg)
    {
        Console.Error.WriteLine(msg);
        return 1;
    }
}
