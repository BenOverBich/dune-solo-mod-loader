using System.Text.Json;

namespace DuneLauncher.Core;

public enum ModStatus { Ready, Blocked }

public sealed record ModRequire(string Id, string? Version, string? MinVersion);
public sealed record MenuItem(string Key, string Label, string Command, bool Toggle, string? Section = null);
public sealed record MenuDef(string Section, IReadOnlyList<MenuItem> Items, string? MustLoad);

public sealed class ModInfo
{
    public required string Folder { get; init; }
    public required string Path { get; init; }
    public required string Id { get; init; }
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public string Type { get; init; } = "lua";
    public IReadOnlyList<ModRequire> Requires { get; init; } = Array.Empty<ModRequire>();
    public IReadOnlyList<string> LoadBefore { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> LoadAfter { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Conflicts { get; init; } = Array.Empty<string>();
    public MenuDef? Menu { get; init; }
    public List<string> Problems { get; } = new();
    public ModStatus Status { get; set; } = ModStatus.Ready;
    public string Reason { get; set; } = "";
    public bool Enabled { get; set; }

    public bool IsReady => Status == ModStatus.Ready;
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Folder : Name;
}

public sealed class CatalogResult
{
    public required IReadOnlyList<ModInfo> Mods { get; init; }
    // Enabled Ready mods in load order.
    public required IReadOnlyList<ModInfo> Order { get; init; }
}

public static class ModCatalog
{
    // Both are provided by this loader, so a WPS mod that requires them is fine.
    static readonly string[] Provided = { "wps-launcher", "ue4ss" };

    static readonly JsonDocumentOptions Lenient = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    // enabled: ids the player ticked; null means every mod. Status (conflicts, cycles) is judged against it.
    public static CatalogResult Scan(string modsDir, ISet<string>? enabled = null)
    {
        var mods = new List<ModInfo>();
        if (Directory.Exists(modsDir))
        {
            var dirs = Directory.GetDirectories(modsDir).OrderBy(d => System.IO.Path.GetFileName(d), StringComparer.OrdinalIgnoreCase);
            foreach (var dir in dirs) mods.Add(Load(dir));
        }
        return Evaluate(mods, enabled);
    }

    public static CatalogResult Evaluate(IReadOnlyList<ModInfo> mods, ISet<string>? enabled)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mods)
        {
            if (m.IsReady && !ids.Add(m.Id)) Block(m, $"another mod already uses the id {m.Id}");
            else if (!m.IsReady) ids.Add(m.Id);
        }
        foreach (var m in mods)
        {
            if (!m.IsReady) continue;
            foreach (var r in m.Requires)
            {
                if (Provided.Contains(r.Id, StringComparer.OrdinalIgnoreCase)) continue;
                if (!ids.Contains(r.Id)) { Block(m, $"requires {r.Id}, which is not installed"); break; }
            }
        }

        bool On(ModInfo m) => m.IsReady && (enabled == null || enabled.Contains(m.Id));
        foreach (var m in mods) m.Enabled = enabled == null || enabled.Contains(m.Id);

        IReadOnlyList<ModInfo> order = Array.Empty<ModInfo>();
        for (bool changed = true; changed;)
        {
            changed = false;
            var active = mods.Where(On).ToList();

            foreach (var m in active.Where(On).ToList())
            {
                if (!m.IsReady) continue;
                var other = active.FirstOrDefault(o => o != m && o.IsReady && On(o) && Clashes(m, o) && string.Compare(o.Folder, m.Folder, StringComparison.OrdinalIgnoreCase) < 0);
                if (other != null) { Block(m, $"conflicts with {other.DisplayName}"); changed = true; }
            }

            foreach (var m in mods.Where(On).ToList())
            {
                foreach (var r in m.Requires)
                {
                    if (Provided.Contains(r.Id, StringComparer.OrdinalIgnoreCase)) continue;
                    var dep = mods.FirstOrDefault(o => string.Equals(o.Id, r.Id, StringComparison.OrdinalIgnoreCase));
                    if (dep != null && !On(dep))
                    {
                        Block(m, dep.IsReady ? $"requires {dep.DisplayName}, which is turned off" : $"requires {dep.DisplayName}, which is blocked");
                        changed = true;
                        break;
                    }
                }
            }
            if (changed) continue;

            var sorted = LoadOrder.Sort(mods.Where(On).ToList());
            order = sorted.Order;
            foreach (var m in sorted.Cyclic)
            {
                Block(m, "load order cycle with " + string.Join(", ", sorted.Cyclic.Where(c => c != m).Select(c => c.DisplayName)));
                changed = true;
            }
        }
        return new CatalogResult { Mods = mods, Order = order };
    }

