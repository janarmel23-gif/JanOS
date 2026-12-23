// JanOS Setup - JanOSSetup.exe, a setup wizard for people who would rather click than answer questions in a console.
// It asks for a language (English by default), what to install and the look, then runs JanOS's own installer
// (src\install.ps1 -Yes, with the parts left out as -Skip... options). It changes nothing by itself.
// Where its files come from: next to the exe (src\install.ps1 in the extracted JanOS folder) or, for the exe on its
// own, the latest JanOS release on GitHub, whose SHA-256 is checked before anything runs (as get.ps1 does).
// The texts of each language are in setup\languages.txt, built into the exe. Build it with setup\build.ps1.
// C# 5 on purpose (the compiler in .NET Framework 4, which comes with Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static int Main(string[] args)
    {
        // JanOSSetup.exe /check-languages: exit code 0 when every language has every text (used by the checks)
        if (args.Length > 0 && args[0] == "/check-languages") { return Languages.Check(); }
        try { SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SetupForm());
        return 0;
    }
}

class Language
{
    public string Code = "", Name = "", Font = "Segoe UI";
    public bool Rtl;
    public Dictionary<string, string> Text = new Dictionary<string, string>();
    public override string ToString() { return Name; }
}

// The languages, from setup\languages.txt: [code], then name=, font=, rtl= and one line per text. English comes first
// and is the default; a text missing in a language is shown in English.
static class Languages
{
    public static readonly List<Language> All = Load();
    public static Language English { get { return All[0]; } }

    static List<Language> Load()
    {
        var list = new List<Language>();
        Language cur = null;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("JanOSSetup.languages.txt"))
        using (var r = new StreamReader(s, Encoding.UTF8))
        {
            string line;
            while ((line = r.ReadLine()) != null)
            {
                line = line.Trim();
                if (line.Length == 0 || line[0] == '#') { continue; }
                if (line[0] == '[' && line.EndsWith("]")) { cur = new Language(); cur.Code = line.Substring(1, line.Length - 2); list.Add(cur); continue; }
                int eq = line.IndexOf('=');
                if (cur == null || eq < 1) { continue; }
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim().Replace("\\n", "\n");
                if (k == "name") { cur.Name = v; }
                else if (k == "font") { cur.Font = v; }
                else if (k == "rtl") { cur.Rtl = v == "1"; }
                else { cur.Text[k] = v; }
            }
        }
        return list;
    }

    public static int Check()
    {
        if (All.Count == 0 || All[0].Code != "en") { return 1; }
        foreach (var l in All)
        {
            if (l.Name.Length == 0) { return 1; }
            foreach (var k in English.Text.Keys) { if (!l.Text.ContainsKey(k) || l.Text[k].Length == 0) { return 1; } }
        }
        return 0;
    }
}

class SetupForm : Form
{
    // The GitHub repository of JanOS (owner/name), as in src\common.ps1. Change it if you publish JanOS under another name.
    const string Repo = "janarmel23-gif/JanOS";
    const int PageLanguage = 0, PageWelcome = 1, PageParts = 2, PageReady = 3, PageWork = 4, PageDone = 5;
    static readonly string[] PartNames = { "Desktop", "Icons", "SignIn", "BootLogo", "FastStartup", "RestorePoint", "Optimize", "Protect", "UpdateNotice" };

    Language lang = Languages.English;
    int page;
    readonly string localPackage, uninstallScript, logFile;
    readonly bool desktopInstalled;
    readonly int build;
    volatile bool cancelRequested;
    bool running, installerRunning;

    readonly Panel banner = new Panel(), line = new Panel();
    readonly PictureBox logo = new PictureBox();
    readonly Label head = new Label(), brand = new Label(), version = new Label();
    readonly Button back = new Button(), next = new Button(), cancel = new Button();
    readonly Panel[] pages = new Panel[6];
    readonly Label langText = new Label(), welcomeText = new Label(), installedText = new Label(), credit = new Label();
    readonly Label lookLabel = new Label(), readyText = new Label(), status = new Label(), detail = new Label(), doneText = new Label();
    readonly ComboBox langBox = new ComboBox(), lookBox = new ComboBox();
    readonly RadioButton modeInstall = new RadioButton(), modeUninstall = new RadioButton();
    readonly Dictionary<string, CheckBox> parts = new Dictionary<string, CheckBox>();
    readonly ProgressBar progress = new ProgressBar();
    readonly CheckBox restart = new CheckBox();
    readonly LinkLabel openLog = new LinkLabel();
    int resultCode;
    string resultError;

