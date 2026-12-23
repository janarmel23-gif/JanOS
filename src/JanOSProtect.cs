// JanOS Protect - the shield, as a small native program (a few MB of memory, no CPU while nothing happens).
// It is compiled on the user's own PC from this file by the C# compiler that comes with Windows (.NET Framework 4),
// so nothing prebuilt is shipped. It does what src\protect.ps1 Invoke-ProtectWatch does:
//   - watches Downloads, the Desktop and the Startup folders for new or changed programs
//   - a program whose SHA-256 is in the signature list goes to JanOS's quarantine (or the Recycle Bin), with a notice
//   - a program from the internet or from a USB drive is also shown to Microsoft Defender's scanner; what it calls
//     malware goes to the Recycle Bin too
//   - a program dressed up as a document (by its name, by what is in it, or inside a ZIP), a hidden reversed character,
//     a script or shortcut that switches protection off or runs something from the internet, a new program set to start
//     at sign-in, a changed hosts file: a warning, noted in suspicious.log
//   - a drive that is plugged in: its programs are checked the same way
// It waits for Windows to say that something changed (files, registry, drives); it never asks over and over.
// Notices are shown by "janos protect notify", so this program has no user interface of its own.
// Usage: JanOSProtect.exe <protect folder> <rules file> [<rules file> ...] -janos <path to janos.ps1>
//   -key <file> -signed <rules file>   a downloaded list, used only while its .sig is right for the key
//   -check <file>      looks at one file and writes what it found; nothing is moved
//   -scan [-dry]       looks once at all programs in the watched folders, writes the numbers; -dry moves and notes nothing
//   -watch <folder>, -signin <key under HKCU>, -hosts <file>, -defender <program>   replace the usual ones, for the tests
// C# 5 on purpose (the compiler in .NET Framework 4).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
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
    static readonly string[] Papers = { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".rtf", ".jpg", ".jpeg", ".png", ".gif", ".mp3", ".mp4", ".mov" };
    static readonly string[] Scripts = { ".bat", ".cmd", ".ps1", ".vbs", ".js", ".wsf", ".hta" };
    const long MaxBytes = 300L * 1024 * 1024;
    // what a script says when it means harm, in plain words: this program only looks for them, it never runs them
    static readonly Regex Disarms = new Regex(@"set-mppreference[^\r\n]{0,200}-disable(realtime|behavior|ioav|script)\w*\s+(\$true|1)|add-mppreference[^\r\n]{0,80}-exclusion|disableantispyware", RegexOptions.IgnoreCase);
    static readonly Regex Backups = new Regex(@"vssadmin(\.exe)?\s+delete\s+shadows|wmic\s+shadowcopy\s+delete|bcdedit[^\r\n]{0,80}recoveryenabled\s+no", RegexOptions.IgnoreCase);
    static readonly Regex Fetches = new Regex(@"\b(iex|invoke-expression)\b[^\r\n]{0,160}(downloadstring|invoke-webrequest|invoke-restmethod|\birm\b|\biwr\b)|(downloadstring|invoke-webrequest|invoke-restmethod|\birm\b|\biwr\b)[^\r\n]{0,200}\|\s*(iex|invoke-expression)\b|mshta(\.exe)?[\s""']+https?:|powershell[^\r\n]{0,200}\s[-/]e(nc|ncodedcommand)?\s+[a-z0-9+/=]{80,}", RegexOptions.IgnoreCase);

    static string keyFile, signedFile;          // the downloaded list counts only with a right signature
    static string dir, log, suspectLog, janos, startup, allStartup, allowFile, signinFile, defender, hosts, testKey;
    static bool dry, testing, rulesDirty, hostsDirty, defenderSilent;
    static HashSet<string> allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase), hostLines;
    static readonly HashSet<string> drives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);     // plugged in while this runs
    static Mutex single;                        // kept here: a local one is cleaned up while the program runs, and a second shield could start
    static readonly AutoResetEvent wake = new AutoResetEvent(false);
    static string[] ruleFiles;
    static Dictionary<string, string> sigs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, DateTime> pending = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static readonly object gate = new object();

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
    [DllImport("kernel32.dll")]
    static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

    static int Main(string[] args)
    {
        var rules = new List<string>();
        var only = new List<string>();
        string check = null;
        bool scan = false;
        for (int i = 0; i < args.Length; i++)
        {
            bool more = i + 1 < args.Length;
            if (args[i] == "-janos" && more) { janos = args[++i]; }
            else if (args[i] == "-watch" && more) { only.Add(args[++i]); }
            else if (args[i] == "-check" && more) { check = args[++i]; }
            else if (args[i] == "-signin" && more) { testKey = args[++i]; }
            else if (args[i] == "-hosts" && more) { hosts = args[++i]; }
            else if (args[i] == "-defender" && more) { defender = args[++i]; }
            else if (args[i] == "-key" && more) { keyFile = args[++i]; }
            else if (args[i] == "-signed" && more) { signedFile = args[++i]; rules.Add(signedFile); }
            else if (args[i] == "-scan") { scan = true; }
            else if (args[i] == "-dry") { dry = true; }
            else if (dir == null) { dir = args[i]; }
            else { rules.Add(args[i]); }
        }
        if (dir == null || rules.Count == 0) { return 2; }
        testing = only.Count > 0;
        ruleFiles = rules.ToArray();
        Directory.CreateDirectory(dir);
        log = Path.Combine(dir, "protect.log");
        suspectLog = Path.Combine(dir, "suspicious.log");
        allowFile = Path.Combine(dir, "allowed.txt");
        signinFile = Path.Combine(dir, "signin.txt");
        startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        allStartup = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
        if (hosts == null && !testing) { hosts = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts"); }
        if (defender == null && !testing) { defender = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe"); }
        LoadRules();
        LoadWarned();
        if (check != null)
        {
            var f = Inspect(Path.GetFullPath(check), true);
            Console.Out.WriteLine(f.State + "\t" + f.Why + "\t" + f.Hash);
            return f.State == "malware" ? 3 : f.State == "suspicious" ? 4 : f.State == "missing" ? 2 : 0;
        }
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var folders = new List<string>();
        foreach (var f in testing ? only.ToArray() : new[] { KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B")), desktop, startup, allStartup })
        {
            if (!string.IsNullOrEmpty(f) && Directory.Exists(f) && !folders.Contains(f)) { folders.Add(f); }
        }
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        if (scan) { return Scan(folders, desktop); }

        bool created;
        single = new Mutex(true, testing ? "Local\\JanOSProtectTest" : "Local\\JanOSProtect", out created);
        if (!created) { return 0; }   // already running for this user
        var watchers = new List<FileSystemWatcher>();
        foreach (var f in folders)
        {
            var w = new FileSystemWatcher(f);
            w.IncludeSubdirectories = !string.Equals(f, desktop, StringComparison.OrdinalIgnoreCase);
            w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
            w.InternalBufferSize = 32768;
            w.Created += OnChange; w.Changed += OnChange;
            w.Renamed += delegate (object s, RenamedEventArgs e) { Queue(e.FullPath); };
            w.Error += delegate (object s, ErrorEventArgs e) { Log("too many changes at once in " + ((FileSystemWatcher)s).Path + "; the daily scan looks at the rest"); };
            w.EnableRaisingEvents = true;
            watchers.Add(w);
        }
        // a new signature list, or a file the user allowed
        Watch(watchers, dir, "rules.json", delegate { rulesDirty = true; });
        Watch(watchers, dir, "allowed.txt", delegate { rulesDirty = true; });
        if (hosts != null && File.Exists(hosts)) { hostLines = HostLines(); Watch(watchers, Path.GetDirectoryName(hosts), Path.GetFileName(hosts), delegate { hostsDirty = true; }); }
        var waits = new List<WaitHandle> { wake };
        var keys = OpenKeys(waits);
        SignIn();
        if (!testing) { new Thread(DriveWindow) { IsBackground = true, Name = "Drives" }.Start(); }
        Log("watch started (native); signatures: " + sigs.Count + " known files");
        Trim();
        while (true)
        {
            bool busy;
            lock (gate) { busy = pending.Count > 0 || rulesDirty || hostsDirty; }
            int got = WaitHandle.WaitAny(waits.ToArray(), busy ? 500 : Timeout.Infinite);
            if (got > 0 && got != WaitHandle.WaitTimeout) { Listen(keys[got - 1], waits[got]); Thread.Sleep(300); SignIn(); Trim(); }
            var ready = new List<string>();
            lock (gate)
            {
                foreach (var kv in pending) { if ((DateTime.UtcNow - kv.Value).TotalSeconds >= 2) { ready.Add(kv.Key); } }
                foreach (var p in ready) { pending.Remove(p); }
            }
            foreach (var p in ready) { try { Check(p); } catch (Exception ex) { Log("error on " + p + " : " + ex.Message); } }
            if (rulesDirty) { rulesDirty = false; Thread.Sleep(300); LoadRules(); Log("signatures loaded again: " + sigs.Count + " known files, " + allowed.Count + " allowed"); }
            if (hostsDirty) { hostsDirty = false; Thread.Sleep(300); Hosts(); }
            if (ready.Count > 0) { Trim(); }
        }
    }

    static void Watch(List<FileSystemWatcher> all, string folder, string name, Action changed)
    {
        try
        {
            var w = new FileSystemWatcher(folder, name);
            w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
            FileSystemEventHandler on = delegate { changed(); wake.Set(); };
            w.Changed += on; w.Created += on;
            w.Renamed += delegate { changed(); wake.Set(); };
            w.EnableRaisingEvents = true;
            all.Add(w);
        }
        catch (Exception ex) { Log("cannot watch " + Path.Combine(folder, name) + " : " + ex.Message); }
    }

    static void OnChange(object s, FileSystemEventArgs e) { Queue(e.FullPath); }

    static void Queue(string path)
    {
        if (string.IsNullOrEmpty(path)) { return; }
        if (!IsRisky(path) && !Is(path, Papers) && Reason(path) == null) { return; }
        bool first;
        lock (gate) { first = pending.Count == 0; pending[path] = DateTime.UtcNow; }
        if (first) { wake.Set(); }
    }

    // ---------------------------------------------------------------- all programs once
    static int Scan(List<string> folders, string desktop)
    {
        int n = 0, bad = 0, odd = 0;
        foreach (var f in folders)
        {
            foreach (var p in Files(f, string.Equals(f, desktop, StringComparison.OrdinalIgnoreCase) ? 0 : 40))
            {
                if (!IsRisky(p) && !Is(p, Papers)) { continue; }
                if (IsRisky(p)) { n++; }
                try
                {
                    string r = dry ? Inspect(p, false).State : Check(p);
                    if (r == "malware") { bad++; } else if (r == "suspicious") { odd++; }
                    if (dry && r != "clean") { Console.Out.WriteLine(r + "\t" + Inspect(p, false).Why + "\t" + p); }
                }
                catch (Exception ex) { if (!dry) { Log("error on " + p + " : " + ex.Message); } }
            }
        }
        Console.Out.WriteLine("checked=" + n + " blocked=" + bad + " suspicious=" + odd);
        return 0;
    }

    // files under a folder; links to other places are not followed
    static IEnumerable<string> Files(string folder, int deep)
    {
        string[] l;
        try { l = Directory.GetFiles(folder); } catch { yield break; }
        foreach (var f in l) { yield return f; }
        if (deep <= 0) { yield break; }
        try { l = Directory.GetDirectories(folder); } catch { yield break; }
        foreach (var d in l)
        {
            bool link;
            try { link = (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0 && d.IndexOf("OneDrive", StringComparison.OrdinalIgnoreCase) < 0; } catch { continue; }
            if (link) { continue; }
            foreach (var f in Files(d, deep - 1)) { yield return f; }
        }
    }

    static bool Is(string path, string[] kinds)
    {
        string ext = Path.GetExtension(path);
        foreach (var r in kinds) { if (string.Equals(ext, r, StringComparison.OrdinalIgnoreCase)) { return true; } }
        return false;
    }

    static bool IsRisky(string path) { return Is(path, Risky); }

    static string Reason(string path)
    {
        string name = Path.GetFileName(path);
        if (name.IndexOf('\u202E') >= 0) { return "its name hides a reversed character, to look like another file type"; }
        if (Disguised.IsMatch(name)) { return "a program named like a document or picture"; }
        if (IsRisky(path) && (Under(path, startup) || Under(path, allStartup))) { return "a new program set to start when you sign in"; }
        return null;
    }

    static bool Under(string path, string folder) { return !string.IsNullOrEmpty(folder) && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }

    // ---------------------------------------------------------------- one file
    class Finding { public string State = "clean", Why = "", Hash = ""; }

    static Finding Inspect(string path, bool always)
    {
        var r = new Finding();
        var fi = new FileInfo(path);
        if (!fi.Exists) { r.State = "missing"; return r; }
        bool risky = IsRisky(path);
        if ((risky || always) && fi.Length <= MaxBytes) { r.Hash = Sha256(path) ?? ""; }
        if (r.Hash.Length > 0 && allowed.Contains(r.Hash)) { r.State = "allowed"; return r; }
        string hit;
        if (r.Hash.Length > 0 && sigs.TryGetValue(r.Hash, out hit)) { r.State = "malware"; r.Why = hit; return r; }
        // Defender's real-time protection sees every file already; the ones from outside are shown to its full scanner
        bool outside = risky && FromOutside(path);
        if ((always || (outside && !dry)) && (hit = AskDefender(path)) != null) { r.State = "malware"; r.Why = hit + ", Microsoft Defender"; return r; }
        string why = Reason(path) ?? Inside(path, outside);
        if (why != null)
        {
            r.State = "suspicious"; r.Why = why;
            if (r.Hash.Length == 0 && fi.Length <= MaxBytes) { r.Hash = Sha256(path) ?? ""; if (allowed.Contains(r.Hash)) { r.State = "allowed"; } }
        }
        return r;
    }

    static string Check(string path)
    {
        var r = Inspect(path, false);
        string name = Path.GetFileName(path);
        if (r.State == "malware")
        {
            if (Quarantine(path, r.Why))
            {
                Log("BLOCKED " + r.Why + " : " + path + " (moved to the quarantine) " + r.Hash);
                Notify("JanOS Protect blocked a file", "\"" + name + "\" is known malware (" + r.Why + "). It is in the quarantine: JanOS Settings, JanOS Protect.");
                return r.State;
            }
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                Log("BLOCKED " + r.Why + " : " + path + " (moved to the Recycle Bin) " + r.Hash);
                Notify("JanOS Protect blocked a file", "\"" + name + "\" is known malware (" + r.Why + "). It was moved to the Recycle Bin. Empty the Recycle Bin to delete it.");
            }
            catch (Exception ex)
            {
                Log("FOUND " + r.Why + " : " + path + " (could not move it: " + ex.Message + ") " + r.Hash);
                Notify("JanOS Protect found malware", "\"" + name + "\" is known malware (" + r.Why + "). It could not be moved; delete it yourself.");
            }
        }
        else if (r.State == "suspicious" && warned.Add(path))
        {
            Append(suspectLog, r.Hash + " " + r.Why + " : " + path);
            Log("SUSPICIOUS " + r.Why + " : " + path);
            Notify("JanOS Protect: be careful", "\"" + name + "\" looks suspicious: " + r.Why + ". Do not open it unless you know where it came from.");
        }
        return r.State;
    }

    // a warning is given once for a file, also after a restart
    static void LoadWarned()
    {
        try
        {
            if (!File.Exists(suspectLog)) { return; }
            foreach (var l in File.ReadAllLines(suspectLog)) { int i = l.LastIndexOf(" : ", StringComparison.Ordinal); if (i > 0) { warned.Add(l.Substring(i + 3)); } }
        }
        catch { }
    }

    // what the file really is, whatever its name says
    static string Inside(string path, bool outside)
    {
        try
        {
            if (Is(path, Papers)) { return IsProgram(path) ? "it is a program, not the document or picture its name says" : null; }
            if (Is(path, new[] { ".zip" })) { return InZip(path); }
            bool link = Is(path, new[] { ".lnk" });
            if (!link && !Is(path, Scripts)) { return null; }
            byte[] b;
            using (var s = Open(path)) { b = new byte[(int)Math.Min(s.Length, 1024 * 1024)]; int n = 0, k; while (n < b.Length && (k = s.Read(b, n, b.Length - n)) > 0) { n += k; } }
            string text = Encoding.GetEncoding(28591).GetString(b).Replace("\0", "");      // 8 and 16 bit letters alike
            string what = link ? "a shortcut" : "a script";
            if (Disarms.IsMatch(text)) { return what + " that switches off Microsoft Defender"; }
            if (Backups.IsMatch(text)) { return what + " that deletes Windows' backups, as ransomware does"; }
            if ((link || outside) && Fetches.IsMatch(text)) { return what + " that runs something straight from the internet"; }
        }
        catch { }                                                                        // locked, or not what it seems
        return null;
    }

    static FileStream Open(string path) { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536); }

    static bool IsProgram(string path)
    {
        using (var s = Open(path))
        {
            var b = new byte[64];
            if (s.Read(b, 0, 64) < 64 || b[0] != 'M' || b[1] != 'Z') { return false; }
            int at = BitConverter.ToInt32(b, 0x3C);
            if (at < 0 || at > s.Length - 4) { return false; }
            s.Position = at;
            return s.Read(b, 0, 4) == 4 && b[0] == 'P' && b[1] == 'E' && b[2] == 0 && b[3] == 0;
        }
    }

    static string InZip(string path)
    {
        using (var s = Open(path))
        using (var z = new ZipArchive(s, ZipArchiveMode.Read))
        {
            int n = 0;
            foreach (var e in z.Entries)
            {
                if (Disguised.IsMatch(e.Name) || e.Name.IndexOf('\u202E') >= 0) { return "in it is a program named like a document or picture (" + e.Name.Replace("\u202E", "") + ")"; }
                if (++n > 20000) { break; }
            }
        }
        return null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr template);

    // browsers and mail programs mark what they save; or it is on a drive that was plugged in
    static bool FromOutside(string path)
    {
        lock (gate) { foreach (var d in drives) { if (path.StartsWith(d, StringComparison.OrdinalIgnoreCase)) { return true; } } }
        using (var h = CreateFile(path + ":Zone.Identifier", 0x80000000, 7, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (h.IsInvalid) { return false; }
            using (var r = new StreamReader(new FileStream(h, FileAccess.Read))) { return Regex.IsMatch(r.ReadToEnd(), @"ZoneId\s*=\s*[34]"); }
        }
    }

    // The scanner of Microsoft Defender for one file: the name of what it found, or null. It only looks (-DisableRemediation).
    static string AskDefender(string path)
    {
        if (string.IsNullOrEmpty(defender) || !File.Exists(defender)) { return null; }
        try
        {
            var psi = new ProcessStartInfo(defender, "-Scan -ScanType 3 -File \"" + path + "\" -DisableRemediation");
            psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
            using (var p = Process.Start(psi))
            {
                var text = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } return null; }
                if (p.ExitCode == 0) { return null; }
                var m = Regex.Match(text.Result, @"^\s*Threat\s*:\s*(\S.*?)\s*$", RegexOptions.Multiline);
                if (m.Success) { return m.Groups[1].Value; }
                if (!defenderSilent) { defenderSilent = true; Log("Microsoft Defender's scanner did not answer (code " + p.ExitCode + "); another antivirus may be in charge"); }
            }
        }
        catch (Exception ex) { Log("Microsoft Defender's scanner: " + ex.Message); }
        return null;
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

    // like Test-ProtectSignature in protect-update.ps1: ECDSA P-256 with SHA-256; anything unexpected means no
    static bool Signed(string json, string sigFile)
    {
        try
        {
            var key = new StringBuilder();
            foreach (var l in File.ReadAllLines(keyFile)) { if (!l.TrimStart().StartsWith("#")) { key.Append(l.Trim()); } }
            var sig = File.ReadAllText(sigFile).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (key.Length == 0 || sig.Length != 2 || sig[0] != "janos-protect-signature-v1") { return false; }
            using (var k = CngKey.Import(Convert.FromBase64String(key.ToString()), CngKeyBlobFormat.EccPublicBlob))
            {
                if (k.Algorithm != CngAlgorithm.ECDsaP256) { return false; }
                using (var e = new ECDsaCng(k)) { e.HashAlgorithm = CngAlgorithm.Sha256; return e.VerifyData(Encoding.UTF8.GetBytes("janos-protect-rules-v1\n" + json.Replace("\r\n", "\n")), Convert.FromBase64String(sig[1])); }
            }
        }
        catch { return false; }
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
                if (f == signedFile && !Signed(json, f + ".sig")) { continue; }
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
        var ok = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try { if (File.Exists(allowFile)) { foreach (Match m in Regex.Matches(File.ReadAllText(allowFile), @"^[0-9A-Fa-f]{64}\b", RegexOptions.Multiline)) { ok.Add(m.Value); } } } catch { }
        allowed = ok;
    }

    // ---------------------------------------------------------------- programs that start at sign-in
    [DllImport("advapi32.dll")] static extern int RegNotifyChangeKeyValue(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, bool deep, uint what, Microsoft.Win32.SafeHandles.SafeWaitHandle ev, bool async);
    const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly List<KeyValuePair<string, RegistryKey>> places = new List<KeyValuePair<string, RegistryKey>>();

    static List<RegistryKey> OpenKeys(List<WaitHandle> waits)
    {
        var l = new List<RegistryKey>();
        if (testing) { if (testKey != null) { Place("test", Registry.CurrentUser, testKey); } }
        else
        {
            Place("you", Registry.CurrentUser, RunPath);
            Place("all users", RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default), RunPath);
            if (Environment.Is64BitOperatingSystem) { Place("all users, 32-bit", RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32), RunPath); }
        }
        foreach (var p in places) { var e = new AutoResetEvent(false); waits.Add(e); l.Add(p.Value); Listen(p.Value, e); }
        return l;
    }
    static void Place(string who, RegistryKey root, string path)
    {
        try { var k = root.OpenSubKey(path); if (k != null) { places.Add(new KeyValuePair<string, RegistryKey>(who, k)); } } catch { }
    }
    static void Listen(RegistryKey k, WaitHandle e) { RegNotifyChangeKeyValue(k.Handle, false, 1 | 4, e.SafeWaitHandle, true); }

    // the program of a command, without the numbers of its version: an update of a known app is not news
    static string Program(string command)
    {
        var m = Regex.Match(command, "^\\s*\"([^\"]+)\"|^\\s*(.+?\\.(?:exe|cmd|bat|vbs|js|ps1|com|scr))(?=\\s|$)", RegexOptions.IgnoreCase);
        string p = !m.Success ? command : m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        string n = Path.GetFileName(p).ToLowerInvariant();
        // a program that runs other things: what it is told to run counts
        if (Regex.IsMatch(n, @"^(cmd|powershell|pwsh|wscript|cscript|mshta|rundll32|regsvr32|explorer)(\.exe)?$")) { p = command; }
        return Regex.Replace(p.ToLowerInvariant(), @"\d+", "#");
    }

    // what is new since last time, also when it came while this was not running
    static void SignIn()
    {
        var now = new List<string>();
        var known = new HashSet<string>();
        bool had = File.Exists(signinFile);
        try { if (had) { foreach (var l in File.ReadAllLines(signinFile)) { known.Add(l); } } } catch { return; }
        var add = new List<string>();
        foreach (var p in places)
        {
            try
            {
                foreach (var n in p.Value.GetValueNames())
                {
                    string v = Convert.ToString(p.Value.GetValue(n)), id = Program(v).Replace("\r", " ").Replace("\n", " ");
                    if (id.Length == 0 || known.Contains(id)) { continue; }
                    known.Add(id);
                    add.Add(id);
                    if (!had) { continue; }                                                 // the first time: what is there already
                    Log("SUSPICIOUS new sign-in program '" + n + "' (" + p.Key + ") : " + v);
                    Append(suspectLog, "- new sign-in program (Run key) '" + n + "' : " + v);
                    Notify("JanOS Protect: new sign-in program", "\"" + n + "\" was set to start when you sign in. If you did not install something just now, check it in Task Manager > Startup apps.");
                }
            }
            catch (Exception ex) { Log("sign-in programs: " + ex.Message); }
        }
        if (places.Count == 0 || (had && add.Count == 0)) { return; }
        try { File.AppendAllText(signinFile, add.Count == 0 ? "" : string.Join("\r\n", add.ToArray()) + "\r\n", new UTF8Encoding(false)); } catch { }
    }

    // ---------------------------------------------------------------- the hosts file: which address a name leads to
    static HashSet<string> HostLines()
    {
        var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var l in File.ReadAllLines(hosts))
            {
                var q = l.Split('#')[0].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 1; i < q.Length; i++)
                {
                    // names inside a home or a developer's PC are nobody's trick
                    if (q[i].IndexOf('.') < 0 || Regex.IsMatch(q[i], @"\.(local|localhost|internal|test|lan|home|arpa)$", RegexOptions.IgnoreCase)) { continue; }
                    h.Add(q[i] + " > " + q[0]);
                }
            }
        }
        catch { return null; }
        return h;
    }

    static void Hosts()
    {
        var now = HostLines();
        if (now == null) { hostsDirty = true; return; }                                    // being written
        var add = new List<string>();
        foreach (var l in now) { if (hostLines == null || !hostLines.Contains(l)) { add.Add(l); } }
        hostLines = now;
        if (add.Count == 0) { return; }
        string some = string.Join(", ", add.GetRange(0, Math.Min(3, add.Count)).ToArray()) + (add.Count > 3 ? " and " + (add.Count - 3) + " more" : "");
        Log("SUSPICIOUS the hosts file changed : " + some);
        Append(suspectLog, "- the hosts file changed : " + some);
        Notify("JanOS Protect: web addresses changed", "A program changed where these lead: " + some + ". If it was not you or an ad blocker of yours, scan this PC.");
    }

    // ---------------------------------------------------------------- drives that are plugged in
    delegate IntPtr WindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASS { public uint Style; public WindowProc Proc; public int A, B; public IntPtr Instance, Icon, Cursor, Back; public string Menu, Name; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr H; public uint M; public IntPtr W, L; public uint Time; public int X, Y; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref WNDCLASS c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetMessage(out MSG m, IntPtr h, uint a, uint b);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DispatchMessage(ref MSG m);
    static readonly WindowProc onDrive = OnDrive;

    // Windows tells only real windows about drives; this one is never shown
    static void DriveWindow()
    {
        var c = new WNDCLASS { Proc = onDrive, Name = "JanOSProtectDrives" };
        if (RegisterClass(ref c) == 0 || CreateWindowEx(0x80, c.Name, "", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == IntPtr.Zero) { Log("drives are not watched: error " + Marshal.GetLastWin32Error()); return; }
        MSG m;
        while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { DispatchMessage(ref m); }
    }

    static IntPtr OnDrive(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        // a volume (type 2) came or went; not a network one
        if (m == 0x219 && (w == (IntPtr)0x8000 || w == (IntPtr)0x8004) && l != IntPtr.Zero && Marshal.ReadInt32(l, 4) == 2 && (Marshal.ReadInt16(l, 16) & 2) == 0)
        {
            int mask = Marshal.ReadInt32(l, 12);
            for (int i = 0; i < 26; i++)
            {
                if ((mask & (1 << i)) == 0) { continue; }
                string d = (char)('A' + i) + ":\\";
                lock (gate) { if (w == (IntPtr)0x8004) { drives.Remove(d); continue; } drives.Add(d); }
                ThreadPool.QueueUserWorkItem(delegate { try { Drive(d); } catch (Exception ex) { Log("drive " + d + " : " + ex.Message); } });
            }
        }
        return DefWindowProc(h, m, w, l);
    }

    static void Drive(string root)
    {
        var info = new DriveInfo(root);
        for (int i = 0; i < 20 && !info.IsReady; i++) { Thread.Sleep(500); }
        if (!info.IsReady || info.DriveType == DriveType.CDRom || info.DriveType == DriveType.Network) { return; }
        int n = 0;
        foreach (var p in Files(root, 3)) { if (IsRisky(p) || Is(p, Papers)) { Queue(p); if (IsRisky(p) && ++n >= 300) { break; } } }
        Log("drive " + root + " plugged in: " + n + " programs to check" + (n >= 300 ? " (the first ones)" : ""));
        string auto = Path.Combine(root, "autorun.inf");
        if (info.DriveType == DriveType.Removable && File.Exists(auto) && Regex.IsMatch(File.ReadAllText(auto), @"^\s*(open|shellexecute|shell\\[^=]*command)\s*=", RegexOptions.IgnoreCase | RegexOptions.Multiline) && warned.Add(auto))
        {
            Append(suspectLog, "- a drive that wants to start a program by itself : " + auto);
            Log("SUSPICIOUS a drive that wants to start a program by itself : " + auto);
            Notify("JanOS Protect: be careful", "The drive " + root + " wants to start a program by itself. Open only files you know on it.");
        }
    }

    static string KnownFolder(Guid id)
    {
        IntPtr p;
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out p) != 0) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); }
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }

    // A notice through "janos protect notify": a short hidden PowerShell, only when something was found.
    // At most four a minute: an archive full of bad files is one event, and the log has them all.
    static readonly Queue<DateTime> told = new Queue<DateTime>();
    static void Notify(string title, string text)
    {
        lock (told)
        {
            while (told.Count > 0 && (DateTime.UtcNow - told.Peek()).TotalSeconds > 60) { told.Dequeue(); }
            if (told.Count >= 4) { return; }
            told.Enqueue(DateTime.UtcNow);
        }
        if (string.IsNullOrEmpty(janos) || !File.Exists(janos)) { return; }
        try
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File \"" + janos + "\" protect notify " + Quote(title) + " " + Quote(text));
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            Process.Start(psi);
        }
        catch { }
    }

    // janos protect quarantine <file> <why>: moved away, locked and noted. false: the Recycle Bin instead
    static bool Quarantine(string path, string why)
    {
        if (dry || string.IsNullOrEmpty(janos) || !File.Exists(janos)) { return false; }
        try
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File \"" + janos + "\" protect quarantine " + Quote(path) + " " + Quote(why));
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            using (var p = Process.Start(psi)) { p.WaitForExit(30000); }
        }
        catch (Exception ex) { Log("quarantine: " + ex.Message); }
        return !File.Exists(path);
    }

    static string Quote(string s) { return "\"" + s.Replace("\"", "'") + "\""; }

    static void Log(string m) { if (!dry) { Append(log, m); } }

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
