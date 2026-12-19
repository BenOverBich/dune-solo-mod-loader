using System.Text.Json;
using System.Text.Json.Nodes;

namespace DuneLauncher.Core;

// state/loader.json: which mods are ticked, and the window position.
public sealed class LoaderState
{
    public Dictionary<string, bool> Enabled { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? GameDir { get; set; }
    public int X { get; set; } = -1;
    public int Y { get; set; } = -1;
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static LoaderState Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<LoaderState>(File.ReadAllText(path), Options);
                if (s != null)
                {
                    s.Enabled = new Dictionary<string, bool>(s.Enabled, StringComparer.OrdinalIgnoreCase);
                    return s;
                }
            }
        }
        catch (Exception e) when (e is JsonException or IOException) { }
        return new LoaderState();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }

    // A mod seen for the first time is ticked: the player put it in the folder on purpose.
    public HashSet<string> EnabledIds(IEnumerable<ModInfo> mods) =>
        mods.Where(m => !Enabled.TryGetValue(m.Id, out var on) || on).Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