    public SetupForm()
    {
        string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
        if (File.Exists(Path.Combine(exeDir, @"src\install.ps1"))) { localPackage = exeDir; }
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        uninstallScript = Path.Combine(local, @"JanOS\app\src\uninstall.ps1");
        logFile = Path.Combine(local, @"JanOS\install.log");
        desktopInstalled = File.Exists(Path.Combine(local, @"Programs\WacOS\bin\WacOSShell.exe"));
        build = WindowsBuild();

        SuspendLayout();
        Text = "JanOS Setup";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(660, 440);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        banner.SetBounds(0, 0, 180, 388);
        banner.BackColor = Color.Black;
        logo.SetBounds(25, 36, 130, 130);
        logo.SizeMode = PictureBoxSizeMode.Zoom;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("JanOSSetup.logo.png")) { if (s != null) { using (var img = Image.FromStream(s)) { logo.Image = new Bitmap(img); } } }
        brand.SetBounds(0, 176, 180, 36);
        brand.Text = "JanOS";
        brand.ForeColor = Color.White;
        brand.TextAlign = ContentAlignment.MiddleCenter;
        version.SetBounds(0, 212, 180, 20);
        version.ForeColor = Color.Gray;
        version.TextAlign = ContentAlignment.MiddleCenter;
        var v = (AssemblyInformationalVersionAttribute[])Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
        version.Text = v.Length > 0 ? v[0].InformationalVersion : "";
        banner.Controls.AddRange(new Control[] { logo, brand, version });

        head.SetBounds(200, 20, 440, 40);
        line.SetBounds(0, 388, 660, 1);
        line.BackColor = SystemColors.ControlDark;
        back.SetBounds(338, 400, 96, 28);
        next.SetBounds(440, 400, 104, 28);
        cancel.SetBounds(552, 400, 96, 28);
        back.Click += delegate { Go(page == PageReady && modeUninstall.Checked ? PageWelcome : page - 1); };
        next.Click += delegate { Next(); };
        cancel.Click += delegate { Close(); };
        AcceptButton = next;

        for (int i = 0; i < pages.Length; i++)
        {
            pages[i] = new Panel();
            pages[i].SetBounds(200, 70, 440, 310);
            pages[i].Visible = false;
            Controls.Add(pages[i]);
        }

        // 0. language
        langText.SetBounds(0, 0, 440, 44);
        langBox.SetBounds(0, 52, 300, 24);
        langBox.DropDownStyle = ComboBoxStyle.DropDownList;
        foreach (var l in Languages.All) { langBox.Items.Add(l); }
        langBox.SelectedIndex = 0;   // English, the default
        langBox.SelectedIndexChanged += delegate { lang = (Language)langBox.SelectedItem; ApplyLanguage(); };
        pages[PageLanguage].Controls.AddRange(new Control[] { langText, langBox });

        // 1. welcome; install or uninstall when JanOS is already there
        welcomeText.SetBounds(0, 0, 440, 96);
        installedText.SetBounds(0, 104, 440, 22);
        modeInstall.SetBounds(0, 130, 440, 24);
        modeUninstall.SetBounds(0, 156, 440, 24);
        modeInstall.Checked = true;
        bool installed = File.Exists(uninstallScript);
        installedText.Visible = modeInstall.Visible = modeUninstall.Visible = installed;
        pages[PageWelcome].Controls.AddRange(new Control[] { welcomeText, installedText, modeInstall, modeUninstall });

        // 2. parts
        int[] rows = { 0, 24, 48, 106, 130, 154, 178, 202, 226 };
        for (int i = 0; i < PartNames.Length; i++)
        {
            var c = new CheckBox();
            bool indent = PartNames[i] == "Icons" || PartNames[i] == "SignIn";
            c.SetBounds(indent ? 18 : 0, rows[i], indent ? 422 : 440, 24);
            c.AutoEllipsis = true;
            c.Checked = true;
            parts[PartNames[i]] = c;
            pages[PageParts].Controls.Add(c);
        }
        // the Mac-style sign-in screen needs Windows 11 24H2 or newer
        if (build > 0 && build < 26100) { parts["SignIn"].Checked = false; parts["SignIn"].Enabled = false; }
        parts["Desktop"].CheckedChanged += delegate { DesktopChanged(); };
        lookLabel.SetBounds(18, 77, 76, 22);
        lookLabel.TextAlign = ContentAlignment.MiddleLeft;
        lookBox.SetBounds(96, 76, 250, 24);
        lookBox.DropDownStyle = ComboBoxStyle.DropDownList;
        credit.SetBounds(0, 254, 440, 58);
        credit.ForeColor = SystemColors.GrayText;
        pages[PageParts].Controls.AddRange(new Control[] { lookLabel, lookBox, credit });
        DesktopChanged();

