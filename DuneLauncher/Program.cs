using System.Runtime.InteropServices;
using DuneLauncher.Core;
using Microsoft.Win32.SafeHandles;

namespace DuneLauncher;

static class Program
{
    static readonly string[] CliFlags = { "--clean", "--dry", "--game", "--list" };

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

    [STAThread]
    static int Main(string[] args)
    {
        var paths = LoaderPaths.Detect(AppContext.BaseDirectory);
        if (args.Any(a => CliFlags.Contains(a)))
        {
            AttachParentConsole();
            return Cli.Run(args, paths);
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(paths));
        return 0;
    }

    // A WinExe has no console of its own; show output in the one it was started from.
    static void AttachParentConsole()
    {
        // Redirected output (a pipe or file) keeps its handle and needs no console; check before attaching,
        // because attaching first lost all output under `> file` from cmd (newrig smoke test 12-17).
        var h = GetStdHandle(-11);
        if (h != IntPtr.Zero && h != new IntPtr(-1)) return;
        if (!AttachConsole(-1)) return;
        var con = CreateFile("CONOUT$", 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (con == new IntPtr(-1)) return;
        var writer = new StreamWriter(new FileStream(new SafeFileHandle(con, true), FileAccess.Write)) { AutoFlush = true };
        Console.SetOut(writer);
        Console.SetError(writer);
    }
}
