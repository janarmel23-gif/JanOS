// JanOS Protect - the shield, as a small native program (a few MB of memory, no CPU while nothing happens).
// It is compiled on the user's own PC from this file by the C# compiler that comes with Windows (.NET Framework 4),
// so nothing prebuilt is shipped. It does what src\protect.ps1 Invoke-ProtectWatch does:
//   - watches Downloads, the Desktop and the Startup folder for new or changed programs
//   - a program whose SHA-256 is in the signature list goes to the Recycle Bin, with a notice
//   - a program dressed up as a document, a hidden reversed character, a new program in Startup or in the Run key:
//     a warning, noted with its SHA-256 in suspicious.log
// Notices are shown by "janos protect notify", so this program has no user interface of its own.
// Usage: JanOSProtect.exe <protect folder> <rules file> [<rules file> ...] -janos <path to janos.ps1> [-watch <folder>]...
// (-watch replaces the usual folders; the tests use it)
// C# 5 on purpose (the compiler in .NET Framework 4).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

static class JanOSProtect
{
    static readonly string[] Risky = { ".exe", ".msi", ".msix", ".appx", ".dll", ".scr", ".com", ".pif", ".bat", ".cmd", ".ps1", ".vbs", ".vbe",
        ".js", ".jse", ".wsf", ".hta", ".lnk", ".jar", ".reg", ".zip", ".7z", ".rar", ".iso", ".img", ".vhd", ".docm", ".xlsm", ".pptm" };
    static readonly Regex Disguised = new Regex(@"\.(pdf|docx?|xlsx?|pptx?|txt|rtf|jpe?g|png|gif|mp3|mp4|mov|zip)\s*\.(exe|scr|com|pif|bat|cmd|js|jse|vbs|vbe|hta|wsf|ps1|lnk)$", RegexOptions.IgnoreCase);
    const long MaxBytes = 300L * 1024 * 1024;

    static string dir, log, suspectLog, janos, startup;
    static string[] ruleFiles;
    static Dictionary<string, string> sigs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, DateTime> pending = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static readonly object gate = new object();
    static DateTime rulesTime = DateTime.MinValue;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
    [DllImport("kernel32.dll")]
    static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