        // 3. ready
        readyText.SetBounds(0, 0, 440, 310);
        pages[PageReady].Controls.Add(readyText);

        // 4. working
        status.SetBounds(0, 0, 440, 44);
        progress.SetBounds(0, 52, 440, 18);
        detail.SetBounds(0, 82, 440, 220);
        detail.AutoEllipsis = true;
        detail.ForeColor = SystemColors.GrayText;
        pages[PageWork].Controls.AddRange(new Control[] { status, progress, detail });

        // 5. done
        doneText.SetBounds(0, 0, 440, 130);
        restart.SetBounds(0, 140, 440, 24);
        openLog.SetBounds(0, 174, 440, 22);
        openLog.LinkClicked += delegate { try { Process.Start("notepad.exe", Quote(logFile)); } catch { } };
        pages[PageDone].Controls.AddRange(new Control[] { doneText, restart, openLog });

        Controls.AddRange(new Control[] { banner, head, line, back, next, cancel });
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(false);

        ApplyLanguage();
        Go(PageLanguage);
    }

    string T(string key)
    {
        string v;
        if (lang.Text.TryGetValue(key, out v)) { return v; }
        if (Languages.English.Text.TryGetValue(key, out v)) { return v; }
        return key;
    }

    static string FontFor(Language l)
    {
        using (var f = new Font(l.Font, 9F)) { if (f.Name == l.Font) { return l.Font; } }
        return "Segoe UI";
    }

    void ApplyLanguage()
    {
        string face = FontFor(lang);
        Font = new Font(face, 9F);
        head.Font = new Font(face, 14F, FontStyle.Bold);
        brand.Font = new Font("Segoe UI", 18F, FontStyle.Bold);
        credit.Font = new Font(face, 8F);
        RightToLeft = lang.Rtl ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = lang.Rtl;

        Text = T("title");
        langText.Text = T("lang_text");
        welcomeText.Text = T("welcome_text");
        installedText.Text = T("installed");
        modeInstall.Text = T("mode_install");
        modeUninstall.Text = T("mode_uninstall");
        parts["Desktop"].Text = T(OwnDesktop ? "part_janosdesk" : "part_desktop");
        parts["Icons"].Text = T("part_icons");
        parts["SignIn"].Text = T("part_signin");
        parts["BootLogo"].Text = T("part_bootlogo");
        parts["FastStartup"].Text = T("part_fast");
        parts["RestorePoint"].Text = T("part_restore");
        parts["Optimize"].Text = T("part_optimize");
        parts["Protect"].Text = T("part_protect");
        parts["UpdateNotice"].Text = T("part_update");
        lookLabel.Text = T("look");
        int look = Math.Max(0, lookBox.SelectedIndex);
        lookBox.Items.Clear();
        lookBox.Items.AddRange(new object[] { T(desktopInstalled ? "look_keep" : "look_auto"), T("look_tahoe"), T("look_fast") });
        lookBox.SelectedIndex = look;
        credit.Text = T(OwnDesktop ? "win10" : "credit");
        restart.Text = T("restart");
        openLog.Text = T("log");
        back.Text = T("back");
        cancel.Text = T("cancel");
        Go(page);
    }

    // the Mac desktop is made for Windows 11 22H2 and newer: before that, the desktop is JanOS's own
    bool OwnDesktop { get { return build > 0 && build < 22621 && !desktopInstalled; } }

    void DesktopChanged()
    {
        bool on = parts["Desktop"].Checked && !OwnDesktop;       // icons, sign-in and looks belong to the Mac desktop
        parts["Icons"].Enabled = on;
        parts["SignIn"].Enabled = on && !(build > 0 && build < 26100);
        lookLabel.Enabled = lookBox.Enabled = on;
    }

    void Go(int p)
    {
        page = p;
        for (int i = 0; i < pages.Length; i++) { pages[i].Visible = i == p; }
        bool uninstall = modeUninstall.Checked;
        string[] heads = { "lang_head", "welcome_head", "parts_head", uninstall ? "uninstall_head" : "ready_head", uninstall ? "work_uninstall" : "work_install", "done_head" };
        head.Text = T(heads[p]);
        back.Visible = p > PageLanguage && p < PageWork;
        next.Visible = p != PageWork;
        cancel.Visible = p != PageDone;
        cancel.Enabled = !installerRunning;
        next.Text = p == PageReady ? T(uninstall ? "uninstall" : "install") : p == PageDone ? T("finish") : T("next");
        if (p == PageReady) { readyText.Text = uninstall ? T("ready_uninstall") : Summary() + "\n" + T("ready_text"); }
        if (p == PageDone) { ShowResult(); }
        if (next.Visible) { next.Focus(); }
    }

    string Summary()
    {
        var b = new StringBuilder();
        foreach (var n in PartNames)
        {
            if (parts[n].Checked && parts[n].Enabled) { b.Append("• ").Append(parts[n].Text).Append('\n'); }
            if (n == "SignIn" && parts["Desktop"].Checked && !OwnDesktop) { b.Append("• ").Append(T("look")).Append(' ').Append(lookBox.Text).Append('\n'); }
        }
        return b.ToString();
    }

    void Next()
    {
        if (page == PageDone)
        {
            if (restart.Visible && restart.Checked) { try { Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }); } catch { } }
            Close();
            return;
        }
        if (page == PageWelcome && modeUninstall.Checked) { Go(PageReady); return; }
        if (page == PageReady) { Go(PageWork); Start(); return; }
        Go(page + 1);
    }

    // ---------------------------------------------------------------- the work, on its own thread
    void Start()
    {
        running = true;
        cancelRequested = false;
        progress.Style = ProgressBarStyle.Marquee;
        detail.Text = "";
        bool uninstall = modeUninstall.Checked;
        string installArgs = InstallArguments();
        string language = lang.Code;
        var t = new Thread(delegate () { Work(uninstall, installArgs, language); });
        t.IsBackground = true;
        t.Start();
    }

    string InstallArguments()
    {
        var b = new StringBuilder("-Yes");
        var include = new List<string>();
        foreach (var n in PartNames)
        {
            if (parts[n].Checked && parts[n].Enabled) { include.Add(n); } else { b.Append(" -Skip").Append(n); }
        }
        if (include.Count > 0) { b.Append(" -Include ").Append(string.Join(",", include.ToArray())); }
        if (!parts["Desktop"].Checked || OwnDesktop) { }
        else if (lookBox.SelectedIndex == 1) { b.Append(" -Look Tahoe"); }
        else if (lookBox.SelectedIndex == 2) { b.Append(" -Look Fast"); }
        else if (desktopInstalled) { b.Append(" -Look Keep"); }
        return b.ToString();
    }

    void Work(bool uninstall, string installArgs, string language)
    {
        string tmp = null;
        try
        {
            string script;
            if (uninstall) { script = uninstallScript; installArgs = "-Yes"; }
            else
            {
                string pkg = localPackage;
                if (pkg == null)
                {
                    tmp = Path.Combine(Path.GetTempPath(), "janos-setup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.CreateDirectory(tmp);
                    pkg = Download(tmp);
                }
                script = Path.Combine(pkg, @"src\install.ps1");
            }
            if (cancelRequested) { throw new OperationCanceledException(); }
            // the installer speaks the language chosen here (JanOS 1.2.7 and newer read -Language)
            if (File.ReadAllText(script).Contains("[string]$Language")) { installArgs += " -Language " + language; }
            // JanOS 1.2.8 and newer run with no window and show their progress here; older ones get their own window
            string common = Path.Combine(Path.GetDirectoryName(script), "common.ps1");
            bool hidden = File.Exists(common) && File.ReadAllText(common).Contains("JANOS_SETUP_UI");
            UI(delegate
            {
                installerRunning = true;
                cancel.Enabled = false;
                progress.Style = ProgressBarStyle.Marquee;
                status.Text = T("st_run");
                detail.Text = T(uninstall ? "st_window_uninstall" : "st_window");
            });
            resultCode = hidden ? RunHidden(script, installArgs) : RunPowerShell(script, installArgs);
            resultError = null;
        }
        catch (OperationCanceledException) { UI(delegate { Close(); }); return; }
        catch (Exception e) { resultCode = -1; resultError = e.Message; }
        finally
        {
            if (tmp != null) { try { Directory.Delete(tmp, true); } catch { } }
        }
        UI(delegate { running = false; installerRunning = false; Go(PageDone); Activate(); });
    }

    void UI(MethodInvoker a) { try { BeginInvoke(a); } catch (InvalidOperationException) { } }

    // The latest JanOS release: JanOS-<version>.zip, only from this repository and only with a SHA-256 to check.
    string Download(string tmp)
    {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
        UI(delegate { status.Text = T("st_download"); });
        var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/latest");
        req.UserAgent = "JanOS-installer";
        req.Accept = "application/vnd.github+json";
        req.Timeout = 30000;
        string json;
        using (var resp = req.GetResponse())
        using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) { json = r.ReadToEnd(); }
        var rel = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
        Dictionary<string, object> asset = null;
        foreach (var o in (object[])rel["assets"])
        {
            var a = (Dictionary<string, object>)o;
            string name = (string)a["name"];
            if (name.StartsWith("JanOS-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { asset = a; break; }
        }
        if (asset == null) { throw new Exception("The latest JanOS release has no JanOS-*.zip package: https://github.com/" + Repo + "/releases"); }
        string url = (string)asset["browser_download_url"];
        if (!url.StartsWith("https://github.com/" + Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase)) { throw new Exception("Unexpected download address: " + url); }
        object digest;
        asset.TryGetValue("digest", out digest);
        var m = Regex.Match(digest as string ?? "", "^sha256:([0-9a-fA-F]{64})$");
        if (!m.Success) { throw new Exception("The package has no SHA-256 to check. Nothing was installed."); }
        string zip = Path.Combine(tmp, Path.GetFileName((string)asset["name"]));
        string tag = rel.ContainsKey("tag_name") ? ((string)rel["tag_name"]).TrimStart('v') : "";
        UI(delegate { version.Text = tag; progress.Style = ProgressBarStyle.Continuous; progress.Value = 0; detail.Text = (string)asset["name"]; });

        var dl = (HttpWebRequest)WebRequest.Create(url);
        dl.UserAgent = "JanOS-installer";
        dl.Timeout = 60000;
        using (var resp = dl.GetResponse())
        using (var input = resp.GetResponseStream())
        using (var output = File.Create(zip))
        {
            long total = resp.ContentLength, done = 0;
            var buf = new byte[65536];
            int n;
            while ((n = input.Read(buf, 0, buf.Length)) > 0)
            {
                if (cancelRequested) { throw new OperationCanceledException(); }
                output.Write(buf, 0, n);
                done += n;
                if (total > 0) { int pct = (int)(done * 100 / total); UI(delegate { progress.Value = Math.Min(100, pct); }); }
            }
        }
        UI(delegate { status.Text = T("st_check"); progress.Style = ProgressBarStyle.Marquee; });
        string hash;
        using (var sha = SHA256.Create())
        using (var f = File.OpenRead(zip)) { hash = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", ""); }
        if (!string.Equals(hash, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) { throw new Exception("The download does not match the published SHA-256. Nothing was installed."); }
        string root = Path.Combine(tmp, "pkg");
        ZipFile.ExtractToDirectory(zip, root);
        foreach (var f in Directory.GetFiles(root, "install.ps1", SearchOption.AllDirectories))
        {
            var dir = Path.GetDirectoryName(f);
            if (string.Equals(Path.GetFileName(dir), "src", StringComparison.OrdinalIgnoreCase)) { return Path.GetDirectoryName(dir); }
        }
        throw new Exception("The package has no src\\install.ps1.");
    }

    // Runs an older JanOS script in its own console window, where it shows each step and where the Mac desktop's own
    // installer can ask its questions. Waits for it and returns its exit code.
    static int RunPowerShell(string script, string arguments)
    {
        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        var psi = new ProcessStartInfo(ps, "-NoProfile -ExecutionPolicy Bypass -File " + Quote(script) + " " + arguments);
        psi.UseShellExecute = false;
        psi.WorkingDirectory = Path.GetDirectoryName(script);
        using (var p = Process.Start(psi))
        {
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    // Runs a JanOS script with no window and follows its log (install.log) to show each step: "[Step]" lines move the
    // bar on, "@@steps +N" lines say how many steps are coming, and the newest other lines show under the bar.
    int RunHidden(string script, string arguments)
    {
        long pos = File.Exists(logFile) ? new FileInfo(logFile).Length : 0;
        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        var psi = new ProcessStartInfo(ps, "-NoProfile -ExecutionPolicy Bypass -File " + Quote(script) + " " + arguments);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WorkingDirectory = Path.GetDirectoryName(script);
        psi.EnvironmentVariables["JANOS_SETUP_UI"] = "1";
        int total = 0, done = 0;
        var recent = new List<string>();
        using (var p = Process.Start(psi))
        {
            bool exited;
            do
            {
                exited = p.WaitForExit(300);
                bool changed = false;
                foreach (string line in ReadNewLines(ref pos))
                {
                    changed = true;
                    if (line.StartsWith("@@steps +")) { int n; if (int.TryParse(line.Substring(9), out n)) { total += n; } continue; }
                    // "yyyy-MM-dd HH:mm:ss message"
                    string msg = line.Length > 20 && line[4] == '-' && line[19] == ' ' ? line.Substring(20) : line;
                    if (msg.StartsWith("[") && msg.EndsWith("]"))
                    {
                        done++;
                        string step = msg.Substring(1, msg.Length - 2);
                        recent.Clear();
                        UI(delegate { status.Text = step; });
                    }
                    else if (msg.Trim().Length > 0)
                    {
                        recent.Add(msg.Trim());
                        if (recent.Count > 9) { recent.RemoveAt(0); }
                    }
                }
                if (!changed) { continue; }
                string shown = string.Join("\n", recent.ToArray());
                int pct = total > 0 ? Math.Max(0, Math.Min(99, (2 * done - 1) * 50 / total)) : -1;   // the running step counts half
                UI(delegate
                {
                    detail.Text = shown;
                    if (pct >= 0) { progress.Style = ProgressBarStyle.Continuous; progress.Value = Math.Max(progress.Value, pct); }
                });
            } while (!exited);
            UI(delegate { progress.Style = ProgressBarStyle.Continuous; progress.Value = 100; });
            return p.ExitCode;
        }
    }

    // The whole lines added to the log since pos (the installer is still writing it, so a half line waits).
    List<string> ReadNewLines(ref long pos)
    {
        var lines = new List<string>();
        if (!File.Exists(logFile)) { return lines; }
        try
        {
            using (var f = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (f.Length < pos) { pos = 0; }
                if (f.Length == pos) { return lines; }
                f.Seek(pos, SeekOrigin.Begin);
                var buf = new byte[f.Length - pos];
                int got = 0, n;
                while (got < buf.Length && (n = f.Read(buf, got, buf.Length - got)) > 0) { got += n; }
                int end = Array.LastIndexOf(buf, (byte)10, got - 1);
                if (end < 0) { return lines; }
                pos += end + 1;
                foreach (string l in Encoding.UTF8.GetString(buf, 0, end).Split('\n')) { lines.Add(l.TrimEnd('\r').TrimStart('\uFEFF')); }
            }
        }
        catch (IOException) { }
        return lines;
    }

    void ShowResult()
    {
        bool uninstall = modeUninstall.Checked;
        if (resultError != null) { doneText.Text = T("done_error") + "\n\n" + resultError; }
        else if (uninstall) { doneText.Text = resultCode == 0 ? T("done_removed") : T("done_partial_uninstall"); }
        else { doneText.Text = resultCode == 0 ? T("done_ok") : T("done_partial"); }
        restart.Visible = resultError == null && resultCode == 0;
        restart.Checked = false;
        openLog.Visible = File.Exists(logFile);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason != CloseReason.UserClosing || page == PageDone || cancelRequested) { return; }
        if (installerRunning) { e.Cancel = true; return; }   // the JanOS window is working: let it finish
        var opts = lang.Rtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : (MessageBoxOptions)0;
        if (MessageBox.Show(this, T("quit"), T("title"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, opts) != DialogResult.Yes) { e.Cancel = true; return; }
        if (running) { cancelRequested = true; e.Cancel = true; }   // the download stops, then the window closes
    }

    static int WindowsBuild()
    {
        try
        {
            using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                int b;
                if (k != null && int.TryParse(k.GetValue("CurrentBuildNumber") as string, out b)) { return b; }
            }
        }
        catch { }
        return 0;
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