    static bool Clashes(ModInfo a, ModInfo b) =>
        a.Conflicts.Contains(b.Id, StringComparer.OrdinalIgnoreCase) || b.Conflicts.Contains(a.Id, StringComparer.OrdinalIgnoreCase);

    static void Block(ModInfo m, string reason)
    {
        m.Status = ModStatus.Blocked;
        m.Reason = reason;
    }

    public static ModInfo Load(string dir)
    {
        var folder = System.IO.Path.GetFileName(dir);
        string id = folder, name = "", version = "", author = "", desc = "", type = "lua";
        var requires = new List<ModRequire>();
        List<string> before = new(), after = new(), conflicts = new();
        var problems = new List<string>();
        string? blocked = null;

        var json = System.IO.Path.Combine(dir, "mod.json");
        if (File.Exists(json))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(json), Lenient);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new JsonException("not an object");
                id = Str(root, "id") is { Length: > 0 } s ? s : folder;
                name = Str(root, "name"); version = Str(root, "version"); author = Str(root, "author");
                desc = Str(root, "description");
                if (Str(root, "type") is { Length: > 0 } t) type = t;
                before = StrList(root, "loadBefore"); after = StrList(root, "loadAfter"); conflicts = StrList(root, "conflicts");
                if (root.TryGetProperty("requires", out var req) && req.ValueKind == JsonValueKind.Array)
                    foreach (var r in req.EnumerateArray())
                    {
                        if (r.ValueKind == JsonValueKind.String) requires.Add(new ModRequire(r.GetString()!, null, null));
                        else if (r.ValueKind == JsonValueKind.Object && Str(r, "id") is { Length: > 0 } rid)
                            requires.Add(new ModRequire(rid, NullIfEmpty(Str(r, "version")), NullIfEmpty(Str(r, "minVersion"))));
                    }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                blocked = $"mod.json is not valid ({e.Message})";
            }
        }

        MenuDef? menu = null;
        var menuFile = System.IO.Path.Combine(dir, "menu.json");
        if (File.Exists(menuFile))
        {
            try { menu = ParseMenu(File.ReadAllText(menuFile), name is { Length: > 0 } ? name : folder, problems); }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            { problems.Add($"menu.json is not valid ({e.Message}); this mod gets no menu buttons"); }
        }

        var mod = new ModInfo
        {
            Folder = folder, Path = dir, Id = id, Name = name, Version = version, Author = author, Description = desc,
            Type = type, Requires = requires, LoadBefore = before, LoadAfter = after, Conflicts = conflicts, Menu = menu,
        };
        mod.Problems.AddRange(problems);

        if (blocked != null) Block(mod, blocked);
        else if (!string.Equals(type, "lua", StringComparison.OrdinalIgnoreCase))
            Block(mod, $"type \"{type}\" needs WPS's native framework or pak loading, not supported");
        else if (!File.Exists(System.IO.Path.Combine(dir, "Scripts", "main.lua")))
            Block(mod, "no Scripts\\main.lua");
        return mod;
    }

    public static MenuDef ParseMenu(string text, string defaultSection, List<string>? problems = null)
    {
        using var doc = JsonDocument.Parse(text, Lenient);
        var root = doc.RootElement;
        var items = new List<MenuItem>();
        if (root.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var it in arr.EnumerateArray())
            {
                var key = Str(it, "key"); var command = Str(it, "command");
                if (key.Length == 0 || command.Length == 0)
                {
                    problems?.Add("a menu item without key or command was skipped");
                    continue;
                }
                var label = Str(it, "label");
                var toggle = it.TryGetProperty("toggle", out var tg) && tg.ValueKind == JsonValueKind.True;
                items.Add(new MenuItem(key.ToUpperInvariant(), label.Length > 0 ? label : command, command, toggle, NullIfEmpty(Str(it, "section"))));
            }
        var section = Str(root, "section");
        return new MenuDef(section.Length > 0 ? section : defaultSection, items, NullIfEmpty(Str(root, "mustLoad")));
    }

    static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    static string Str(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        };
    }

    static List<string> StrList(JsonElement el, string prop)
    {
        var list = new List<string>();
        if (el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Array)
            foreach (var x in v.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String && x.GetString() is { Length: > 0 } s) list.Add(s);
        return list;
    }
}
