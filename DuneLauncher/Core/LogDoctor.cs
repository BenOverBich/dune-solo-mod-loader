using System.Text.RegularExpressions;

namespace DuneLauncher.Core;

public sealed record LogFinding(string Mod, string File, int Line, string Message);

public sealed class LogReport
{
    public List<LogFinding> Errors { get; } = new();
    // Enabled mods that never show up in the log.
    public List<string> DidNotStart { get; } = new();
    public bool Clean => Errors.Count == 0 && DidNotStart.Count == 0;
}

// "Which mod is broken": reads a UE4SS.log (the live one during a session, or a saved one).
public static class LogDoctor
{
    static readonly Regex ScriptPath = new(@"Mods[\\/](?<mod>[^\\/\r\n]+)[\\/]Scripts[\\/](?<file>[^:\r\n]+?\.lua):(?<line>\d+)", RegexOptions.Compiled);

    public static string ReadLive(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            return sr.ReadToEnd();
        }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }

    // enabledFolders: folder names of the enabled mods, for the "did not start" check; null skips that check.
    public static LogReport Analyze(string text, IEnumerable<string>? enabledFolders = null)
    {
        var report = new LogReport();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (IsContinuation(line)) continue; // only a timestamped line starts an entry
            var followedByTrace = i + 1 < lines.Length && lines[i + 1].TrimStart().StartsWith("stack traceback:", StringComparison.Ordinal);
            var marked = line.Contains("LUA_ERR", StringComparison.Ordinal)
                || line.Contains("error", StringComparison.OrdinalIgnoreCase)
                || followedByTrace;
            if (!marked) continue;

            // The path is on this line or in the traceback lines (not timestamped) right under it.
            Match? hit = null;
            var inLine = false;
            for (int j = i; j < lines.Length && j <= i + 30; j++)
            {
                if (j > i && !IsContinuation(lines[j])) break;
                var m = ScriptPath.Match(lines[j]);
                if (m.Success) { hit = m; inLine = j == i; break; }
            }
            if (hit == null) continue;

            var mod = hit.Groups["mod"].Value;
            var lineNo = int.Parse(hit.Groups["line"].Value);
            if (!seen.Add($"{mod}|{lineNo}")) continue;

            var message = inLine ? line[(hit.Index + hit.Length)..].TrimStart(':', ' ', '\t') : "";
            if (message.Length == 0) message = line.Trim();
            if (message.Length > 200) message = message[..200];
            report.Errors.Add(new LogFinding(mod, hit.Groups["file"].Value, lineNo, message));
        }

        if (enabledFolders != null)
            foreach (var folder in enabledFolders)
                if (!text.Contains($"[{folder}]", StringComparison.OrdinalIgnoreCase)
                    && !text.Contains($@"Mods\{folder}", StringComparison.OrdinalIgnoreCase)
                    && !text.Contains($"Mods/{folder}", StringComparison.OrdinalIgnoreCase))
                    report.DidNotStart.Add(folder);
        return report;
    }

    // Traceback body lines are plain text, never a [timestamp].
    static bool IsContinuation(string line) => line.Length > 0 && line[0] != '[';
}
