using System.Text;

namespace DuneLauncher.Core;

// UE4SS config files we edit.
public static class ModsTxt
{
    // Our mods go above the built-in Keybinds line, which UE4SS wants last. Player mods not enabled are set to 0.
    // Built-in entries and any other line stay as they are.
    public static List<string> Apply(IEnumerable<string> lines, IReadOnlyList<string> enabledInOrder, IEnumerable<string> disabledPlayer)
    {
        var result = lines.ToList();
        var ours = enabledInOrder.Concat(disabledPlayer).ToHashSet(StringComparer.OrdinalIgnoreCase);
        result.RemoveAll(l => ours.Contains(l.Split(':')[0].Trim()));

        var at = result.FindIndex(l => l.Contains("Built-in keybinds"));
        if (at < 0) at = result.FindIndex(l => l.Split(':')[0].Trim().Equals("Keybinds", StringComparison.OrdinalIgnoreCase));
        if (at < 0) at = result.Count;

        var add = enabledInOrder.Select(m => $"{m} : 1").Concat(disabledPlayer.Select(m => $"{m} : 0")).ToList();
        result.InsertRange(at, add);
        return result;
    }

    public static void Write(string path, IReadOnlyList<string> enabledInOrder, IEnumerable<string> disabledPlayer)
    {
        var lines = File.Exists(path) ? File.ReadAllLines(path) : Array.Empty<string>();
        File.WriteAllLines(path, Apply(lines, enabledInOrder, disabledPlayer), new UTF8Encoding(false));
    }
}

public static class IniFile
{
    public static void Set(string path, string key, string value)
    {
        var lines = File.ReadAllLines(path);
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].Split('=')[0].Trim() == key) lines[i] = $"{key} = {value}";
        File.WriteAllLines(path, lines, new UTF8Encoding(false));
    }
}
