namespace DuneLauncher.Core;

// Where everything lives. Release: next to the exe (the loader root). Dev: when a parent folder holds mod/ and
// third_party/, the exe runs from the repo and uses its folders instead.
public sealed class LoaderPaths
{
    public string Root { get; }
    public bool IsDev { get; }
    public string Ue4ssPristine { get; }
    public string Mods { get; }
    public string Saves { get; }
    public string Logs { get; }
    public string State { get; }
    public string Stage => Path.Combine(State, "ue4ss");
    public string StateFile => Path.Combine(State, "loader.json");
    // Dev checkouts only: the release zip ships no tools/ (its scripts were checked when the zip was built).
    public string? CheckLua { get; }

    LoaderPaths(string root, bool dev)
    {
        Root = root;
        IsDev = dev;
        if (dev)
        {
            Ue4ssPristine = Path.Combine(root, "third_party", "ue4ss");
            Mods = Path.Combine(root, "mod");
            Saves = Path.Combine(root, "stage", "saves");
            Logs = Path.Combine(root, "logs");
            State = Path.Combine(root, "stage", "loader");
            var check = Path.Combine(root, "tools", "check_lua.py");
            CheckLua = File.Exists(check) ? check : null;
        }
        else
        {
            Ue4ssPristine = Path.Combine(root, "ue4ss");
            Mods = Path.Combine(root, "Mods");
            Saves = Path.Combine(root, "saves");
            Logs = Path.Combine(root, "logs");
            State = Path.Combine(root, "state");
        }
    }

    public static LoaderPaths ForRoot(string root) => new(Path.GetFullPath(root), false);
    public static LoaderPaths ForRepo(string repo) => new(Path.GetFullPath(repo), true);

    public static LoaderPaths Detect(string baseDir)
    {
        var dir = new DirectoryInfo(baseDir);
        for (var d = dir; d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "mod")) && Directory.Exists(Path.Combine(d.FullName, "third_party")))
                return ForRepo(d.FullName);
        return ForRoot(baseDir);
    }

    public string ProxySource => Path.Combine(Ue4ssPristine, "dwmapi.dll");
    public string PristineUe4ssDir => Path.Combine(Ue4ssPristine, "ue4ss");
}
