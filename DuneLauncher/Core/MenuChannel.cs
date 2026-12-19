namespace DuneLauncher.Core;

public sealed record MenuSection(string Mod, string Title, IReadOnlyList<MenuItem> Items);

// The in-session menu channel: a key writes "<id> <command> [on|off]" to menu.cmd; the mods (ChoamTank handles
// "tank.*", DuneCheats "cheat.*") act on it and write "<id>|<result>" to menu-<Mod>.status. The items come from
// each enabled mod's menu.json. No drawing here; the window shows Sections and Results.
public sealed class MenuChannel
{
    readonly string dir;
    readonly object gate = new();
    readonly Dictionary<string, bool> on = new();
    readonly Dictionary<string, string> lastStatus = new();
    readonly List<string> results = new();
    readonly List<MenuSection> sections = new();
    readonly List<string> dropped = new();
    int nextId = 1;

    public MenuChannel(string dir, IEnumerable<ModInfo> enabledInOrder)
    {
        this.dir = dir;
        var keys = new Dictionary<string, string>();
        foreach (var mod in enabledInOrder)
        {
            if (mod.Menu == null) continue;
            // An item's own "section" overrides the menu's; consecutive items with the same title share a section.
            var groups = new List<(string Title, List<MenuItem> Items)>();
            foreach (var item in mod.Menu.Items)
            {
                if (keys.TryGetValue(item.Key, out var owner))
                {
                    dropped.Add($"{mod.DisplayName}: key {item.Key} ({item.Label}) dropped, already used by {owner}");
                    continue;
                }
                keys[item.Key] = mod.DisplayName;
                var title = item.Section ?? mod.Menu.Section;
                if (groups.Count == 0 || groups[^1].Title != title) groups.Add((title, new List<MenuItem>()));
                groups[^1].Items.Add(item);
            }
            foreach (var g in groups) sections.Add(new MenuSection(mod.Folder, g.Title, g.Items));
        }
    }

    public IReadOnlyList<MenuSection> Sections => sections;
    // Duplicate keys that were dropped, for the player to see.
    public IReadOnlyList<string> Dropped => dropped;

    public IReadOnlyList<string> LastResults(int count = 5)
    {
        lock (gate) return results.TakeLast(count).ToList();
    }

    public bool IsOn(string command)
    {
        lock (gate) return on.GetValueOrDefault(command);
    }

    public MenuItem? FindKey(string key) =>
        sections.SelectMany(s => s.Items).FirstOrDefault(i => i.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    public void Reset() => Send("0", "none");

    public void Press(MenuItem item)
    {
        lock (gate)
        {
            var arg = "";
            if (item.Toggle)
            {
                var now = !on.GetValueOrDefault(item.Command);
                on[item.Command] = now;
                arg = now ? "on" : "off";
            }
            Send(null, item.Command + (arg.Length > 0 ? " " + arg : ""));
            results.Add($"sent: {item.Label}{(arg.Length > 0 ? " " + arg.ToUpperInvariant() : "")}");
        }
    }

    void Send(string? id, string command)
    {
        // Write then move, so a mod never reads half a line.
        var tmp = Path.Combine(dir, "menu.cmd.tmp");
        File.WriteAllText(tmp, $"{id ?? (nextId++).ToString()} {command}");
        File.Move(tmp, Path.Combine(dir, "menu.cmd"), true);
    }

    // True when a new reply arrived.
    public bool Poll()
    {
        var changed = false;
        string[] files;
        try { files = Directory.GetFiles(dir, "menu-*.status"); } catch (IOException) { return false; }
        lock (gate)
            foreach (var f in files)
            {
                string text;
                try { text = File.ReadAllText(f); } catch (IOException) { continue; }
                if (lastStatus.GetValueOrDefault(f) == text) continue;
                lastStatus[f] = text;
                var bar = text.IndexOf('|');
                var mod = Path.GetFileNameWithoutExtension(f)["menu-".Length..];
                results.Add($"{mod}: {(bar >= 0 ? text[(bar + 1)..] : text)}");
                changed = true;
            }
        return changed;
    }
}