    static int Main(string[] args)
    {
        var rules = new List<string>();
        var only = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "-janos" && i + 1 < args.Length) { janos = args[++i]; }
            else if (args[i] == "-watch" && i + 1 < args.Length) { only.Add(args[++i]); }
            else if (dir == null) { dir = args[i]; }
            else { rules.Add(args[i]); }
        }
        if (dir == null || rules.Count == 0) { return 2; }
        bool created;
        var single = new Mutex(true, only.Count > 0 ? "Local\\JanOSProtectTest" : "Local\\JanOSProtect", out created);
        if (!created) { return 0; }   // already running for this user
        ruleFiles = rules.ToArray();
        Directory.CreateDirectory(dir);
        log = Path.Combine(dir, "protect.log");
        suspectLog = Path.Combine(dir, "suspicious.log");
        startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        LoadRules();
        Log("watch started (native); signatures: " + sigs.Count + " known files");

        var folders = new List<string>();
        string downloads = KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B"));
        var wanted = only.Count > 0 ? only.ToArray() : new[] { downloads, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), startup };
        foreach (var f in wanted)
        {
            if (!string.IsNullOrEmpty(f) && Directory.Exists(f) && !folders.Contains(f)) { folders.Add(f); }
        }
        var watchers = new List<FileSystemWatcher>();
        foreach (var f in folders)
        {
            var w = new FileSystemWatcher(f);
            w.IncludeSubdirectories = !string.Equals(f, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), StringComparison.OrdinalIgnoreCase);
            w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
            w.InternalBufferSize = 16384;
            w.Created += OnChange; w.Changed += OnChange;
            w.Renamed += delegate (object s, RenamedEventArgs e) { Queue(e.FullPath); };
            w.EnableRaisingEvents = true;
            watchers.Add(w);
        }
        var run = RunKey();
        int tick = 0;
        Trim();
        while (true)
        {
            Thread.Sleep(1000);
            tick++;
            List<string> ready = new List<string>();
            lock (gate)
            {
                foreach (var kv in pending) { if ((DateTime.UtcNow - kv.Value).TotalSeconds >= 2) { ready.Add(kv.Key); } }
                foreach (var p in ready) { pending.Remove(p); }
            }
            foreach (var p in ready) { try { Check(p); } catch (Exception ex) { Log("error on " + p + " : " + ex.Message); } }
            if (ready.Count > 0) { Trim(); }
            if (tick % 60 == 0)
            {
                var now = RunKey();
                foreach (var kv in now)
                {
                    string old;
                    if (!run.TryGetValue(kv.Key, out old) || old != kv.Value)
                    {
                        Log("SUSPICIOUS new sign-in program '" + kv.Key + "' : " + kv.Value);
                        Append(suspectLog, "- new sign-in program (Run key) '" + kv.Key + "' : " + kv.Value);
                        Notify("JanOS Protect: new sign-in program", "\"" + kv.Key + "\" was set to start when you sign in. If you did not install something just now, check it in Task Manager > Startup apps.");
                    }
                }
                run = now;
                if (NewestRulesTime() != rulesTime) { LoadRules(); Log("signatures reloaded: " + sigs.Count + " known files"); }
            }
        }
    }

    static void OnChange(object s, FileSystemEventArgs e) { Queue(e.FullPath); }

    static void Queue(string path)
    {
        if (string.IsNullOrEmpty(path)) { return; }
        if (!IsRisky(path) && Reason(path) == null) { return; }
        lock (gate) { pending[path] = DateTime.UtcNow; }
    }

    static bool IsRisky(string path)
    {
        string ext = Path.GetExtension(path);
        foreach (var r in Risky) { if (string.Equals(ext, r, StringComparison.OrdinalIgnoreCase)) { return true; } }
        return false;
    }

    static string Reason(string path)
    {
        string name = Path.GetFileName(path);
        if (name.IndexOf('\u202E') >= 0) { return "its name hides a reversed character, to look like another file type"; }
        if (Disguised.IsMatch(name)) { return "a program named like a document or picture"; }
        if (startup != null && path.StartsWith(startup, StringComparison.OrdinalIgnoreCase) && IsRisky(path)) { return "a new program set to start when you sign in"; }
        return null;
    }

    static void Check(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) { return; }
        string hash = null;
        if (IsRisky(path) && fi.Length <= MaxBytes) { hash = Sha256(path); }
        string hit;
        if (hash != null && sigs.TryGetValue(hash, out hit))
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                Log("BLOCKED " + hit + " : " + path + " (moved to the Recycle Bin)");
                Notify("JanOS Protect blocked a file", "\"" + fi.Name + "\" is known malware (" + hit + "). It was moved to the Recycle Bin. Empty the Recycle Bin to delete it.");
            }
            catch (Exception ex)
            {
                Log("FOUND " + hit + " : " + path + " (could not move it: " + ex.Message + ")");
                Notify("JanOS Protect found malware", "\"" + fi.Name + "\" is known malware (" + hit + "). It could not be moved; delete it yourself.");
            }
            return;
        }
        string why = Reason(path);
        if (why != null && warned.Add(path))
        {
            Append(suspectLog, (hash ?? "") + " " + why + " : " + path);
            Log("SUSPICIOUS " + why + " : " + path);
            Notify("JanOS Protect: be careful", "\"" + fi.Name + "\" looks suspicious: " + why + ". Do not open it unless you know where it came from.");
        }
    }

    static string Sha256(string path)
    {
        try
        {
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536))
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "");
            }
        }
        catch { return null; }   // still being written, or locked
    }

    // The newest valid list wins, like Get-ProtectRules. Only well-formed entries are read.
    static void LoadRules()
    {
        var best = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Version bestVersion = new Version(0, 0);
        var entry = new Regex("\"name\"\\s*:\\s*\"([^\"]*)\"\\s*,\\s*\"sha256\"\\s*:\\s*\"([0-9A-Fa-f]{64})\"|\"sha256\"\\s*:\\s*\"([0-9A-Fa-f]{64})\"\\s*,\\s*\"name\"\\s*:\\s*\"([^\"]*)\"");
        foreach (var f in ruleFiles)
        {
            try
            {
                if (!File.Exists(f)) { continue; }
                string json = File.ReadAllText(f);
                var vm = Regex.Match(json, "\"version\"\\s*:\\s*\"([0-9.]+)\"");
                Version v;
                if (!vm.Success || !Version.TryParse(vm.Groups[1].Value, out v) || v <= bestVersion) { continue; }
                var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match m in entry.Matches(json))
                {
                    if (m.Groups[2].Success) { found[m.Groups[2].Value] = m.Groups[1].Value; }
                    else { found[m.Groups[3].Value] = m.Groups[4].Value; }
                }
                best = found; bestVersion = v;
            }
            catch { }
        }
        sigs = best;
        rulesTime = NewestRulesTime();
    }

    static DateTime NewestRulesTime()
    {
        DateTime t = DateTime.MinValue;
        foreach (var f in ruleFiles) { try { if (File.Exists(f)) { var w = File.GetLastWriteTimeUtc(f); if (w > t) { t = w; } } } catch { } }
        return t;
    }

    static Dictionary<string, string> RunKey()
    {
        var h = new Dictionary<string, string>();
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (k != null) { foreach (var n in k.GetValueNames()) { h[n] = Convert.ToString(k.GetValue(n)); } }
            }
        }
        catch { }
        return h;
    }

    static string KnownFolder(Guid id)
    {
        IntPtr p;
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out p) != 0) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); }
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }

    // A notice through "janos protect notify": a short hidden PowerShell, only when something was found.
    static void Notify(string title, string text)
    {
        if (string.IsNullOrEmpty(janos) || !File.Exists(janos)) { return; }
        try
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File \"" + janos + "\" protect notify " + Quote(title) + " " + Quote(text));
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            Process.Start(psi);
        }
        catch { }
    }

    static string Quote(string s) { return "\"" + s.Replace("\"", "'") + "\""; }

    static void Log(string m) { Append(log, m); }

    static void Append(string file, string m)
    {
        try { File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + m + "\r\n", new UTF8Encoding(false)); } catch { }
    }

    // Gives back memory it does not need between events.
    static void Trim()
    {
        GC.Collect();
        try { SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1)); } catch { }
    }
}
