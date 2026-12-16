// JanOS Run - starts "janos" for the JanOS scheduled tasks without any window.
// Windows opens a console (or a Windows Terminal tab) for powershell.exe even with -WindowStyle Hidden, so a task
// that starts PowerShell directly flashes a terminal at sign-in. This program has no window of its own and starts
// PowerShell with no console at all. It waits for it, so the task's result and time limit still mean something.
// It is compiled on the user's own PC from this file by the C# compiler that comes with Windows (.NET Framework 4).
// Usage: JanOSRun.exe <path to janos.ps1> [janos arguments...]
// C# 5 on purpose (the compiler in .NET Framework 4).
using System;
using System.Diagnostics;
using System.IO;
using System.Text;

static class JanOSRun
{
    static int Main(string[] args)
    {
        if (args.Length < 1 || !File.Exists(args[0])) { return 2; }
        var line = new StringBuilder("-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ");
        line.Append(Quote(args[0]));
        for (int i = 1; i < args.Length; i++) { line.Append(' ').Append(Quote(args[i])); }
        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        var psi = new ProcessStartInfo(ps, line.ToString());
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        try
        {
            using (var p = Process.Start(psi))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        catch { return 1; }
    }

    // Command-line quoting that powershell.exe reads back as the same argument.
    static string Quote(string s)
    {
        if (s.Length > 0 && s.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) { return s; }
        var b = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in s)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') { b.Append('\\', slashes * 2 + 1).Append('"'); }
            else { b.Append('\\', slashes).Append(c); }
            slashes = 0;
        }
        b.Append('\\', slashes * 2).Append('"');
        return b.ToString();
    }
}
