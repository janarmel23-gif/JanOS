// JanOS Desktop: JanOS's own menu bar and Dock, written for JanOS from scratch.
// JanOS builds it on this PC from this file with the C# compiler of .NET Framework 4, which comes with Windows, so a
// JanOS update from GitHub updates it too.
//
// Made to stay light on a slow PC: nothing redraws on a timer that ticks every second. The clock and the battery
// redraw once a minute (on the minute), the app name when the front window changes, the Dock when apps open or close
// (checked every 4 s, about a millisecond of work). Text is drawn with GDI (TextRenderer), not DirectWrite. Only a
// timer the user starts redraws every second, and only its own few characters, while it runs.
//
//   JanOSDesktop.exe                    the menu bar at the top and the Dock at the bottom (janos desktop janos starts
//                                       it at sign-in); the Windows taskbar is hidden while it runs
//   JanOSDesktop.exe -preview <s> [-shot <file.png>] [-menu | -search <text>] [-timer <s>]
//                                       a test: both in the middle of the screen for <s> seconds, without taking any
//                                       screen space or hiding the taskbar; -shot saves a picture of them (only of
//                                       them), -menu opens the JanOS menu first, -search opens Search or Ask with <text>,
//                                       -timer starts a timer of <s> seconds, -apps [text] the Apps grid, -overview
//                                       Overview, -files <folder> Files (-look <file> with a Quick Look), -keys also
//                                       listens to the Windows key
//   JanOSDesktop.exe -after <pid>       waits for that process to end first (how it restarts itself)
//   JanOSDesktop.exe -restore           only gives the Windows taskbar back (after it was stopped without quitting)
//   JanOSDesktop.exe -icons show|hide   only shows or hides the Windows desktop icons (the Mac desktop draws its own)
//
// It quits cleanly (Windows taskbar back, its screen space given back) when the event Local\JanOSDesktopQuit is set:
// janos desktop mac and a JanOS update do that (a preview quits on Local\JanOSDesktopPreviewQuit).
// Its log: %LOCALAPPDATA%\JanOS\desktop.log
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
    [StructLayout(LayoutKind.Sequential)]
    public struct DIBSECTION { public BITMAP dsBm; public BITMAPINFOHEADER dsBmih; public int dsBitfields0, dsBitfields1, dsBitfields2; public IntPtr dshSection; public int dsOffset; }

    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    public delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(uint action, uint size, StringBuilder value, uint winIni);
    [DllImport("user32.dll")] public static extern int GetSysColor(int index);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHEmptyRecycleBin(IntPtr h, string root, uint flags);
    [StructLayout(LayoutKind.Sequential)] public struct RBINFO64 { public int cbSize; public long Size, Items; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct RBINFO32 { public int cbSize; public long Size, Items; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] public static extern int SHQueryRecycleBin64(string root, ref RBINFO64 info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] public static extern int SHQueryRecycleBin32(string root, ref RBINFO32 info);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern bool ExitWindowsEx(uint flags, uint reason);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    [DllImport("user32.dll")]
    public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLENDFUNCTION blend, int flags);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll", EntryPoint = "GetObject")] public static extern int GetObjectDib(IntPtr h, int size, ref DIBSECTION ds);

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    public static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
}

// which app a window belongs to, for Store apps (their windows all come from the same few Windows programs)
static class AppId
{
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetAt(int i, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant v);
    }
    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Fmt; public int Pid; }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Vt; public ushort R1, R2, R3; public IntPtr P, P2; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder id);
    static readonly Dictionary<string, string> byExe = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    // the id a window carries (the frames of Store apps do), or null
    public static string OfWindow(IntPtr h)
    {
        IPropertyStore store = null;
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(h, ref iid, out store) != 0 || store == null) { return null; }
            var key = new PropertyKey { Fmt = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = 5 };
            PropVariant v;
            if (store.GetValue(ref key, out v) != 0) { return null; }
            string id = v.Vt == 31 ? Marshal.PtrToStringUni(v.P) : null;
            PropVariantClear(ref v);
            return string.IsNullOrEmpty(id) ? null : id;
        }
        catch (Exception) { return null; }
        finally { if (store != null) { Marshal.ReleaseComObject(store); } }
    }

    // the id of a program that came as a Store package, or null
    public static string OfProgram(string exe, uint pid)
    {
        if (exe.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0 && exe.IndexOf(@"\SystemApps\", StringComparison.OrdinalIgnoreCase) < 0) { return null; }
        string id;
        if (byExe.TryGetValue(exe, out id)) { return id; }
        IntPtr p = Native.OpenProcess(0x1000, false, pid);
        if (p == IntPtr.Zero) { return null; }
        try
        {
            int n = 512;
            var sb = new StringBuilder(n);
            id = GetApplicationUserModelId(p, ref n, sb) == 0 ? sb.ToString() : null;
        }
        finally { Native.CloseHandle(p); }
        byExe[exe] = id;
        return id;
    }
}

static class Log
{
    static readonly string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\desktop.log");
    public static void Write(string text)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.Exists && info.Length > 256 * 1024) { info.Delete(); }
            File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + text + Environment.NewLine);
        }
        catch (Exception) { }
    }
}

// Light or dark like Windows ("Choose your mode"), and Windows' accent color (janos accent sets a Mac one).
static class Theme
{
    public static bool Dark = true;
    public static Color Bar, BarText, Highlight, MenuBack, MenuText, MenuDim, Line, DockBack, DockEdge, Dot, Accent;

    public static void Load()
    {
        Dark = true;
        Accent = Color.FromArgb(0, 122, 255);
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                if (v is int) { Dark = (int)v == 0; }
            }
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
            {
                object v = k == null ? null : k.GetValue("AccentColor");
                if (v is int) { int c = (int)v; Accent = Color.FromArgb(c & 0xFF, (c >> 8) & 0xFF, (c >> 16) & 0xFF); }
            }
        }
        catch (Exception) { }
        if (Dark)
        {
            Bar = Color.FromArgb(28, 28, 30); BarText = Color.FromArgb(242, 242, 244); Highlight = Color.FromArgb(70, 70, 76);
            MenuBack = Color.FromArgb(38, 38, 42); MenuText = Color.FromArgb(238, 238, 240); MenuDim = Color.FromArgb(140, 140, 146);
            Line = Color.FromArgb(66, 66, 72); DockBack = Color.FromArgb(240, 36, 36, 40); DockEdge = Color.FromArgb(70, 255, 255, 255);
            Dot = Color.FromArgb(225, 225, 230);
        }
        else
        {
            Bar = Color.FromArgb(240, 240, 243); BarText = Color.FromArgb(22, 22, 24); Highlight = Color.FromArgb(214, 214, 220);
            MenuBack = Color.FromArgb(250, 250, 252); MenuText = Color.FromArgb(22, 22, 24); MenuDim = Color.FromArgb(150, 150, 156);
            Line = Color.FromArgb(222, 222, 228); DockBack = Color.FromArgb(242, 246, 246, 248); DockEdge = Color.FromArgb(60, 0, 0, 0);
            Dot = Color.FromArgb(70, 70, 76);
        }
        // janos glass 0-100 (desktop.txt glass=): the Dock from clear to tinted
        int glass = Prefs.GetInt("glass", 45, 0, 100);
        DockBack = Color.FromArgb(110 + glass * 145 / 100, DockBack);
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // a rounded square whose corners flow into its sides (a superellipse): the shape of the Dock's icons
    public static GraphicsPath Squircle(RectangleF r)
    {
        const int n = 144;
        var pts = new PointF[n];
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        for (int i = 0; i < n; i++)
        {
            double a = i * 2 * Math.PI / n, c = Math.Cos(a), s = Math.Sin(a);
            pts[i] = new PointF(cx + (float)(Math.Sign(c) * Math.Pow(Math.Abs(c), 0.4) * r.Width / 2), cy + (float)(Math.Sign(s) * Math.Pow(Math.Abs(s), 0.4) * r.Height / 2));
        }
        var p = new GraphicsPath();
        p.AddPolygon(pts);
        return p;
    }
}

// Menus drawn in the JanOS colors: rounded highlight in the accent color, thin lines between groups.
class MenuLook : ToolStripProfessionalRenderer
{
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using (var b = new SolidBrush(Theme.MenuBack)) { e.Graphics.FillRectangle(b, e.AffectedBounds); }
    }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using (var p = new Pen(Theme.Line)) { e.Graphics.DrawRectangle(p, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1); }
    }
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using (var b = new SolidBrush(Theme.MenuBack)) { e.Graphics.FillRectangle(b, e.AffectedBounds); }
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) { return; }
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Round(new RectangleF(4, 1, e.Item.Width - 9, e.Item.Height - 3), 5))
        using (var b = new SolidBrush(Theme.Accent)) { e.Graphics.FillPath(b, path); }
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? Theme.MenuDim : (e.Item.Selected ? Color.White : Theme.MenuText);
        base.OnRenderItemText(e);
    }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using (var p = new Pen(Theme.Line)) { e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y); }
    }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item.Selected ? Color.White : Theme.MenuText;
        base.OnRenderArrow(e);
    }
}

static class Menus
{
    public static ContextMenuStrip New()
    {
        var m = new ContextMenuStrip();
        m.Renderer = new MenuLook();
        m.ShowImageMargin = false;
        m.ShowCheckMargin = false;
        m.Font = new Font("Segoe UI", 9.75f);
        m.Padding = new Padding(2, 5, 2, 5);
        m.HandleCreated += (s, e) => { int round = 2; Native.DwmSetWindowAttribute(m.Handle, 33, ref round, 4); };   // Windows 11: round corners
        return m;
    }
    public static ToolStripMenuItem Add(ContextMenuStrip m, string text, Action act, string keys = null)
    {
        var item = new ToolStripMenuItem(text);
        item.Padding = new Padding(8, 3, 8, 3);
        if (keys != null) { item.ShortcutKeyDisplayString = keys; }
        item.Click += (s, e) => { try { act(); } catch (Exception ex) { Log.Write("menu: " + text + ": " + ex.Message); } };
        m.Items.Add(item);
        return item;
    }
    public static void Line(ContextMenuStrip m) { m.Items.Add(new ToolStripSeparator()); }
    public static ContextMenuStrip Sub(ContextMenuStrip m, string text)
    {
        var sub = New();
        var item = new ToolStripMenuItem(text) { Padding = new Padding(8, 3, 8, 3), DropDown = sub };
        m.Items.Add(item);
        m.Disposed += (s, e) => sub.Dispose();
        return sub;
    }
    // a menu is thrown away some time after it closed: a click in one of its submenus is still being worked on then
    public static void Once(ContextMenuStrip m)
    {
        m.Closed += (s, e) =>
        {
            var t = new System.Windows.Forms.Timer { Interval = 5000 };
            t.Tick += (a, b) => { if (m.IsDisposed || !m.Visible) { t.Dispose(); m.Dispose(); } };
            t.Start();
        };
    }
    // what takes a moment to find out is asked only when the menu opens
    public static void Fill(ContextMenuStrip sub, Action fill)
    {
        bool done = false;
        sub.Items.Add(new ToolStripMenuItem("\u2026"));
        sub.Opening += (s, e) => { if (done) { return; } done = true; sub.Items.Clear(); fill(); e.Cancel = sub.Items.Count == 0; };
    }
}

static class Apps
{
    static readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public static readonly uint Self = (uint)Process.GetCurrentProcess().Id;
    // parts of Windows that have windows but are not apps to show in the Dock
    static readonly HashSet<string> notApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "applicationframehost.exe", "shellexperiencehost.exe", "startmenuexperiencehost.exe", "searchhost.exe", "searchapp.exe",
        "textinputhost.exe", "lockapp.exe", "systemsettingsbroker.exe", "janosdesktop.exe", "janosrun.exe", "janosprotect.exe" };

    public static string ExeOfPid(uint pid)
    {
        IntPtr h = Native.OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) { return null; }
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return Native.QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { Native.CloseHandle(h); }
    }
    public static string ClassOf(IntPtr h) { var sb = new StringBuilder(256); Native.GetClassName(h, sb, sb.Capacity); return sb.ToString(); }
    public static string TitleOf(IntPtr h) { var sb = new StringBuilder(512); Native.GetWindowText(h, sb, sb.Capacity); return sb.ToString(); }

    public static string NameOfExe(string exe)
    {
        if (string.IsNullOrEmpty(exe)) { return null; }
        string n;
        if (names.TryGetValue(exe, out n)) { return n; }
        n = null;
        if (Path.GetFileName(exe).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) { n = FilesWindow.On ? "Files" : "File Explorer"; return n; }
        else
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(exe);
                n = !string.IsNullOrWhiteSpace(v.FileDescription) ? v.FileDescription.Trim() : (!string.IsNullOrWhiteSpace(v.ProductName) ? v.ProductName.Trim() : null);
            }
            catch (Exception) { }
        }
        if (string.IsNullOrEmpty(n) || n.Length > 40) { n = Path.GetFileNameWithoutExtension(exe); }
        names[exe] = n;
        return n;
    }

    // The name the menu bar shows for the front window; null for JanOS Desktop's own windows (the name stays).
    public static string NameOfWindow(IntPtr h, out bool isApp)
    {
        isApp = false;
        uint pid;
        Native.GetWindowThreadProcessId(h, out pid);
        if (pid == Self)
        {
            // JanOS's own windows with a place in the Dock; the menu bar, the Dock and panels keep the name that was there
            string own = OwnKey(h);
            if (own == null) { return null; }
            isApp = true;
            return own == DockList.SettingsApp ? "JanOS Settings" : "Files";
        }
        string exe = ExeOfPid(pid);
        string file = exe == null ? "" : Path.GetFileName(exe).ToLowerInvariant();
        string cls = ClassOf(h);
        if (file == "explorer.exe") { isApp = cls == "CabinetWClass"; return isApp ? "File Explorer" : "Desktop"; }
        isApp = true;
        if (file == "applicationframehost.exe" || exe == null) { string t = TitleOf(h); return t.Length > 0 ? (t.Length > 40 ? t.Substring(0, 40) : t) : "App"; }
        return NameOfExe(exe);
    }

    public static bool IsAppWindow(IntPtr h)
    {
        if (!Native.IsWindowVisible(h) || Native.GetWindow(h, 4) != IntPtr.Zero) { return false; }
        int ex = Native.GetWindowLong(h, -20);
        if ((ex & 0x80) != 0 && (ex & 0x40000) == 0) { return false; }
        int cloaked;
        if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) { return false; }
        return Native.GetWindowTextLength(h) > 0;
    }

    public static readonly string Explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    // JanOS's own windows that count as apps: Files stands where File Explorer does, JanOS Settings where Settings does
    static string OwnKey(IntPtr h)
    {
        var f = Control.FromHandle(h);
        return f is FilesWindow ? Explorer : (f is SettingsWindow ? DockList.SettingsApp : null);
    }

    // what a window belongs to: a program's path, or shell:AppsFolder\<id> for a Store app; null when it is not an app's
    public static string KeyOf(IntPtr h, string exe, uint pid)
    {
        if (pid == Self) { return OwnKey(h); }
        if (exe == null) { return null; }
        string file = Path.GetFileName(exe);
        string id = file.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ? AppId.OfWindow(h) : AppId.OfProgram(exe, pid);
        if (id != null && id.IndexOf('!') > 0) { return @"shell:AppsFolder\" + id; }
        if (file.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && ClassOf(h) != "CabinetWClass") { return null; }
        return exe;
    }

    public static string KeyOf(IntPtr h)
    {
        uint pid;
        Native.GetWindowThreadProcessId(h, out pid);
        return KeyOf(h, pid == Self ? null : ExeOfPid(pid), pid);
    }

    // every app window, front to back, with the app it belongs to (File Explorer: its folder windows only)
    public static List<KeyValuePair<string, IntPtr>> Windows()
    {
        var list = new List<KeyValuePair<string, IntPtr>>();
        var exes = new Dictionary<uint, string>();
        Native.EnumWindows((h, l) =>
        {
            if (!IsAppWindow(h)) { return true; }
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            string exe;
            if (!exes.TryGetValue(pid, out exe)) { exe = pid == Self ? null : ExeOfPid(pid); exes[pid] = exe; }
            string key = KeyOf(h, exe, pid);
            if (key == null) { return true; }
            list.Add(new KeyValuePair<string, IntPtr>(key, h));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static bool IsNotApp(string exe) { return !exe.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && notApps.Contains(Path.GetFileName(exe)); }

    public static void Bring(IntPtr h)
    {
        if (Native.IsIconic(h))
        {
            if (Genie.Restore(h, WinKey.Front)) { return; }      // out of the Dock, and then to the front
            Native.ShowWindow(h, 9);
        }
        Native.SetForegroundWindow(h);
    }

    public static void Minimize(IntPtr h) { if (!Genie.Minimize(h)) { Native.ShowWindow(h, 6); } }

    public static void Open(string path, string args = null)
    {
        try
        {
            if (path.StartsWith("janos:", StringComparison.OrdinalIgnoreCase)) { Program.Part(path.Substring(6)); return; }
            // a Windows Settings page JanOS opens on purpose stays open (it is not sent to JanOS Settings)
            if (path.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)) { WinSettings.AllowUntil = DateTime.Now.AddSeconds(20); }
            if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) { Process.Start("explorer.exe", "\"" + path + "\""); }
            else
            {
                var si = new ProcessStartInfo(path) { UseShellExecute = true };
                if (args != null) { si.Arguments = args; }
                Process.Start(si);
            }
        }
        catch (Exception ex) { Log.Write("could not open " + path + ": " + ex.Message); }
    }

    // the program a shortcut runs (null when it is not a plain program, as a web app or a Store app)
    public static string LinkTarget(string lnk)
    {
        object shell = null, link = null;
        try
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            shell = Activator.CreateInstance(t);
            link = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            string target = (string)link.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null);
            if (string.IsNullOrEmpty(target) || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { return null; }
            if (Path.GetFileName(target).Equals("chrome_proxy.exe", StringComparison.OrdinalIgnoreCase)) { return null; }
            return target;
        }
        catch (Exception) { return null; }
        finally
        {
            if (link != null) { Marshal.ReleaseComObject(link); }
            if (shell != null) { Marshal.ReleaseComObject(shell); }
        }
    }

    public static void Keys(params byte[] keys)
    {
        foreach (byte k in keys) { Native.keybd_event(k, 0, 0, UIntPtr.Zero); }
        for (int i = keys.Length - 1; i >= 0; i--) { Native.keybd_event(keys[i], 0, 2, UIntPtr.Zero); }
    }
}

static class Icons
{
    static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

    public static Bitmap Get(string path, int size)
    {
        Bitmap b;
        string key = path + "|" + size;
        if (cache.TryGetValue(key, out b)) { return b; }
        b = Raw(path, size);
        cache[key] = b;
        return b;
    }

    // a new picture each time, for the caller alone (any thread)
    public static Bitmap Raw(string path, int size) { return FromShell(path, size, 0x4) ?? FromAssociated(path) ?? Blank(size); }

    // a file's thumbnail (what is in it), or its icon when Windows has none
    public static Bitmap Thumbnail(string path, int size) { return FromShell(path, size, 0) ?? Raw(path, size); }

    public static void Forget(string path)
    {
        foreach (string k in cache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList()) { cache.Remove(k); }
    }

    static Bitmap FromShell(string path, int size, int flags)
    {
        Native.IShellItemImageFactory f = null;
        IntPtr hbm = IntPtr.Zero;
        try
        {
            string parse = path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? path : Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
            Native.SHCreateItemFromParsingName(parse, IntPtr.Zero, typeof(Native.IShellItemImageFactory).GUID, out f);
            if (f.GetImage(new Native.SIZE { cx = size, cy = size }, flags, out hbm) != 0 || hbm == IntPtr.Zero) { return null; }
            return FromHBitmap(hbm);
        }
        catch (Exception) { return null; }
        finally
        {
            if (hbm != IntPtr.Zero) { Native.DeleteObject(hbm); }
            if (f != null) { Marshal.ReleaseComObject(f); }
        }
    }

    // keeps the see-through edges of the icon (Image.FromHbitmap would make them black)
    static Bitmap FromHBitmap(IntPtr hbm)
    {
        var ds = new Native.DIBSECTION();
        if (Native.GetObjectDib(hbm, Marshal.SizeOf(typeof(Native.DIBSECTION)), ref ds) == 0 || ds.dsBm.bmBits == IntPtr.Zero || ds.dsBm.bmBitsPixel != 32)
        {
            return Image.FromHbitmap(hbm);
        }
        int w = ds.dsBm.bmWidth, h = ds.dsBm.bmHeight, stride = ds.dsBm.bmWidthBytes;
        bool bottomUp = ds.dsBmih.biHeight > 0;
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        var row = new byte[stride];
        bool anyAlpha = false, straight = false;
        for (int y = 0; y < h; y++)
        {
            Marshal.Copy(new IntPtr(ds.dsBm.bmBits.ToInt64() + (long)(bottomUp ? h - 1 - y : y) * stride), row, 0, stride);
            for (int x = 3; x < stride && !anyAlpha; x += 4) { if (row[x] != 0) { anyAlpha = true; } }
            // a color brighter than its alpha: this picture is not multiplied by its alpha (Windows gives both kinds)
            for (int x = 0; x + 3 < stride && !straight; x += 4) { byte a = row[x + 3]; if (a != 0 && (row[x] > a || row[x + 1] > a || row[x + 2] > a)) { straight = true; } }
            Marshal.Copy(row, 0, new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), Math.Min(stride, data.Stride));
        }
        bmp.UnlockBits(data);
        if (!anyAlpha) { bmp.Dispose(); return Image.FromHbitmap(hbm); }
        if (straight)
        {
            data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            var line = new byte[w * 4];
            for (int y = 0; y < h; y++)
            {
                var at = new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride);
                Marshal.Copy(at, line, 0, line.Length);
                for (int x = 0; x < line.Length; x += 4) { int a = line[x + 3]; for (int c = 0; c < 3; c++) { line[x + c] = (byte)((line[x + c] * a + 127) / 255); } }
                Marshal.Copy(line, 0, at, line.Length);
            }
            bmp.UnlockBits(data);
        }
        return bmp;
    }

    static Bitmap FromAssociated(string path)
    {
        try
        {
            if (!File.Exists(path)) { return null; }
            using (var i = Icon.ExtractAssociatedIcon(path)) { return i == null ? null : i.ToBitmap(); }
        }
        catch (Exception) { return null; }
    }

    static Bitmap Blank(int size)
    {
        var b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b))
        using (var path = Theme.Round(new RectangleF(size * 0.1f, size * 0.1f, size * 0.8f, size * 0.8f), size * 0.2f))
        using (var brush = new SolidBrush(Color.FromArgb(150, 150, 156)))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPath(brush, path);
        }
        return b;
    }
}

// ---------------------------------------------------------------- several screens
// Where the screens are, the main one first. Every part of JanOS Desktop asks here, so a screen that is plugged in, taken
// away or turned works the same everywhere. A preview's -screens "x,y,w,h;x,y,w,h" pretends others, for tests.
static class Displays
{
    static List<Rectangle> pretend;
    public static bool Pretending { get { return pretend != null; } }

    public static void Pretend(string list)
    {
        pretend = new List<Rectangle>();
        foreach (string one in list.Split(';'))
        {
            var n = one.Split(',').Select(x => int.Parse(x.Trim(), CultureInfo.InvariantCulture)).ToArray();
            pretend.Add(new Rectangle(n[0], n[1], n[2], n[3]));
        }
    }

    public static List<Rectangle> All
    {
        get { return pretend != null ? pretend.ToList() : Screen.AllScreens.OrderByDescending(s => s.Primary).Select(s => s.Bounds).Distinct().ToList(); }
    }
    public static Rectangle Main { get { return pretend != null ? pretend[0] : Screen.PrimaryScreen.Bounds; } }
    public static bool Several { get { return All.Count > 1; } }

    // the screen a point is on, or the nearest one
    public static Rectangle At(Point p) { return Near(All, p); }
    public static Rectangle Near(List<Rectangle> all, Point p)
    {
        return all.OrderBy(r =>
        {
            long dx = p.X < r.Left ? r.Left - p.X : p.X >= r.Right ? p.X - r.Right + 1 : 0, dy = p.Y < r.Top ? r.Top - p.Y : p.Y >= r.Bottom ? p.Y - r.Bottom + 1 : 0;
            return dx * dx + dy * dy;
        }).First();
    }
    // the screen someone is working on: where the pointer is
    public static Rectangle Here { get { return At(Cursor.Position); } }

    // the part of a screen apps can use
    public static Rectangle Free(Rectangle screen) { return pretend != null ? screen : Screen.FromRectangle(screen).WorkingArea; }

    // after the screens changed: the same screen if it is still there, the one that is there now, or the main one
    public static Rectangle Again(Rectangle was) { return Again(All, was); }
    public static Rectangle Again(List<Rectangle> all, Rectangle was)
    {
        if (all.Contains(was)) { return was; }
        var best = all[0];
        long most = 0;
        foreach (var r in all) { var i = Rectangle.Intersect(r, was); long a = (long)i.Width * i.Height; if (a > most) { most = a; best = r; } }
        return best;
    }

    // a side of a screen that no other screen touches at this point: the pointer stops there
    static bool Open(List<Rectangle> all, Point outside) { return !all.Any(r => r.Contains(outside)); }

    // the corners (0 top left, 1 top right, 2 bottom left, 3 bottom right) where the pointer stops both ways
    public static bool Corner(List<Rectangle> all, Rectangle s, int i)
    {
        int x = i % 2 == 0 ? s.Left : s.Right - 1, y = i < 2 ? s.Top : s.Bottom - 1;
        return Open(all, new Point(i % 2 == 0 ? x - 1 : x + 1, y)) && Open(all, new Point(x, i < 2 ? y - 1 : y + 1));
    }

    // whether an app fills this whole screen (a video, a game, a presentation): the app in front, or the one seen in
    // the screen's middle, which stays there while another screen is used
    public static bool Covered(Rectangle screen)
    {
        return Fills(Native.GetForegroundWindow(), screen) || Fills(GetAncestor(WindowFromPoint(new Point(screen.X + screen.Width / 2, screen.Y + screen.Height / 2)), 2), screen);
    }

    static bool Fills(IntPtr h, Rectangle screen)
    {
        Native.RECT r;
        uint pid;
        if (h == IntPtr.Zero || !Native.GetWindowRect(h, out r)) { return false; }
        GetWindowThreadProcessId(h, out pid);
        if (pid == self) { return false; }
        var s = new StringBuilder(64);
        GetClassName(h, s, 64);
        string c = s.ToString();
        if (c == "Progman" || c == "WorkerW" || c == "XamlExplorerHostIslandWindow") { return false; }
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom).Contains(screen);
    }
    static readonly uint self = (uint)Process.GetCurrentProcess().Id;
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, int kind);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

    // ---- each screen can have its own wallpaper
    [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")] class DesktopWallpaperClass { }
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        [PreserveSig] int SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string file);
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] out string file);
        [PreserveSig] int GetMonitorDevicePathAt(uint i, [MarshalAs(UnmanagedType.LPWStr)] out string monitor);
        [PreserveSig] int GetMonitorDevicePathCount(out uint n);
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out Native.RECT r);
    }

    // the picture on one screen; null when there is one for all
    public static string Picture(Rectangle screen)
    {
        if (pretend != null || !Several) { return null; }
        IDesktopWallpaper w = null;
        try
        {
            w = (IDesktopWallpaper)new DesktopWallpaperClass();
            uint n;
            if (w.GetMonitorDevicePathCount(out n) != 0) { return null; }
            var there = new List<KeyValuePair<Rectangle, string>>();
            for (uint i = 0; i < n; i++)
            {
                string id;
                Native.RECT r;
                if (w.GetMonitorDevicePathAt(i, out id) == 0 && w.GetMonitorRECT(id, out r) == 0) { there.Add(new KeyValuePair<Rectangle, string>(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), id)); }
            }
            // the same place, or (screens with different scales are counted differently) the same position in the row
            string mine = there.Where(t => t.Key == screen).Select(t => t.Value).FirstOrDefault();
            var all = All;
            if (mine == null && there.Count == all.Count) { mine = there.OrderBy(t => t.Key.X).ThenBy(t => t.Key.Y).ElementAt(all.OrderBy(r => r.X).ThenBy(r => r.Y).ToList().IndexOf(screen)).Value; }
            string file;
            return mine != null && w.GetWallpaper(mine, out file) == 0 && !string.IsNullOrEmpty(file) ? file : null;
        }
        catch (Exception ex) { Log.Write("wallpaper of a screen: " + ex.Message); return null; }
        finally { if (w != null) { Marshal.ReleaseComObject(w); } }
    }

    // show the same on all screens, or go on from one to the next
    [DllImport("user32.dll")] static extern int SetDisplayConfig(uint paths, IntPtr p, uint modes, IntPtr m, uint flags);
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] byte[] p, ref uint modes, [Out] byte[] m, out int topology);
    public static bool Arrange(bool mirror) { return SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, 0x80 | (mirror ? 2u : 4u)) == 0; }
    // 1 one screen only, 2 mirrored, 4 extended, 8 the other screen only
    public static int Arrangement()
    {
        uint p, m;
        int t;
        if (GetDisplayConfigBufferSizes(4, out p, out m) != 0) { return 1; }
        return QueryDisplayConfig(4, ref p, new byte[p * 72], ref m, new byte[m * 64], out t) == 0 ? t : 1;
    }

    // for tests: how the pretended screens look, one picture
    public static void Shot(string file, List<MenuBar> bars, DockBar dock)
    {
        var all = All;
        var v = all.Aggregate(Rectangle.Union);
        using (var img = new Bitmap(v.Width, v.Height)) using (var g = Graphics.FromImage(img))
        {
            g.Clear(Color.Black);
            foreach (var s in all) { using (var w = Wallpaper.Strip(s, s.Height)) { g.DrawImageUnscaled(w, s.X - v.X, s.Y - v.Y); } }
            foreach (var b in bars) { using (var one = new Bitmap(b.Width, b.Height)) { b.DrawToBitmap(one, new Rectangle(Point.Empty, one.Size)); g.DrawImageUnscaled(one, b.Place.X - v.X, b.Place.Y - v.Y); } }
            if (dock.Last != null) { g.DrawImageUnscaled(dock.Last, dock.LastAt.X - v.X, dock.LastAt.Y - v.Y); }
            img.Save(file, ImageFormat.Png);
        }
    }
}

// A thin line at the edge of every screen without the Dock: the pointer held there for a moment brings the Dock over.
class DockEdge : Form
{
    static readonly List<DockEdge> lines = new List<DockEdge>();
    readonly Rectangle screen;
    readonly System.Windows.Forms.Timer hold = new System.Windows.Forms.Timer { Interval = 350 };

    public static void Set(Rectangle home, string edge, bool on)
    {
        foreach (var l in lines) { l.hold.Dispose(); l.Dispose(); }
        lines.Clear();
        if (!on || Program.Hidden) { return; }
        foreach (var s in Displays.All.Where(x => x != home))
        {
            var l = new DockEdge(s);
            lines.Add(l);
            l.Show();
            using (var b = new Bitmap(edge == "bottom" ? s.Width : 2, edge == "bottom" ? 2 : s.Height, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(b)) { g.Clear(Color.FromArgb(1, 0, 0, 0)); }
                Layered.Apply(l, b, edge == "bottom" ? new Point(s.Left, s.Bottom - 2) : new Point(edge == "left" ? s.Left : s.Right - 2, s.Top));
            }
        }
    }

    DockEdge(Rectangle screen)
    {
        this.screen = screen;
        Text = "JanOS Dock Edge";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        hold.Tick += (s, e) =>
        {
            hold.Stop();
            // still there, nothing being dragged, and no video or game filling that screen
            if (!Bounds.Contains(Cursor.Position) || Control.MouseButtons != MouseButtons.None || Displays.Covered(screen) || DockBar.Current == null) { return; }
            var to = screen;
            DockBar.Current.BeginInvoke(new Action(() => DockBar.Current.MoveTo(to)));
        };
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8; return cp; } }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hold.Stop(); hold.Start(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hold.Stop(); }
}

// A strip of a screen kept for JanOS Desktop: maximized windows stop at the menu bar and above the Dock.
class AppBar
{
    readonly Form form;
    readonly uint edge;     // 0 = left, 1 = top, 2 = right, 3 = bottom
    public uint Edge { get { return edge; } }
    int size;
    bool on;
    public readonly uint Message = Native.RegisterWindowMessage("JanOSDesktopAppBar");
    public Rectangle Rect;

    public Rectangle Screen;        // the screen it is on

    public AppBar(Form form, uint edge, int size, Rectangle screen) { this.form = form; this.edge = edge; this.size = size; Screen = screen; Register(); }

    public void Register()
    {
        var a = Data();
        a.uCallbackMessage = Message;
        Native.SHAppBarMessage(0, ref a);
        on = true;
        Place();
    }

    public void Resize(int newSize) { if (newSize != size) { size = newSize; Place(); } }

    public void Place()
    {
        if (!on) { return; }
        // Explorer counts in real pixels; Windows shows this program a screen with another scale in its own measure.
        // So the strip is asked for in real pixels, and kept here in this program's.
        var s = Screen;
        double k = 1;
        IntPtr was = IntPtr.Zero;
        try
        {
            var r = new Native.RECT { Left = Screen.Left, Top = Screen.Top, Right = Screen.Right, Bottom = Screen.Bottom };
            IntPtr mon = MonitorFromRect(ref r, 2);
            was = SetThreadDpiAwarenessContext(new IntPtr(-3));
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (was != IntPtr.Zero && GetMonitorInfo(mon, ref info))
            {
                s = Rectangle.FromLTRB(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom);
                k = (edge == 1 || edge == 3 ? s.Height / (double)Screen.Height : s.Width / (double)Screen.Width);
            }
        }
        catch (EntryPointNotFoundException) { }      // Windows 10 before 1607
        int size = (int)Math.Round(this.size * k);
        var a = Data();
        a.uEdge = edge;
        a.rc.Left = s.Left; a.rc.Right = s.Right; a.rc.Top = s.Top; a.rc.Bottom = s.Bottom;
        if (edge == 0) { a.rc.Right = s.Left + size; }
        else if (edge == 1) { a.rc.Bottom = s.Top + size; }
        else if (edge == 2) { a.rc.Left = s.Right - size; }
        else { a.rc.Top = s.Bottom - size; }
        Native.SHAppBarMessage(2, ref a);
        if (edge == 0) { a.rc.Right = a.rc.Left + size; }
        else if (edge == 1) { a.rc.Bottom = a.rc.Top + size; }
        else if (edge == 2) { a.rc.Left = a.rc.Right - size; }
        else { a.rc.Top = a.rc.Bottom - size; }
        Native.SHAppBarMessage(3, ref a);
        if (was != IntPtr.Zero) { SetThreadDpiAwarenessContext(was); }
        Rect = k == 1 && s == Screen ? Rectangle.FromLTRB(a.rc.Left, a.rc.Top, a.rc.Right, a.rc.Bottom)
            : Rectangle.FromLTRB(Back(a.rc.Left, s.Left, Screen.Left, k), Back(a.rc.Top, s.Top, Screen.Top, k), Back(a.rc.Right, s.Left, Screen.Left, k), Back(a.rc.Bottom, s.Top, Screen.Top, k));
    }

    static int Back(int real, int realStart, int start, double k) { return start + (int)Math.Round((real - realStart) / k); }

    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public Native.RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref Native.RECT r, int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO info);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    public void Remove()
    {
        if (!on) { return; }
        var a = Data();
        Native.SHAppBarMessage(1, ref a);
        on = false;
    }

    Native.APPBARDATA Data()
    {
        var a = new Native.APPBARDATA();
        a.cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA));
        a.hWnd = form.Handle;
        return a;
    }

    // true when the message was for the app bar; fullScreen(true) when an app goes full screen, (false) when it ends
    public bool Handle(ref Message m, Action moved, Action<bool> fullScreen)
    {
        if (m.Msg != (int)Message) { return false; }
        int code = m.WParam.ToInt32();
        if (code == 1) { Place(); if (moved != null) { moved(); } }
        else if (code == 2 && fullScreen != null) { fullScreen(m.LParam != IntPtr.Zero); }
        return true;
    }
}

// The wallpaper as Windows draws it at the top of the main screen. The menu bar draws its strip of it behind its text,
// so the bar looks see-through (apps never cover that strip, so it is always what is behind the bar).
static class Wallpaper
{
    public static Bitmap Strip(Rectangle screen, int height)
    {
        var bmp = new Bitmap(Math.Max(1, screen.Width), Math.Max(1, height), PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            int c = Native.GetSysColor(1);
            g.Clear(Color.FromArgb(c & 0xFF, (c >> 8) & 0xFF, (c >> 16) & 0xFF));
            try
            {
                var sb = new StringBuilder(1024);
                Native.SystemParametersInfo(0x73, (uint)sb.Capacity, sb, 0);
                string path = Displays.Picture(screen) ?? sb.ToString();
                if (path.Length == 0 || !File.Exists(path)) { return bmp; }
                string style = "10";
                bool tile = false;
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                {
                    if (k != null) { style = Convert.ToString(k.GetValue("WallpaperStyle", "10")); tile = Convert.ToString(k.GetValue("TileWallpaper", "0")) == "1"; }
                }
                using (var img = Load(path))
                {
                    if (img == null) { return bmp; }
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    float iw = img.Width, ih = img.Height, sw = screen.Width, sh = screen.Height;
                    if (tile)
                    {
                        for (int x = 0; x < sw; x += img.Width) { g.DrawImage(img, x, 0, iw, ih); }
                        return bmp;
                    }
                    RectangleF d;
                    if (style == "2") { d = new RectangleF(0, 0, sw, sh); }                                   // stretch
                    else if (style == "0") { d = new RectangleF((sw - iw) / 2, (sh - ih) / 2, iw, ih); }      // center
                    else if (style == "22" && Displays.Several)                                                // one picture across all screens
                    {
                        var whole = Displays.All.Aggregate(Rectangle.Union);
                        float f = Math.Max(whole.Width / iw, whole.Height / ih);
                        d = new RectangleF((whole.Width - iw * f) / 2 + whole.X - screen.X, (whole.Height - ih * f) / 2 + whole.Y - screen.Y, iw * f, ih * f);
                    }
                    else
                    {
                        float f = style == "6" ? Math.Min(sw / iw, sh / ih) : Math.Max(sw / iw, sh / ih);   // fit, or fill
                        d = new RectangleF((sw - iw * f) / 2, (sh - ih * f) / 2, iw * f, ih * f);
                    }
                    float top = Math.Max(0, d.Top), bottom = Math.Min(height, d.Bottom);
                    if (bottom > top)
                    {
                        float k = ih / d.Height;
                        using (var wrap = new ImageAttributes())
                        {
                            wrap.SetWrapMode(WrapMode.TileFlipXY);   // no light edge where the picture is cut
                            var dst = new Rectangle((int)Math.Round(d.Left), (int)top, (int)Math.Round(d.Width), (int)Math.Ceiling(bottom - top));
                            g.DrawImage(img, dst, 0, (top - d.Top) * k, iw, (bottom - top) * k, GraphicsUnit.Pixel, wrap);
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write("wallpaper: " + ex.Message); }
        }
        return bmp;
    }

    // The whole wallpaper, small and blurred: what shows through frosted glass (the Dock, the Apps grid, Overview).
    // Made once for each screen and kept until the wallpaper or the screens change (about 200 KB).
    static readonly Dictionary<Rectangle, Bitmap> softs = new Dictionary<Rectangle, Bitmap>();
    public static void Forget() { softs.Clear(); }

    public static Bitmap Soft(Rectangle screen)
    {
        Bitmap soft;
        if (softs.TryGetValue(screen, out soft)) { return soft; }
        int w = Math.Max(16, screen.Width / 8), h = Math.Max(16, screen.Height / 8);
        var b = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        using (var full = Strip(screen, screen.Height))
        using (var g = Graphics.FromImage(b))
        using (var wrap = new ImageAttributes())
        {
            wrap.SetWrapMode(WrapMode.TileFlipXY);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(full, new Rectangle(0, 0, w, h), 0, 0, full.Width, full.Height, GraphicsUnit.Pixel, wrap);
        }
        Blur(b, 4);
        softs[screen] = b;
        return b;
    }

    // three passes of a box blur: close to a real (Gaussian) one, in a few milliseconds
    static void Blur(Bitmap b, int radius)
    {
        int w = b.Width, h = b.Height;
        var px = new int[w * h];
        var to = new int[w * h];
        var data = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        Marshal.Copy(data.Scan0, px, 0, px.Length);
        for (int pass = 0; pass < 3; pass++) { Box(px, to, w, h, radius, 1, w); Box(to, px, h, w, radius, w, 1); }
        Marshal.Copy(px, 0, data.Scan0, px.Length);
        b.UnlockBits(data);
    }

    // one direction: "length" pixels in a line, "lines" of them; the steps between pixels and between lines
    static void Box(int[] from, int[] to, int length, int lines, int radius, int step, int lineStep)
    {
        int n = radius * 2 + 1;
        for (int l = 0; l < lines; l++)
        {
            int start = l * lineStep, r = 0, g = 0, bl = 0;
            for (int i = -radius; i <= radius; i++) { int c = from[start + Math.Max(0, Math.Min(length - 1, i)) * step]; r += (c >> 16) & 255; g += (c >> 8) & 255; bl += c & 255; }
            for (int i = 0; i < length; i++)
            {
                to[start + i * step] = ((r / n) << 16) | ((g / n) << 8) | (bl / n);
                int a = from[start + Math.Min(length - 1, i + radius + 1) * step], o = from[start + Math.Max(0, i - radius) * step];
                r += ((a >> 16) & 255) - ((o >> 16) & 255); g += ((a >> 8) & 255) - ((o >> 8) & 255); bl += (a & 255) - (o & 255);
            }
        }
    }

    // a full-screen picture of it, darker or lighter: the background of the Apps grid and Overview
    public static Bitmap Backdrop(Rectangle screen, Color veil)
    {
        var b = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        using (var wrap = new ImageAttributes())
        using (var v = new SolidBrush(veil))
        {
            wrap.SetWrapMode(WrapMode.TileFlipXY);
            var s = Soft(screen);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(s, new Rectangle(0, 0, b.Width, b.Height), 0, 0, s.Width, s.Height, GraphicsUnit.Pixel, wrap);
            g.FillRectangle(v, 0, 0, b.Width, b.Height);
        }
        return b;
    }

    // the picture, or Windows' own converted copy of it (Windows shows AVIF, HEIC and others .NET cannot read)
    static Image Load(string path)
    {
        string copy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        foreach (string f in new[] { path, copy })
        {
            try
            {
                if (File.Exists(f)) { return Image.FromStream(new MemoryStream(File.ReadAllBytes(f)), false, false); }
            }
            catch (Exception) { }
        }
        Log.Write("wallpaper: no picture JanOS can read (" + Path.GetExtension(path) + ")");
        return null;
    }

    // whether dark text reads better on it than white text
    public static bool IsLight(Bitmap b)
    {
        double sum = 0;
        int n = 0;
        for (int x = 2; x < b.Width; x += Math.Max(1, b.Width / 160))
        {
            for (int y = 1; y < b.Height; y += Math.Max(1, b.Height / 4))
            {
                var c = b.GetPixel(x, y);
                sum += 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
                n++;
            }
        }
        return n > 0 && sum / n > 150;
    }
}

// The network the PC is on: 0 none, 1 Wi-Fi, 2 cable. Windows says when it changes; nothing is checked on a timer.
static class Net
{
    public static int State = -1;
    public static event Action Changed;

    public static void Start()
    {
        NetworkChange.NetworkAddressChanged += (s, e) => Later();
        NetworkChange.NetworkAvailabilityChanged += (s, e) => Later();
        Later();
    }

    static void Later()
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            int st = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) { continue; }
                    string d = (ni.Description + " " + ni.Name).ToLowerInvariant();
                    if (d.Contains("virtual") || d.Contains("hyper-v") || d.Contains("vmware") || d.Contains("vethernet") || d.Contains("loopback") || d.Contains("bluetooth") || d.Contains("tap-") || d.Contains("wsl")) { continue; }
                    bool gateway = ni.GetIPProperties().GatewayAddresses.Count > 0;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && gateway) { st = 1; break; }
                    if (gateway && (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet)) { st = 2; }
                }
            }
            catch (Exception ex) { Log.Write("network: " + ex.Message); }
            if (st != State) { State = st; if (Changed != null) { Changed(); } }
        });
    }
}

// Small drawings for the menu bar, Search and Settings (JanOS's own; Windows' icon font for the Settings tiles).
static class Glyphs
{
    static string iconFont;

    public static string IconFont
    {
        get
        {
            if (iconFont == null)
            {
                using (var fonts = new InstalledFontCollection())
                {
                    iconFont = fonts.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
                }
            }
            return iconFont;
        }
    }

    public static void Wifi(Graphics g, RectangleF r, Color c, float scale)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = r.X + r.Width / 2, by = r.Bottom - scale;
        using (var p = new Pen(c, 1.7f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            for (int i = 1; i <= 3; i++)
            {
                float rad = r.Height * (0.36f + 0.32f * (i - 1));
                g.DrawArc(p, cx - rad, by - rad, rad * 2, rad * 2, 225, 90);
            }
        }
        using (var b = new SolidBrush(c)) { g.FillEllipse(b, cx - 1.6f * scale, by - 1.8f * scale, 3.2f * scale, 3.2f * scale); }
    }

    public static void Wired(Graphics g, RectangleF r, Color c, float scale)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cy = r.Y + r.Height / 2, h = r.Height * 0.3f;
        using (var p = new Pen(c, 1.6f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawLines(p, new[] { new PointF(r.X + h, cy - h), new PointF(r.X, cy), new PointF(r.X + h, cy + h) });
            g.DrawLines(p, new[] { new PointF(r.Right - h, cy - h), new PointF(r.Right, cy), new PointF(r.Right - h, cy + h) });
        }
        using (var b = new SolidBrush(c))
        {
            for (int i = -1; i <= 1; i++) { g.FillEllipse(b, r.X + r.Width / 2 + i * 3.6f * scale - 1.3f * scale, cy - 1.3f * scale, 2.6f * scale, 2.6f * scale); }
        }
    }

    // two switches: the quick settings
    public static void Switches(Graphics g, RectangleF r, Color c, float scale)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = r.Height * 0.42f;
        using (var p = new Pen(c, 1.4f * scale))
        using (var b = new SolidBrush(c))
        {
            for (int i = 0; i < 2; i++)
            {
                var pill = new RectangleF(r.X, i == 0 ? r.Y : r.Bottom - h, r.Width, h);
                using (var path = Theme.Round(pill, h / 2)) { g.DrawPath(p, path); }
                float k = h - 3.2f * scale;
                float kx = i == 0 ? pill.X + 1.6f * scale : pill.Right - 1.6f * scale - k;
                g.FillEllipse(b, kx, pill.Y + 1.6f * scale, k, k);
            }
        }
    }

    public static void Chevron(Graphics g, RectangleF r, Color c, float scale, bool left)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, w = r.Width * 0.22f, h = r.Height * 0.36f;
        using (var p = new Pen(c, 1.8f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            if (left) { g.DrawLines(p, new[] { new PointF(cx + w, cy - h), new PointF(cx - w, cy), new PointF(cx + w, cy + h) }); }
            else { g.DrawLines(p, new[] { new PointF(cx - w, cy - h), new PointF(cx + w, cy), new PointF(cx - w, cy + h) }); }
        }
    }

    // four little squares: the apps
    public static void Grid(Graphics g, RectangleF r, Color c)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = r.Width * 0.42f, gap = r.Width - s * 2;
        using (var b = new SolidBrush(c))
        {
            for (int i = 0; i < 4; i++)
            {
                using (var path = Theme.Round(new RectangleF(r.X + (i % 2) * (s + gap), r.Y + (i / 2) * (s + gap), s, s), s * 0.3f)) { g.FillPath(b, path); }
            }
        }
    }

    // a colored rounded tile with a white symbol from Windows' icon font
    public static void Tile(Graphics g, Rectangle r, Color back, string symbol)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Round(r, r.Width * 0.24f))
        using (var b = new LinearGradientBrush(r, Lighter(back, 0.18f), back, LinearGradientMode.Vertical))
        {
            g.FillPath(b, path);
        }
        using (var f = new Font(IconFont, r.Height * 0.54f, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(Color.White))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            var hint = g.TextRenderingHint;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.DrawString(symbol, f, b, new RectangleF(r.X, r.Y + r.Height * 0.02f, r.Width, r.Height), fmt);
            g.TextRenderingHint = hint;
        }
    }

    public static Color Lighter(Color c, float k)
    {
        return Color.FromArgb(c.A, (int)(c.R + (255 - c.R) * k), (int)(c.G + (255 - c.G) * k), (int)(c.B + (255 - c.B) * k));
    }
}

// Puts a 32-bit picture with see-through parts on a layered window (the Dock, Search).
static class Layered
{
    public static void Apply(Form form, Bitmap bmp, Point pos) { Apply(form, bmp, pos, 255); }

    public static void Apply(Form form, Bitmap bmp, Point pos, byte alpha)
    {
        IntPtr screen = Native.GetDC(IntPtr.Zero), mem = Native.CreateCompatibleDC(screen), hbm = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            hbm = bmp.GetHbitmap(Color.FromArgb(0));
            old = Native.SelectObject(mem, hbm);
            var size = new Native.SIZE { cx = bmp.Width, cy = bmp.Height };
            var src = new Native.POINT();
            var dst = new Native.POINT { X = pos.X, Y = pos.Y };
            var blend = new Native.BLENDFUNCTION { Op = 0, Flags = 0, Alpha = alpha, Format = 1 };
            Native.UpdateLayeredWindow(form.Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2);
            form.SetBounds(pos.X, pos.Y, bmp.Width, bmp.Height, BoundsSpecified.All);
        }
        finally
        {
            Native.ReleaseDC(IntPtr.Zero, screen);
            if (hbm != IntPtr.Zero) { Native.SelectObject(mem, old); Native.DeleteObject(hbm); }
            Native.DeleteDC(mem);
        }
    }
}

// ---------------------------------------------------------------- icons as rounded tiles
// Every icon in the Dock and the Apps grid is one rounded square of the same size (dock_icons=windows: Windows' own
// icons as they are). JanOS draws its own pictures for its own parts and for the apps that come with Windows; every
// other app keeps its own icon: a square icon fills the tile, any other shape sits on a plain one.
static class Tiles
{
    static readonly Dictionary<string, Bitmap> made = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static readonly System.Collections.Concurrent.BlockingCollection<Action> jobs = new System.Collections.Concurrent.BlockingCollection<Action>();
    static Thread worker;
    public static bool TrashFull;

    public static bool On { get { return !Prefs.Get("dock_icons", "mac").Equals("windows", StringComparison.OrdinalIgnoreCase); } }

    // the shell's pictures are read on one background thread of the kind the shell wants (single-threaded apartment)
    public static void Work(Action job)
    {
        lock (made)
        {
            if (worker == null)
            {
                worker = new Thread(() =>
                {
                    foreach (var j in jobs.GetConsumingEnumerable()) { try { j(); } catch (Exception ex) { Log.Write("pictures: " + ex.Message); } }
                });
                worker.IsBackground = true;
                worker.Priority = ThreadPriority.BelowNormal;
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
            }
        }
        jobs.Add(job);
    }

    static string Key(string path, int size)
    {
        string kind = Kind(path);
        return (On ? "m|" : "w|") + path + "|" + size + (kind == "calendar" ? "|" + DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : "") + (kind == "trash" && TrashFull ? "|full" : "");
    }

    // the picture if it is made already, else null
    public static Bitmap Ready(string path, int size) { Bitmap b; lock (made) { return made.TryGetValue(Key(path, size), out b) ? b : null; } }

    public static Bitmap Get(string path, int size)
    {
        var b = Ready(path, size);
        if (b != null) { return b; }
        b = Make(path, size);
        lock (made) { made[Key(path, size)] = b; }
        return b;
    }

    // makes it in the background; done runs there
    public static void Later(string path, int size, Action done)
    {
        string key = Key(path, size);
        lock (made) { if (made.ContainsKey(key) || !asked.Add(key)) { return; } }
        Work(() =>
        {
            try { Get(path, size); }
            finally { lock (made) { asked.Remove(key); } }
            if (done != null) { done(); }
        });
    }

    // pictures of other sizes are let go (the Dock's size changed)
    public static void KeepSizes(params int[] sizes)
    {
        lock (made) { foreach (string k in made.Keys.Where(k => !sizes.Any(s => k.IndexOf("|" + s, StringComparison.Ordinal) > 0)).ToList()) { made.Remove(k); } }
    }

    // what JanOS draws by itself, or "" for an app's own icon
    public static string Kind(string path)
    {
        string p = (path ?? "").ToLowerInvariant();
        if (p.StartsWith("janos:")) { return p.Substring(6); }
        if (p.EndsWith("\\explorer.exe") || p.EndsWith("microsoft.windows.explorer")) { return "files"; }
        if (p == "shell:downloads") { return "downloads"; }
        if (p == "shell:recyclebinfolder") { return "trash"; }
        if (!p.StartsWith("shell:appsfolder\\")) { return ""; }
        foreach (var k in Known) { if (p.IndexOf(k[0], StringComparison.Ordinal) >= 0) { return k[1]; } }
        return "";
    }

    static readonly string[][] Known = {
        new[] { "immersivecontrolpanel_", "settings" }, new[] { "microsoft.windowsstore_", "store" }, new[] { "microsoft.windows.photos_", "photos" },
        new[] { "onedrive.photos_", "photos" }, new[] { "microsoft.windowscamera_", "camera" }, new[] { "microsoft.zunemusic_", "music" },
        new[] { "microsoft.zunevideo_", "movies" }, new[] { "microsoft.todos_", "reminders" }, new[] { "microsoftstickynotes_", "notes" },
        new[] { "onenote.memorypreview", "notes" }, new[] { "outlookforwindows_", "mail" }, new[] { "windowscommunicationsapps_", "mail" },
        new[] { "microsoft.windowsalarms_", "clock" }, new[] { "microsoft.windowscalculator_", "calculator" }, new[] { "microsoft.windowsterminal_", "terminal" },
        new[] { "microsoft.windowsnotepad_", "text" }, new[] { "sechealthui_", "shield" }, new[] { "windowssoundrecorder_", "voice" },
        new[] { "microsoft.screensketch_", "screenshot" }, new[] { "microsoft.windowsmaps_", "maps" }, new[] { "microsoft.bingweather_", "weather" },
        new[] { "microsoft.people_", "contacts" } };

    static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF); }

    static Bitmap Make(string path, int size)
    {
        string kind = Kind(path);
        if (!On && !path.StartsWith("janos:", StringComparison.OrdinalIgnoreCase)) { return Icons.Raw(path, size); }
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            float m = size * 0.045f;
            var r = new RectangleF(m, m * 0.8f, size - m * 2, size - m * 2);
            if (kind == "downloads") { Folder(g, r, "\uE896"); return bmp; }
            if (kind == "trash") { Trash(g, r); return bmp; }
            // a soft shadow under the tile
            for (int i = 3; i > 0; i--)
            {
                float o = m * 0.28f * i;
                using (var p = Theme.Squircle(new RectangleF(r.X - o * 0.5f, r.Y + o * 0.6f, r.Width + o, r.Height + o * 0.6f)))
                using (var b = new SolidBrush(Color.FromArgb(18, 0, 0, 0))) { g.FillPath(b, p); }
            }
            if (kind.Length > 0 && Draw(g, r, kind)) { Edge(g, r); return bmp; }
            using (var icon = Icons.Raw(path, Math.Max(48, size))) { FromIcon(g, r, icon); }
            Edge(g, r);
        }
        return bmp;
    }

    // a thin light line at the top of the tile's edge, so it stands out on any background
    static void Edge(Graphics g, RectangleF r)
    {
        using (var p = Theme.Squircle(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1)))
        using (var b = new LinearGradientBrush(r, Color.FromArgb(70, 255, 255, 255), Color.FromArgb(14, 255, 255, 255), LinearGradientMode.Vertical))
        using (var pen = new Pen(b, Math.Max(1f, r.Width / 90f))) { g.DrawPath(pen, p); }
    }

    static void Plate(Graphics g, RectangleF r, Color top, Color bottom)
    {
        using (var p = Theme.Squircle(r))
        using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), top, bottom, LinearGradientMode.Vertical)) { g.FillPath(b, p); }
    }

    static void Glyph(Graphics g, RectangleF r, string symbol, Color c, float part)
    {
        using (var f = new Font(Glyphs.IconFont, r.Height * part, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(c))
        using (var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.DrawString(symbol, f, b, new RectangleF(r.X, r.Y + r.Height * 0.015f, r.Width, r.Height), fmt);
        }
    }

    // an app's own icon on the tile
    static void FromIcon(Graphics g, RectangleF r, Bitmap icon)
    {
        Rectangle box;
        double fill, light;
        Color top, bottom;
        Look(icon, out box, out fill, out light, out top, out bottom);
        float ratio = box.Height == 0 ? 0 : box.Width / (float)box.Height;
        if (fill > 0.9 && ratio > 0.92f && ratio < 1.08f)
        {
            // already a full square: it fills the tile (its own edge color shows where its corners were cut)
            Plate(g, r, top, bottom);
            using (var full = new Bitmap((int)Math.Ceiling(r.Width) + 2, (int)Math.Ceiling(r.Height) + 2, PixelFormat.Format32bppPArgb))
            {
                using (var fg = Graphics.FromImage(full))
                {
                    fg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    fg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    fg.DrawImage(icon, new RectangleF(0, 0, r.Width, r.Height), box, GraphicsUnit.Pixel);
                }
                using (var t = new TextureBrush(full, WrapMode.Clamp))
                using (var p = Theme.Squircle(r)) { t.TranslateTransform(r.X, r.Y); g.FillPath(t, p); }
            }
            return;
        }
        if (light > 212) { Plate(g, r, C(0x4A4A50), C(0x2A2A2E)); } else { Plate(g, r, Color.White, C(0xE4E5EA)); }
        if (box.Width == 0) { return; }
        float k = Math.Min(r.Width * 0.74f / box.Width, r.Height * 0.74f / box.Height), w = box.Width * k, h = box.Height * k;
        g.DrawImage(icon, new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h), box, GraphicsUnit.Pixel);
    }

    // where the icon's picture is, how much of that box it fills, how light it is, and its colors at the top and bottom
    static void Look(Bitmap icon, out Rectangle box, out double fill, out double light, out Color top, out Color bottom)
    {
        int w = icon.Width, h = icon.Height, x0 = w, y0 = h, x1 = -1, y1 = -1, solid = 0;
        double sum = 0;
        int n = 0;
        var px = new int[w * h];
        var data = icon.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        for (int y = 0; y < h; y++) { Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), px, y * w, w); }
        icon.UnlockBits(data);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int c = px[y * w + x], a = (c >> 24) & 0xFF;
                if (a < 24) { continue; }
                if (x < x0) { x0 = x; } if (x > x1) { x1 = x; } if (y < y0) { y0 = y; } if (y > y1) { y1 = y; }
                if (a > 200) { solid++; sum += 0.2126 * ((c >> 16) & 0xFF) + 0.7152 * ((c >> 8) & 0xFF) + 0.0722 * (c & 0xFF); n++; }
            }
        }
        box = x1 < 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
        fill = box.IsEmpty ? 0 : solid / (double)(box.Width * box.Height);
        light = n == 0 ? 0 : sum / n;
        top = bottom = Color.White;
        if (!box.IsEmpty)
        {
            int mid = box.X + box.Width / 2, inset = Math.Max(1, box.Height / 16);
            top = Color.FromArgb(255, Color.FromArgb(px[(box.Y + inset) * w + mid]));
            bottom = Color.FromArgb(255, Color.FromArgb(px[(box.Bottom - 1 - inset) * w + mid]));
        }
    }

    // ---- JanOS's own pictures (drawn here; no other company's icon is copied)
    static bool Draw(Graphics g, RectangleF r, string kind)
    {
        float u = r.Width / 100f;
        Func<float, float, float, float, RectangleF> At = (x, y, w, h) => new RectangleF(r.X + x * u, r.Y + y * u, w * u, h * u);
        switch (kind)
        {
            case "files":
                Plate(g, r, C(0x6FD3FF), C(0x0A6CF0));
                using (var p = Theme.Round(At(20, 27, 32, 20), 5 * u)) using (var b = new SolidBrush(C(0xCBE9FF))) { g.FillPath(b, p); }
                using (var p = Theme.Round(At(20, 33, 60, 42), 6 * u)) using (var b = new SolidBrush(C(0xCBE9FF))) { g.FillPath(b, p); }
                using (var p = Theme.Round(At(20, 41, 60, 34), 6 * u)) using (var b = new LinearGradientBrush(At(20, 40, 60, 36), Color.White, C(0xE6F4FF), LinearGradientMode.Vertical)) { g.FillPath(b, p); }
                using (var pen = new Pen(C(0x2E8CF5), 4 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(pen, r.X + 42 * u, r.Y + 62 * u, r.X + 58 * u, r.Y + 62 * u); }
                return true;
            case "apps":
                Plate(g, r, C(0xF4F5F8), C(0xCDD0D8));
                int[] dots = { 0xFF5F57, 0xFF9F0A, 0xFFD60A, 0x30D158, 0x40C8E0, 0x0A84FF, 0x5E5CE6, 0xBF5AF2, 0xFF375F };
                for (int i = 0; i < 9; i++)
                {
                    var d = At(21 + (i % 3) * 21, 21 + (i / 3) * 21, 16, 16);
                    using (var p = Theme.Round(d, 4.6f * u)) using (var b = new LinearGradientBrush(new RectangleF(d.X, d.Y - 1, d.Width, d.Height + 2), Glyphs.Lighter(C(dots[i]), 0.25f), C(dots[i]), LinearGradientMode.Vertical)) { g.FillPath(b, p); }
                }
                return true;
            case "calendar":
                Plate(g, r, Color.White, C(0xF0F0F3));
                using (var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (var f1 = new Font("Segoe UI Semibold", 17 * u, GraphicsUnit.Pixel))
                using (var f2 = new Font("Segoe UI", 52 * u, GraphicsUnit.Pixel))
                using (var red = new SolidBrush(C(0xFF3B30)))
                using (var ink = new SolidBrush(C(0x1C1C1E)))
                {
                    g.DrawString(DateTime.Today.ToString("MMM", CultureInfo.CurrentCulture).TrimEnd('.').ToUpper(CultureInfo.CurrentCulture), f1, red, At(0, 11, 100, 20), fmt);
                    g.DrawString(DateTime.Today.Day.ToString(CultureInfo.CurrentCulture), f2, ink, At(0, 28, 100, 62), fmt);
                }
                return true;
            case "reminders":
                Plate(g, r, Color.White, C(0xEFEFF3));
                int[] rows = { 0x0A84FF, 0xFF3B30, 0xFF9F0A };
                for (int i = 0; i < 3; i++)
                {
                    float y = 27 + i * 23;
                    using (var pen = new Pen(C(rows[i]), 3 * u)) { g.DrawEllipse(pen, At(17, y - 6, 12, 12)); }
                    using (var b = new SolidBrush(C(rows[i]))) { g.FillEllipse(b, At(20, y - 3, 6, 6)); }
                    using (var pen = new Pen(C(0xC4C4CC), 3.4f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(pen, r.X + 39 * u, r.Y + y * u, r.X + (i == 1 ? 72 : 82) * u, r.Y + y * u); }
                }
                return true;
            case "notes":
                Plate(g, r, Color.White, C(0xF3F2EC));
                Band(g, r, 0.28f, C(0xFFD94A), C(0xFFC21A));
                for (int i = 0; i < 3; i++) { using (var pen = new Pen(C(0xC9C8C2), 2.6f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(pen, r.X + 18 * u, r.Y + (45 + i * 16) * u, r.X + (i == 2 ? 58 : 82) * u, r.Y + (45 + i * 16) * u); } }
                return true;
            case "photos":
                Plate(g, r, C(0xFFC48A), C(0xFF6B8B));
                using (var clip = Theme.Squircle(r))
                {
                    var old = g.Clip;
                    using (var sun = new SolidBrush(C(0xFFF3C4))) { g.FillEllipse(sun, At(56, 20, 22, 22)); }
                    // hills are filled shapes cut by the tile's own shape
                    using (var hill = new GraphicsPath())
                    {
                        hill.AddPolygon(new[] { P(r, u, 0, 74), P(r, u, 30, 38), P(r, u, 62, 78), P(r, u, 62, 101), P(r, u, 0, 101) });
                        FillIn(g, clip, hill, C(0x7A4DD8));
                    }
                    using (var hill = new GraphicsPath())
                    {
                        hill.AddPolygon(new[] { P(r, u, 26, 101), P(r, u, 68, 50), P(r, u, 101, 84), P(r, u, 101, 101) });
                        FillIn(g, clip, hill, C(0x4B2FB0));
                    }
                    g.Clip = old;
                }
                return true;
            case "camera":
                Plate(g, r, C(0xE9EAEE), C(0xB9BCC5));
                Dot(g, At(23, 23, 54, 54), C(0x3A3A40));
                Dot(g, At(30, 30, 40, 40), C(0x121216));
                Dot(g, At(37, 37, 26, 26), C(0x1F3F7A));
                Dot(g, At(41, 40, 9, 9), Color.FromArgb(200, 255, 255, 255));
                Dot(g, At(76, 16, 7, 7), C(0x30D158));
                return true;
            case "clock":
                Plate(g, r, C(0x3A3A3E), C(0x121214));
                Dot(g, At(14, 14, 72, 72), Color.White);
                for (int i = 0; i < 12; i++)
                {
                    double a = i * Math.PI / 6;
                    using (var pen = new Pen(C(0x3A3A3E), (i % 3 == 0 ? 3 : 1.8f) * u)) { g.DrawLine(pen, P(r, u, 50 + 28 * (float)Math.Sin(a), 50 - 28 * (float)Math.Cos(a)), P(r, u, 50 + 32 * (float)Math.Sin(a), 50 - 32 * (float)Math.Cos(a))); }
                }
                using (var pen = new Pen(C(0x121214), 4 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(pen, P(r, u, 50, 50), P(r, u, 37, 37)); g.DrawLine(pen, P(r, u, 50, 50), P(r, u, 67, 32)); }
                using (var pen = new Pen(C(0xFF9F0A), 2 * u)) { g.DrawLine(pen, P(r, u, 48, 42), P(r, u, 56, 74)); }
                Dot(g, At(47, 47, 6, 6), C(0xFF9F0A));
                return true;
            case "calculator":
                Plate(g, r, C(0x4A4A50), C(0x1E1E22));
                using (var p = Theme.Round(At(20, 17, 60, 16), 4 * u)) using (var b = new SolidBrush(C(0xD9E4D2))) { g.FillPath(b, p); }
                for (int i = 0; i < 12; i++) { Dot(g, At(20 + (i % 4) * 16, 41 + (i / 4) * 15, 12, 12), i % 4 == 3 ? C(0xFF9F0A) : C(0x9A9AA2)); }
                return true;
            case "terminal":
                Plate(g, r, C(0x4A4A50), C(0x0E0E10));
                using (var pen = new Pen(Color.White, 5 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawLines(pen, new[] { P(r, u, 22, 30), P(r, u, 36, 42), P(r, u, 22, 54) });
                    g.DrawLine(pen, P(r, u, 43, 56), P(r, u, 60, 56));
                }
                return true;
            case "text":
                Plate(g, r, Color.White, C(0xE9EAEE));
                for (int i = 0; i < 5; i++) { using (var pen = new Pen(C(0xB9BCC5), 3 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(pen, r.X + 20 * u, r.Y + (24 + i * 13) * u, r.X + (i == 4 ? 48 : 78) * u, r.Y + (24 + i * 13) * u); } }
                using (var pen = new Pen(C(0x0A84FF), 8 * u) { StartCap = LineCap.Triangle, EndCap = LineCap.Round }) { g.DrawLine(pen, P(r, u, 56, 78), P(r, u, 80, 50)); }
                return true;
            case "settings": Plate(g, r, C(0xB4B6BE), C(0x64666E)); Glyph(g, r, "\uE713", Color.White, 0.62f); return true;
            case "store": Plate(g, r, C(0x35C4FF), C(0x0A64F0)); Glyph(g, r, "\uE719", Color.White, 0.54f); return true;
            case "mail": Plate(g, r, C(0x5AC8FA), C(0x0A6CF0)); Glyph(g, r, "\uE715", Color.White, 0.58f); return true;
            case "music": Plate(g, r, C(0xFF6A7E), C(0xFA2348)); Glyph(g, r, "\uE8D6", Color.White, 0.54f); return true;
            case "movies": Plate(g, r, C(0x4A4A50), C(0x121214)); Glyph(g, r, "\uE8B2", Color.White, 0.54f); return true;
            case "voice": Plate(g, r, C(0x3A3A3E), C(0x121214)); Glyph(g, r, "\uE720", C(0xFF453A), 0.54f); return true;
            case "screenshot": Plate(g, r, C(0xF4F5F8), C(0xCDD0D8)); Glyph(g, r, "\uE8C6", C(0x3A3A40), 0.52f); return true;
            case "shield": Plate(g, r, C(0x5BE07D), C(0x1FA548)); Glyph(g, r, "\uEA18", Color.White, 0.58f); return true;
            case "maps": Plate(g, r, C(0x7BE08F), C(0x2FA8E0)); Glyph(g, r, "\uE707", Color.White, 0.56f); return true;
            case "weather": Plate(g, r, C(0x5AB8FF), C(0x1E6FE0)); Dot(g, At(24, 20, 34, 34), C(0xFFD60A)); Dot(g, At(28, 46, 28, 28), Color.White); Dot(g, At(44, 38, 34, 34), Color.White); using (var p = Theme.Round(At(30, 56, 50, 18), 9 * u)) { g.FillPath(Brushes.White, p); } return true;
            case "contacts": Plate(g, r, C(0xE8D9C4), C(0xC2A988)); Glyph(g, r, "\uE77B", C(0x6B5438), 0.56f); return true;
            case "overview": Plate(g, r, C(0x7D7AFF), C(0x3634A3)); foreach (var q in new[] { At(18, 24, 38, 26), At(60, 24, 22, 26), At(18, 55, 22, 22), At(44, 55, 38, 22) }) { using (var p = Theme.Round(q, 4 * u)) using (var b = new SolidBrush(Color.FromArgb(235, 255, 255, 255))) { g.FillPath(b, p); } } return true;
        }
        return false;
    }

    static PointF P(RectangleF r, float u, float x, float y) { return new PointF(r.X + x * u, r.Y + y * u); }
    static void Dot(Graphics g, RectangleF r, Color c) { using (var b = new SolidBrush(c)) { g.FillEllipse(b, r); } }

    static void FillIn(Graphics g, GraphicsPath tile, GraphicsPath shape, Color c)
    {
        var old = g.Clip;
        g.SetClip(tile, CombineMode.Intersect);
        using (var b = new SolidBrush(c)) { g.FillPath(b, shape); }
        g.Clip = old;
    }

    // the top part of a tile in another color
    static void Band(Graphics g, RectangleF r, float part, Color top, Color bottom)
    {
        var band = new RectangleF(r.X, r.Y, r.Width, r.Height * part);
        var old = g.Clip;
        g.SetClip(band, CombineMode.Intersect);
        Plate(g, r, top, bottom);
        g.Clip = old;
    }

    // a blue folder with a mark on its front (the Downloads folder: an arrow in a ring)
    static void Folder(Graphics g, RectangleF r, string mark)
    {
        float u = r.Width / 100f;
        using (var p = Theme.Round(new RectangleF(r.X + 3 * u, r.Y + 12 * u, 44 * u, 30 * u), 8 * u)) using (var b = new SolidBrush(C(0x2A93E0))) { g.FillPath(b, p); }
        using (var p = Theme.Round(new RectangleF(r.X + 3 * u, r.Y + 20 * u, 94 * u, 66 * u), 9 * u)) using (var b = new SolidBrush(C(0x2A93E0))) { g.FillPath(b, p); }
        var front = new RectangleF(r.X + 3 * u, r.Y + 29 * u, 94 * u, 58 * u);
        using (var p = Theme.Round(front, 9 * u)) using (var b = new LinearGradientBrush(new RectangleF(front.X, front.Y - 1, front.Width, front.Height + 2), C(0x7CCBFA), C(0x43A9EE), LinearGradientMode.Vertical)) { g.FillPath(b, p); }
        if (mark == "\uE896")
        {
            using (var pen = new Pen(C(0x1C74BC), 4.4f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawEllipse(pen, r.X + 34 * u, r.Y + 42 * u, 32 * u, 32 * u);
                g.DrawLine(pen, P(r, u, 50, 50), P(r, u, 50, 65));
                g.DrawLines(pen, new[] { P(r, u, 44, 60), P(r, u, 50, 66), P(r, u, 56, 60) });
            }
        }
        else if (mark != null)
        {
            using (var f = new Font(Glyphs.IconFont, 34 * u, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(C(0x1C74BC)))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) { g.DrawString(mark, f, b, new RectangleF(front.X, front.Y + 2 * u, front.Width, front.Height), fmt); }
        }
    }

    static readonly string[][] marks = {
        new[] { "Downloads", "\uE896" }, new[] { "Documents", "\uE8A5" }, new[] { "Desktop", "\uE7F4" }, new[] { "Music", "\uE8D6" }, new[] { "Pictures", "\uE8B9" }, new[] { "Videos", "\uE8B2" },
        new[] { "Contacts", "\uE77B" }, new[] { "Favorites", "\uE734" }, new[] { "Links", "\uE71B" }, new[] { "Saved Games", "\uE7FC" }, new[] { "Searches", "\uE721" }, new[] { "3D Objects", "\uF158" } };

    // a folder's picture in Files: JanOS's blue folder, with a mark for the user's own folders; a folder that has an
    // icon of its own (its desktop.ini names one) keeps it. Null: not drawn here, ask Windows. Any thread.
    public static Bitmap FolderPicture(string path, int size)
    {
        if (!On) { return null; }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name = Path.GetFileName(path), mark = null;
        if (string.IsNullOrEmpty(name)) { return null; }
        if (string.Equals(Path.GetDirectoryName(path), home, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var m in marks) { if (m[0].Equals(name, StringComparison.OrdinalIgnoreCase)) { mark = m[1]; } }
        }
        try
        {
            string ini = Path.Combine(path, "desktop.ini");
            if (mark == null && File.Exists(ini) && Regex.IsMatch(File.ReadAllText(ini), @"^\s*Icon(Resource|File)\s*=", RegexOptions.Multiline | RegexOptions.IgnoreCase)) { return null; }
        }
        catch (Exception) { }
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            Folder(g, new RectangleF(size * 0.02f, size * 0.02f, size * 0.96f, size * 0.96f), mark);
        }
        return bmp;
    }

    // a glass bin; crumpled paper shows at its top when it is not empty
    static void Trash(Graphics g, RectangleF r)
    {
        float u = r.Width / 100f;
        if (TrashFull)
        {
            foreach (var q in new[] { new RectangleF(26, 4, 24, 22), new RectangleF(44, 1, 26, 24), new RectangleF(58, 7, 18, 18) })
            {
                using (var p = Theme.Round(new RectangleF(r.X + q.X * u, r.Y + q.Y * u, q.Width * u, q.Height * u), 6 * u))
                using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, 28 * u), Color.White, C(0xC4C6CE), LinearGradientMode.ForwardDiagonal)) { g.FillPath(b, p); }
            }
        }
        using (var bin = new GraphicsPath())
        {
            bin.AddPolygon(new[] { P(r, u, 14, 16), P(r, u, 86, 16), P(r, u, 77, 97), P(r, u, 23, 97) });
            using (var b = new LinearGradientBrush(new RectangleF(r.X + 12 * u, r.Y, 76 * u, r.Height), Color.FromArgb(225, 238, 240, 245), Color.FromArgb(200, 168, 172, 182), LinearGradientMode.Horizontal)) { g.FillPath(b, bin); }
        }
        using (var pen = new Pen(Color.FromArgb(120, 110, 114, 124), 2.2f * u))
        {
            for (int i = 0; i < 5; i++) { float x = 28 + i * 11, t = 32 + i * 9; g.DrawLine(pen, P(r, u, x, 26), P(r, u, t, 92)); }
        }
        using (var p = Theme.Round(new RectangleF(r.X + 10 * u, r.Y + 11 * u, 80 * u, 9 * u), 4.5f * u)) using (var b = new SolidBrush(C(0xF2F3F7))) { g.FillPath(b, p); }
        using (var p = Theme.Round(new RectangleF(r.X + 10 * u, r.Y + 11 * u, 80 * u, 9 * u), 4.5f * u)) using (var pen = new Pen(Color.FromArgb(120, 120, 124, 134), Math.Max(1f, u))) { g.DrawPath(pen, p); }
    }
}

// ---------------------------------------------------------------- settings: %LOCALAPPDATA%\JanOS\desktop.txt
// One key=value per line, read again as soon as the file changes (janos glass writes it):
//   glass=0-100       the Dock, from clear (0) to tinted (100)
//   nowplaying=0      no Now Playing in the menu bar
//   ask=<address>     where Ask sends a question, {q} standing for it (default: a web search on Bing)
//   search_key=off    Alt+Space does not open Search or Ask (the magnifier in the menu bar still does)
//   menubar=solid     a solid menu bar instead of the see-through one
//   appmenus=0        no File, Edit, View, Window, Help menus in the menu bar
//   dock_ends=0       no Downloads and Trash at the end of the Dock
//   dock_size=28-96   the Dock's icons, in pixels at 100% (48); dock_magnify=0 or the size under the pointer
//   dock_position=bottom|left|right, dock_autohide=1, dock_bounce=0, dock_dots=0, dock_recents=0
//   dock_icons=windows  Windows' own icons as they are, instead of rounded tiles of one size
//   win_key=start     the Windows key opens Windows' Start, not the Apps grid
//   overview_key=0    Windows+Tab opens Windows' Task View, not Overview
//   files=0           File Explorer instead of Files (the Dock, Windows+E, Downloads and Trash)
//   corner_tl, corner_tr, corner_bl, corner_br=apps|overview|desktop|notices|search|lock|display   hot corners
//   menubar_wifi=0, menubar_battery=0, menubar_search=0, menubar_sound=1   the menu bar's icons
static class Prefs
{
    public static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\desktop.txt");
    static Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static FileSystemWatcher watcher;
    public static event Action Changed;

    public static void Load()
    {
        var v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(FilePath))
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    string l = line.Trim().TrimStart('\uFEFF');
                    int i = l.IndexOf('=');
                    if (i > 0 && !l.StartsWith("#")) { v[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); }
                }
            }
        }
        catch (Exception ex) { Log.Write("settings: " + ex.Message); }
        values = v;
    }

    public static string Get(string key, string fallback)
    {
        string v;
        return values.TryGetValue(key, out v) && v.Length > 0 ? v : fallback;
    }

    public static int GetInt(string key, int fallback, int min, int max)
    {
        int n;
        return int.TryParse(Get(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? Math.Max(min, Math.Min(max, n)) : fallback;
    }

    public static void Set(string key, string value)
    {
        Load();
        values[key] = value;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            var lines = new List<string> { "# JanOS Desktop settings, key=value (README: JanOS Desktop)" };
            foreach (var kv in values.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)) { lines.Add(kv.Key + "=" + kv.Value); }
            File.WriteAllLines(FilePath, lines.ToArray(), new UTF8Encoding(false));
        }
        catch (Exception ex) { Log.Write("settings not saved: " + ex.Message); }
    }

    // Changed then runs on the thread of the given window, a moment after the last change of the file
    public static void Watch(Control ui)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            var settle = new System.Windows.Forms.Timer { Interval = 300 };
            settle.Tick += (s, e) => { settle.Stop(); Load(); if (Changed != null) { Changed(); } };
            FileSystemEventHandler seen = (s, e) =>
            {
                try { ui.BeginInvoke(new Action(() => { settle.Stop(); settle.Start(); })); } catch (Exception) { }
            };
            watcher = new FileSystemWatcher(Path.GetDirectoryName(FilePath), Path.GetFileName(FilePath));
            watcher.Changed += seen;
            watcher.Created += seen;
            watcher.Deleted += seen;
            watcher.Renamed += (s, e) => seen(s, e);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Write("settings watch: " + ex.Message); }
    }
}

#if !NOMEDIA
// Now Playing: what plays in any app that shows in Windows' own media controls (music apps, videos and podcasts in
// a browser). Windows says when it changes, so nothing is checked on a timer; the work runs off the interface thread.
static class NowPlaying
{
    static Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager manager;
    static Windows.Media.Control.GlobalSystemMediaTransportControlsSession session;
    static readonly object gate = new object();
    public static string Title = "", Artist = "";
    public static bool Has, Playing;
    public static event Action Changed;   // on a thread-pool thread

    static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op)
    {
        var done = new ManualResetEvent(false);
        op.Completed = (o, s) => done.Set();
        if (!done.WaitOne(4000)) { throw new TimeoutException("Windows did not answer"); }
        return op.GetResults();
    }

    public static void Start()
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                manager = Wait(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                manager.CurrentSessionChanged += (m, e) => ThreadPool.QueueUserWorkItem(x => Follow());
                Follow();
            }
            catch (Exception ex) { Log.Write("Now Playing is not available: " + ex.Message); }
        });
    }

    static void Follow()
    {
        lock (gate)
        {
            try
            {
                if (session != null) { session.MediaPropertiesChanged -= OnMedia; session.PlaybackInfoChanged -= OnPlayback; }
                session = manager.GetCurrentSession();
                if (session != null) { session.MediaPropertiesChanged += OnMedia; session.PlaybackInfoChanged += OnPlayback; }
            }
            catch (Exception ex) { Log.Write("Now Playing: " + ex.Message); }
            Read();
        }
    }

    static void OnMedia(Windows.Media.Control.GlobalSystemMediaTransportControlsSession s, Windows.Media.Control.MediaPropertiesChangedEventArgs e) { Later(); }
    static void OnPlayback(Windows.Media.Control.GlobalSystemMediaTransportControlsSession s, Windows.Media.Control.PlaybackInfoChangedEventArgs e) { Later(); }
    static void Later() { ThreadPool.QueueUserWorkItem(x => { lock (gate) { Read(); } }); }

    static void Read()
    {
        bool has = false, playing = false;
        string title = "", artist = "";
        try
        {
            var s = session;
            if (s != null)
            {
                var p = Wait(s.TryGetMediaPropertiesAsync());
                title = (p.Title ?? "").Trim();
                artist = (p.Artist ?? "").Trim();
                playing = s.GetPlaybackInfo().PlaybackStatus == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                has = title.Length > 0;
            }
        }
        catch (Exception ex) { Log.Write("Now Playing: " + ex.Message); }
        bool changed = has != Has || playing != Playing || title != Title || artist != Artist;
        Title = title; Artist = artist; Playing = playing; Has = has;
        if (changed && Changed != null) { Changed(); }
    }

    public static void Toggle() { Do(s => s.TryTogglePlayPauseAsync()); }
    public static void Next() { Do(s => s.TrySkipNextAsync()); }
    public static void Previous() { Do(s => s.TrySkipPreviousAsync()); }

    static void Do(Func<Windows.Media.Control.GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> act)
    {
        var s = session;
        if (s == null) { return; }
        ThreadPool.QueueUserWorkItem(_ => { try { Wait(act(s)); } catch (Exception ex) { Log.Write("media control: " + ex.Message); } });
    }
}
#else
// built without Windows' media controls (Windows 10 older than 1809): no Now Playing
static class NowPlaying
{
    public static string Title = "", Artist = "";
    public static bool Has = false, Playing = false;
#pragma warning disable 67
    public static event Action Changed;
#pragma warning restore 67
    public static void Start() { }
    public static void Toggle() { }
    public static void Next() { }
    public static void Previous() { }
}
#endif

// Every app of the Start menu, Store apps too (the shell's Applications folder), read in the background.
static class AppIndex
{
    public class Entry { public string Name, Id, Target; }   // Id: shell:AppsFolder\...; Target: the program or file it opens, when known
    static readonly List<KeyValuePair<string, string>> apps = new List<KeyValuePair<string, string>>();
    static List<Entry> entries = new List<Entry>();
    static readonly Dictionary<string, Entry> asked = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
    static DateTime loaded = DateTime.MinValue;
    static bool loading;
    public static event Action Loaded;

    public static List<KeyValuePair<string, string>> Apps { get { lock (apps) { return apps.ToList(); } } }

    public static List<Entry> All { get { lock (apps) { return entries.ToList(); } } }

    // one app by its shell:AppsFolder\<id> path, asked of Windows directly (null: this PC does not have it)
    public static Entry Info(string path)
    {
        const string root = @"shell:AppsFolder\";
        if (path == null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { return null; }
        Entry e;
        lock (apps)
        {
            e = entries.FirstOrDefault(x => x.Id.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (e != null || asked.TryGetValue(path, out e)) { return e; }
        }
        object shell = null, folder = null, item = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            folder = shell.GetType().InvokeMember("NameSpace", BindingFlags.InvokeMethod, null, shell, new object[] { "shell:AppsFolder" });
            item = folder.GetType().InvokeMember("ParseName", BindingFlags.InvokeMethod, null, folder, new object[] { path.Substring(root.Length) });
            if (item != null)
            {
                string name = item.GetType().InvokeMember("Name", BindingFlags.GetProperty, null, item, null) as string;
                string target = item.GetType().InvokeMember("ExtendedProperty", BindingFlags.InvokeMethod, null, item, new object[] { "System.Link.TargetParsingPath" }) as string;
                e = new Entry { Name = name, Id = path, Target = target };
            }
        }
        catch (Exception) { e = null; }
        finally { foreach (object o in new[] { item, folder, shell }) { if (o != null) { Marshal.ReleaseComObject(o); } } }
        lock (apps) { asked[path] = e; }
        return e;
    }

    public static void Refresh()
    {
        if (loading || (DateTime.Now - loaded).TotalMinutes < 5) { return; }
        loading = true;
        var t = new Thread(() =>
        {
            var list = new List<KeyValuePair<string, string>>();
            var full = new List<Entry>();
            object shell = null, folder = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                folder = ((dynamic)shell).NameSpace("shell:AppsFolder");
                foreach (dynamic item in ((dynamic)folder).Items())
                {
                    string name = item.Name, id = item.Path;
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(id) || name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) { continue; }
                    list.Add(new KeyValuePair<string, string>(name, @"shell:AppsFolder\" + id));
                    string target = null;
                    if (id.IndexOf('!') < 0) { try { target = item.ExtendedProperty("System.Link.TargetParsingPath") as string; } catch (Exception) { } }
                    full.Add(new Entry { Name = name, Id = @"shell:AppsFolder\" + id, Target = target });
                }
            }
            catch (Exception ex) { Log.Write("app list: " + ex.Message); }
            finally
            {
                if (folder != null) { Marshal.ReleaseComObject(folder); }
                if (shell != null) { Marshal.ReleaseComObject(shell); }
            }
            lock (apps) { if (list.Count > 0) { apps.Clear(); apps.AddRange(list); entries = full; asked.Clear(); } }
            loaded = DateTime.Now;
            loading = false;
            if (Loaded != null) { Loaded(); }
        });
        t.IsBackground = true;
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }
}

// Files and folders of this account by name, from the Windows Search index (what File Explorer's search uses):
// an answer in milliseconds, and nothing read from the disk.
static class FileSearch
{
    static bool failed;
    // folders full of files nobody looks for by hand
    static readonly string[] noise = { @"\node_modules\", @"\.git\", @"\AppData\", @"\__pycache__\", @"\.vs\", @"\obj\", @"\bin\Debug\", @"\site-packages\", @"\dist-packages\", @"\venv\", @"\.venv\", @"\Lib\", @"\vendor\", @"\.cache\", @"\.nuget\", @"\.cargo\" };

    public static List<string[]> Find(string q, int max)
    {
        var found = new List<string[]>();
        string t = q.Replace("'", "''").Replace("\"", " ").Trim();
        if (t.Length < 2 || failed) { return found; }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).Replace('\\', '/').Replace("'", "''");
        string sql = "SELECT TOP " + (max * 4) + " System.ItemPathDisplay, System.ItemNameDisplay FROM SystemIndex WHERE SCOPE='file:" + home +
            "' AND CONTAINS(System.ItemNameDisplay, '\"" + t + "*\"') ORDER BY System.Search.Rank DESC";
        try
        {
            using (var c = new System.Data.OleDb.OleDbConnection("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';"))
            {
                c.Open();
                using (var cmd = new System.Data.OleDb.OleDbCommand(sql, c))
                using (var rd = cmd.ExecuteReader())
                {
                    while (rd.Read())
                    {
                        string p = rd[0] as string;
                        if (string.IsNullOrEmpty(p) || noise.Any(n => p.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)) { continue; }
                        found.Add(new[] { p, rd[1] as string });
                        if (found.Count >= max) { break; }
                    }
                }
            }
        }
        catch (System.Data.OleDb.OleDbException ex) { Log.Write("file search (this word): " + ex.Message); }
        catch (Exception ex) { failed = true; Log.Write("file search is off (Windows Search is not running?): " + ex.Message); }
        return found;
    }
}

// A one-line text field drawn by its window (Search and the Settings sidebar have no Windows edit box, so they can be
// see-through and rounded). Its window passes it the keys.
class TextField
{
    public string Text = "";
    public int Caret;
    public bool All;                 // everything selected: the next key replaces it
    public event Action Changed;

    public void Set(string t) { Text = t ?? ""; Caret = Text.Length; All = false; Fire(); }
    void Fire() { if (Changed != null) { Changed(); } }

    void Put(string s)
    {
        if (All) { Text = ""; Caret = 0; All = false; }
        s = s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        Text = Text.Insert(Caret, s);
        Caret += s.Length;
        Fire();
    }

    public bool Char(char c)
    {
        if (char.IsControl(c)) { return false; }
        Put(c.ToString());
        return true;
    }

    // the editing keys; true when the field used it
    public bool Key(Keys k)
    {
        Keys code = k & Keys.KeyCode;
        bool ctrl = (k & Keys.Control) != 0;
        if (code == Keys.A && ctrl) { All = Text.Length > 0; return true; }
        if (code == Keys.V && ctrl) { if (Clipboard.ContainsText()) { Put(Clipboard.GetText()); } return true; }
        if ((code == Keys.C || code == Keys.X) && ctrl)
        {
            if (Text.Length > 0) { Clipboard.SetText(Text); }
            if (code == Keys.X) { Set(""); }
            return true;
        }
        if (code == Keys.Back || code == Keys.Delete)
        {
            if (All) { Set(""); return true; }
            if (code == Keys.Back && Caret > 0)
            {
                int from = Caret - 1;
                if (ctrl) { while (from > 0 && Text[from - 1] != ' ') { from--; } }
                Text = Text.Remove(from, Caret - from);
                Caret = from;
                Fire();
            }
            else if (code == Keys.Delete && Caret < Text.Length) { Text = Text.Remove(Caret, 1); Fire(); }
            return true;
        }
        if (code == Keys.Left) { All = false; if (Caret > 0) { Caret--; } return true; }
        if (code == Keys.Right) { All = false; if (Caret < Text.Length) { Caret++; } return true; }
        if (code == Keys.Home) { All = false; Caret = 0; return true; }
        if (code == Keys.End) { All = false; Caret = Text.Length; return true; }
        return false;
    }

    public void Draw(Graphics g, Font f, Color ink, Color hint, RectangleF r, string cue, bool caret)
    {
        var fmt = StringFormat.GenericTypographic;
        fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        float h = f.GetHeight(g);
        float y = r.Y + (r.Height - h) / 2;
        var clip = g.Clip;
        g.SetClip(r);
        float before = Text.Length == 0 ? 0 : g.MeasureString(Text.Substring(0, Caret), f, PointF.Empty, fmt).Width;
        float shift = Math.Max(0, before - r.Width + 4);
        if (Text.Length == 0)
        {
            using (var b = new SolidBrush(hint)) { g.DrawString(cue, f, b, r.X, y, fmt); }
        }
        else
        {
            if (All)
            {
                float w = g.MeasureString(Text, f, PointF.Empty, fmt).Width;
                using (var sel = new SolidBrush(Color.FromArgb(90, Theme.Accent))) { g.FillRectangle(sel, r.X - shift, y, w, h); }
            }
            using (var b = new SolidBrush(ink)) { g.DrawString(Text, f, b, r.X - shift, y, fmt); }
        }
        if (caret)
        {
            using (var b = new SolidBrush(Theme.Accent)) { g.FillRectangle(b, r.X + before - shift, y + h * 0.08f, Math.Max(2f, h / 14f), h * 0.86f); }
        }
        g.Clip = clip;
    }
}

class Hit
{
    public string Title, Sub, Kind, Icon;   // Icon: what the shell draws an icon for (an app, a file), or null
    public Action Run, Reveal;
}

// Search or Ask (Alt+Space, or the magnifier in the menu bar): a big rounded panel in the middle of the screen.
// Empty, it shows what it can do; Alt+1 shows all apps as a grid, Alt+2 files, Alt+3 settings, Alt+0 everything.
// What is typed stays on the PC; only Ask sends the question, to the address in desktop.txt (a web search by default).
class SearchBox : Form
{
    const int MaxRows = 8, Cols = 7, GridRows = 4;
    public const string AskDefault = "https://www.bing.com/search?q={q}";
    static readonly string[] Modes = { "All", "Apps", "Files", "Settings" };
    static readonly string[] Pages = {
        "Wi-Fi|settings:wifi", "Bluetooth & devices|settings:bluetooth", "Network & internet|settings:network",
        "VPN|ms-settings:network-vpn", "Display and brightness|settings:displays", "Night Shift (warmer colors at night)|settings:displays",
        "Sound and volume|settings:sound", "Notifications|settings:notifications", "Focus (do not disturb)|settings:focus",
        "Battery & power|settings:battery", "Energy saver|settings:battery", "Storage|settings:storage",
        "Apps (installed apps)|settings:apps", "Default apps|ms-settings:defaultapps", "Login items (startup apps)|settings:loginitems",
        "Personalization|settings:appearance", "Wallpaper (background)|settings:wallpaper",
        "Colors, accent color and dark mode|settings:appearance", "Themes|ms-settings:themes",
        "Lock screen and screen saver|settings:lockscreen", "Fonts|ms-settings:fonts", "Mouse|settings:mouse",
        "Touchpad|ms-settings:devices-touchpad", "Keyboard|settings:keyboard", "Printers & scanners|ms-settings:printers",
        "Users & accounts|settings:users", "Sign-in options and password|ms-settings:signinoptions", "Date & time|settings:datetime",
        "Language & region|settings:language", "Privacy & security|settings:privacy", "Camera privacy|settings:privacy",
        "Microphone privacy|settings:privacy", "Location|settings:privacy", "Windows Update|settings:winupdate",
        "Windows Security (antivirus)|windowsdefender:", "Accessibility|settings:accessibility", "Text size|ms-settings:easeofaccess-display",
        "About this PC|settings:about", "Family and parental controls|ms-settings:family-group", "Clipboard history|ms-settings:clipboard",
        "Multitasking and snap|ms-settings:multitasking", "Backup|ms-settings:backup", "Recovery and reset|ms-settings:recovery",
        "Hot corners|settings:dock", "Overview (all windows)|janos:overview", "Files|janos:files", "Task Manager|taskmgr.exe", "Control Panel|control.exe",
        "JanOS Settings|settings:general", "JanOS Software Update|settings:update", "Appearance, glass and accent color|settings:appearance",
        "Desktop & Dock|settings:dock", "Menu Bar|settings:menubar", "Search or Ask settings|settings:search",
        "JanOS status|janos status", "JanOS doctor (find and fix problems)|janos doctor", "Restart JanOS Desktop|restart-desktop" };
    static readonly Regex calcText = new Regex(@"^[0-9.,\s+\-*/()%]+$");
    static readonly Regex calcOp = new Regex(@"[\d)]\s*[+\-*/%]\s*[\d(.]");
    static readonly Regex timerText = new Regex(@"^(?:timer|t)\s+(\d+(?:[.,]\d+)?)\s*(s|sec|secs|seconds?|m|min|mins|minutes?|h|hr|hrs|hours?)?$", RegexOptions.IgnoreCase);
    readonly float scale;
    readonly TextField field = new TextField();
    readonly Font big, rowFont, subFont, chipFont, boldFont, tipFont, keyFont, gridFont, glyphFont;
    readonly System.Windows.Forms.Timer wait = new System.Windows.Forms.Timer { Interval = 150 };
    readonly System.Windows.Forms.Timer blink = new System.Windows.Forms.Timer { Interval = 530 };
    List<Hit> hits = new List<Hit>(), fileHits = new List<Hit>();
    List<KeyValuePair<string, string>> grid = new List<KeyValuePair<string, string>>();
    readonly List<Rectangle> chipRects = new List<Rectangle>();
    readonly List<Rectangle> itemRects = new List<Rectangle>();
    Rectangle settingsLink;
    string fileQuery = "";
    int selected, seq, mode, scroll;
    Point pointer;
    bool caretOn = true;
    public Action<TimeSpan> StartTimer;
    public Action<string> OpenSettings;

    int S(float v) { return (int)Math.Round(v * scale); }
    int M { get { return S(30); } }          // the shadow around the panel
    int W { get { return S(700); } }
    int Head { get { return S(68); } }
    int RowH { get { return S(54); } }
    int CellH { get { return S(112); } }

    public SearchBox(float scale)
    {
        this.scale = scale;
        Text = "JanOS Search";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        big = new Font("Segoe UI", S(26), GraphicsUnit.Pixel);
        rowFont = new Font("Segoe UI", S(16), GraphicsUnit.Pixel);
        subFont = new Font("Segoe UI", S(13), GraphicsUnit.Pixel);
        chipFont = new Font("Segoe UI", S(14), GraphicsUnit.Pixel);
        boldFont = new Font("Segoe UI Semibold", S(15), GraphicsUnit.Pixel);
        tipFont = new Font("Segoe UI", S(14), GraphicsUnit.Pixel);
        keyFont = new Font("Segoe UI", S(12), GraphicsUnit.Pixel);
        gridFont = new Font("Segoe UI", S(13), GraphicsUnit.Pixel);
        glyphFont = new Font("Segoe UI Semibold", S(17), GraphicsUnit.Pixel);
        field.Changed += () => { selected = 0; scroll = 0; Rebuild(); wait.Stop(); wait.Start(); };
        wait.Tick += (s, e) => { wait.Stop(); FindFiles(field.Text.Trim()); };
        blink.Tick += (s, e) => { caretOn = !caretOn; Render(); };
        Deactivate += (s, e) => Hide();
        VisibleChanged += (s, e) => { if (Visible) { blink.Start(); } else { blink.Stop(); } };
        AppIndex.Loaded += () => { try { BeginInvoke(new Action(() => { if (Visible) { Rebuild(); } })); } catch (Exception) { } };
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80; return cp; }   // layered, tool window
    }

    public void Open(string text) { Open(text, 0); }

    public void Open(string text, int newMode)
    {
        pointer = Cursor.Position;
        on = Displays.Here;
        AppIndex.Refresh();
        mode = newMode;
        fileHits = new List<Hit>();
        fileQuery = "";
        field.Set(text ?? "");
        Show();
        Rebuild();
        Activate();
        Native.SetForegroundWindow(Handle);
        if (field.Text.Length > 0) { wait.Stop(); FindFiles(field.Text.Trim()); }
    }

    void SetMode(int m)
    {
        mode = m;
        selected = 0;
        scroll = 0;
        Rebuild();
        if (field.Text.Trim().Length > 0) { FindFiles(field.Text.Trim()); }
    }

    // ---- what is shown
    void Rebuild()
    {
        string q = field.Text.Trim();
        var list = new List<Hit>();
        grid = new List<KeyValuePair<string, string>>();
        if (mode == 1)
        {
            var apps = AppIndex.Apps;
            grid = q.Length == 0 ? apps.OrderBy(a => a.Key, StringComparer.CurrentCultureIgnoreCase).ToList()
                : apps.Select(a => new { a, s = Score(a.Key, q) }).Where(x => x.s > 0).OrderByDescending(x => x.s).ThenBy(x => x.a.Key.Length).Select(x => x.a).ToList();
        }
        else if (q.Length > 0)
        {
            if (mode == 0)
            {
                Hit h = Calc(q);
                if (h != null) { list.Add(h); }
                h = TimerHit(q);
                if (h != null) { list.Add(h); }
                foreach (var a in AppIndex.Apps.Select(a => new { a, s = Score(a.Key, q) }).Where(x => x.s > 0).OrderByDescending(x => x.s).ThenBy(x => x.a.Key.Length).Take(4))
                {
                    string id = a.a.Value;
                    list.Add(new Hit { Title = a.a.Key, Sub = "Application", Kind = "App", Icon = id, Run = () => Apps.Open(id) });
                }
            }
            if (mode == 0 || mode == 3)
            {
                var appNames = list.Where(x => x.Kind == "App").Select(x => x.Title).ToList();
                foreach (var p in Pages.Select(p => p.Split('|')).Select(p => new { p, s = Score(p[0], q) })
                    .Where(x => x.s > 0 && !appNames.Any(n => x.p[0].StartsWith(n, StringComparison.OrdinalIgnoreCase))).OrderByDescending(x => x.s).Take(mode == 3 ? 9 : 3))
                {
                    string what = p.p[1];
                    bool own = what.StartsWith("janos ") || what.StartsWith("janos:") || what == "restart-desktop" || what.StartsWith("settings:");
                    list.Add(new Hit { Title = p.p[0], Sub = own ? "JanOS" : "Windows Settings", Kind = own ? "JanOS" : "Setting", Icon = own ? null : DockList.SettingsApp, Run = () => OpenPage(what) });
                }
            }
            if ((mode == 0 || mode == 2) && fileQuery == q) { list.AddRange(fileHits); }
            int most = mode == 0 ? MaxRows : MaxRows + 1;
            if (list.Count >= most) { list = list.Take(most - 1).ToList(); }
            list.Add(AskHit(q));
        }
        hits = list;
        int count = mode == 1 ? grid.Count : hits.Count;
        if (selected >= count) { selected = Math.Max(0, count - 1); }
        Render();
    }

    void OpenPage(string what)
    {
        if (what == "restart-desktop") { Program.RestartSelf(); }
        else if (what.StartsWith("janos ")) { Program.RunJanOS(what.Substring(6)); }
        else if (what.StartsWith("settings:")) { if (OpenSettings != null) { OpenSettings(what.Substring(9)); } }
        else { Apps.Open(what); }
    }

    // 100 the same, 80 starts with it, 60 a word starts with it, 50 the initials ("vsc"), 30 somewhere inside
    public static int Score(string name, string q)
    {
        if (name.Equals(q, StringComparison.OrdinalIgnoreCase)) { return 100; }
        if (name.StartsWith(q, StringComparison.OrdinalIgnoreCase)) { return 80; }
        int i = name.IndexOf(q, StringComparison.OrdinalIgnoreCase);
        if (i > 0 && !char.IsLetterOrDigit(name[i - 1])) { return 60; }
        if (q.Length >= 2)
        {
            string initials = new string(name.Split(new[] { ' ', '-', '_', '.', '(' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w[0]).ToArray());
            if (initials.StartsWith(q, StringComparison.OrdinalIgnoreCase)) { return 50; }
        }
        return i > 0 && q.Length >= 3 ? 30 : 0;
    }

    static Hit Calc(string q)
    {
        if (!calcText.IsMatch(q) || !calcOp.IsMatch(q)) { return null; }
        try
        {
            object v = new System.Data.DataTable().Compute(q.Replace(",", ""), null);
            double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
            if (double.IsNaN(d) || double.IsInfinity(d)) { return null; }
            string copy = d.ToString("0.##########", CultureInfo.CurrentCulture);
            return new Hit { Title = d.ToString("#,0.##########", CultureInfo.CurrentCulture), Sub = q + " =   Enter copies it", Kind = "Calculator", Run = () => Clipboard.SetText(copy) };
        }
        catch (Exception) { return null; }
    }

    Hit TimerHit(string q)
    {
        var m = timerText.Match(q);
        if (!m.Success || StartTimer == null) { return null; }
        double n = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        string u = m.Groups[2].Value.ToLowerInvariant();
        TimeSpan t = u.StartsWith("s") ? TimeSpan.FromSeconds(n) : (u.StartsWith("h") ? TimeSpan.FromHours(n) : TimeSpan.FromMinutes(n));
        if (t.TotalSeconds < 1 || t.TotalHours > 24) { return null; }
        var start = StartTimer;
        return new Hit { Title = "Start a " + Program.Duration(t) + " timer", Sub = "It counts down in the menu bar", Kind = "Timer", Run = () => start(t) };
    }

    public static string AskAddress()
    {
        string at = Prefs.Get("ask", AskDefault);
        return at.IndexOf("{q}", StringComparison.Ordinal) < 0 || !at.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? AskDefault : at;
    }

    public static string AskHost()
    {
        try { return new Uri(AskAddress().Replace("{q}", "x")).Host; } catch (Exception) { return "the web"; }
    }

    static Hit AskHit(string q)
    {
        string url = AskAddress().Replace("{q}", Uri.EscapeDataString(q));
        return new Hit { Title = "Ask: " + q, Sub = "Sends the question to " + AskHost(), Kind = "Ask", Run = () => Apps.Open(url) };
    }

    void FindFiles(string q)
    {
        int my = ++seq;
        if (q.Length < 2 || Calc(q) != null || !Visible || mode == 1 || mode == 3) { return; }
        int most = mode == 2 ? MaxRows : 4;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var found = FileSearch.Find(q, most).Select(f => FileHit(f[0], f[1])).ToList();
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (my != seq) { return; }
                    fileHits = found;
                    fileQuery = q;
                    if (Visible) { Rebuild(); }
                }));
            }
            catch (Exception) { }
        });
    }

    static Hit FileHit(string path, string name)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string folder = Path.GetDirectoryName(path) ?? "";
        string where = folder.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(folder) : folder;
        bool dir = Directory.Exists(path);
        string sub;
        try
        {
            if (dir) { sub = "Folder \u00B7 " + where; }
            else
            {
                var fi = new FileInfo(path);
                string when = fi.LastWriteTime.Date == DateTime.Today ? "Today, " + fi.LastWriteTime.ToString("t", CultureInfo.CurrentCulture)
                    : (fi.LastWriteTime.Date == DateTime.Today.AddDays(-1) ? "Yesterday, " + fi.LastWriteTime.ToString("t", CultureInfo.CurrentCulture) : fi.LastWriteTime.ToString("d", CultureInfo.CurrentCulture));
                sub = TypeName(path) + " \u00B7 " + SizeText(fi.Length) + " \u00B7 " + when + " \u00B7 " + where;
            }
        }
        catch (Exception) { sub = where; }
        return new Hit
        {
            Title = string.IsNullOrEmpty(name) ? Path.GetFileName(path) : name, Sub = sub, Kind = dir ? "Folder" : "File", Icon = path,
            Run = () => { if (dir && FilesWindow.On) { FilesWindow.Open(path, FilesWindow.UiScale); } else { Apps.Open(path); } }, Reveal = () => FilesWindow.Reveal(path)
        };
    }

    public static string TypeName(string path)
    {
        string ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        string[] pics = { "PNG", "JPG", "JPEG", "GIF", "BMP", "WEBP", "HEIC", "AVIF" };
        if (pics.Contains(ext)) { return ext + " image"; }
        if (ext == "PDF") { return "PDF document"; }
        if (ext == "DOCX" || ext == "DOC") { return "Word document"; }
        if (ext == "XLSX" || ext == "XLS" || ext == "CSV") { return "Spreadsheet"; }
        if (ext == "MP4" || ext == "MOV" || ext == "MKV") { return "Video"; }
        if (ext == "MP3" || ext == "WAV" || ext == "M4A") { return "Audio"; }
        return ext.Length > 0 ? ext + " file" : "File";
    }

    static string SizeText(long n)
    {
        if (n < 1024) { return n + " bytes"; }
        if (n < 1024 * 1024) { return (n / 1024) + " KB"; }
        if (n < 1024L * 1024 * 1024) { return (n / 1024.0 / 1024).ToString("0.#", CultureInfo.CurrentCulture) + " MB"; }
        return (n / 1024.0 / 1024 / 1024).ToString("0.##", CultureInfo.CurrentCulture) + " GB";
    }

    // ---- keys and mouse
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys code = keyData & Keys.KeyCode;
        bool alt = (keyData & Keys.Alt) != 0, ctrl = (keyData & Keys.Control) != 0;
        int count = mode == 1 ? grid.Count : hits.Count;
        if (alt && code >= Keys.D0 && code <= Keys.D3) { SetMode(code == Keys.D0 ? 0 : (int)(code - Keys.D0)); return true; }
        if (code == Keys.Escape) { if (mode != 0 && field.Text.Length == 0) { SetMode(0); } else { Hide(); } return true; }
        if (code == Keys.Tab) { SetMode((mode + ((keyData & Keys.Shift) != 0 ? 3 : 1)) % 4); return true; }
        if (code == Keys.Enter) { Run(selected, ctrl); return true; }
        if (count > 0)
        {
            int step = mode == 1 ? Cols : 1;
            if (code == Keys.Down) { SelectItem(Math.Min(count - 1, selected + step)); return true; }
            if (code == Keys.Up) { SelectItem(Math.Max(0, selected - step)); return true; }
            if (mode == 1 && code == Keys.Right && field.Text.Length == field.Caret) { SelectItem(Math.Min(count - 1, selected + 1)); return true; }
            if (mode == 1 && code == Keys.Left && field.Caret == 0) { SelectItem(Math.Max(0, selected - 1)); return true; }
        }
        if (field.Key(keyData)) { caretOn = true; Render(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (field.Char(e.KeyChar)) { caretOn = true; e.Handled = true; }
        base.OnKeyPress(e);
    }

    void SelectItem(int i)
    {
        selected = i;
        if (mode == 1)
        {
            int row = i / Cols;
            if (row < scroll) { scroll = row; }
            if (row >= scroll + GridRows) { scroll = row - GridRows + 1; }
        }
        Render();
    }

    // Ctrl+Enter on a file: shows it in its folder
    void Run(int i, bool reveal)
    {
        if (mode == 1)
        {
            if (i < 0 || i >= grid.Count) { return; }
            string id = grid[i].Value;
            Hide();
            Apps.Open(id);
            return;
        }
        if (i < 0 || i >= hits.Count) { return; }
        var h = hits[i];
        Hide();
        try { if (reveal && h.Reveal != null) { h.Reveal(); } else if (h.Run != null) { h.Run(); } }
        catch (Exception ex) { Log.Write("search: " + ex.Message); }
    }

    int ItemAt(Point p) { for (int i = 0; i < itemRects.Count; i++) { if (itemRects[i].Contains(p)) { return mode == 1 ? scroll * Cols + i : i; } } return -1; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        // Windows sends a move also when the window opens or grows under a pointer that rests
        if (Cursor.Position == pointer) { return; }
        pointer = Cursor.Position;
        int i = ItemAt(e.Location);
        if (i >= 0 && i != selected) { selected = i; Render(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) { return; }
        for (int c = 0; c < chipRects.Count; c++) { if (chipRects[c].Contains(e.Location)) { SetMode(c); return; } }
        if (settingsLink.Contains(e.Location)) { Hide(); if (OpenSettings != null) { OpenSettings("search"); } return; }
        int i = ItemAt(e.Location);
        if (i >= 0) { Run(i, false); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (mode != 1) { return; }
        int rows = (grid.Count + Cols - 1) / Cols;
        scroll = Math.Max(0, Math.Min(Math.Max(0, rows - GridRows), scroll - Math.Sign(e.Delta)));
        Render();
    }

    // ---- drawing: one picture with see-through corners and a soft shadow
    void Render()
    {
        if (!IsHandleCreated) { return; }
        bool dark = Theme.Dark;
        Color panel = dark ? Color.FromArgb(252, 40, 40, 44) : Color.FromArgb(252, 238, 238, 241);
        Color ink = dark ? Color.FromArgb(240, 240, 242) : Color.FromArgb(28, 28, 30);
        Color dim = dark ? Color.FromArgb(150, 150, 156) : Color.FromArgb(120, 120, 126);
        Color line = dark ? Color.FromArgb(64, 64, 70) : Color.FromArgb(214, 214, 220);
        string q = field.Text.Trim();
        bool tips = mode == 0 && q.Length == 0;
        int body = tips ? S(318) : (mode == 1 ? S(52) + GridRows * CellH + S(14) : S(52) + Math.Max(1, hits.Count) * RowH + S(12));
        int h = Head + body;
        int x0 = M, y0 = M;
        chipRects.Clear();
        itemRects.Clear();
        settingsLink = Rectangle.Empty;
        using (var bmp = new Bitmap(W + M * 2, h + M * 2, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var box = new RectangleF(x0, y0, W, h);
            for (int i = M; i > 0; i -= 2)   // the shadow
            {
                using (var sp = Theme.Round(new RectangleF(box.X - i + S(2), box.Y - i + S(10), box.Width + i * 2 - S(4), box.Height + i * 2 - S(10)), S(26) + i))
                using (var sb = new SolidBrush(Color.FromArgb(dark ? 7 : 4, 0, 0, 0))) { g.FillPath(sb, sp); }
            }
            using (var path = Theme.Round(box, S(26)))
            using (var b = new SolidBrush(panel))
            using (var p = new Pen(dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0)))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            // the field
            var icon = new Rectangle(x0 + S(26), y0 + (Head - S(28)) / 2, S(28), S(28));
            if (mode == 1) { Glyphs.Grid(g, Rectangle.Inflate(icon, -S(2), -S(2)), dim); } else { Program.DrawMagnifier(g, icon, dim, scale * 1.3f); }
            string cue = mode == 1 ? "Applications" : (mode == 2 ? "Files" : (mode == 3 ? "Settings" : "Search or Ask"));
            field.Draw(g, big, ink, dim, new RectangleF(x0 + S(72), y0, W - S(96), Head), cue, caretOn && ContainsFocus);
            using (var p = new Pen(line)) { g.DrawLine(p, x0 + S(22), y0 + Head, x0 + W - S(22), y0 + Head); }
            int y = y0 + Head;
            if (tips) { DrawTips(g, x0, y, ink, dim); }
            else
            {
                // the filters
                int cx = x0 + S(22);
                for (int c = 0; c < Modes.Length; c++)
                {
                    var size = g.MeasureString(Modes[c], chipFont);
                    var r = new Rectangle(cx, y + S(12), (int)size.Width + S(24), S(30));
                    using (var cp = Theme.Round(r, S(10)))
                    using (var cb = new SolidBrush(c == mode ? (dark ? Color.FromArgb(86, 86, 92) : Color.FromArgb(206, 206, 212)) : (dark ? Color.FromArgb(56, 56, 60) : Color.FromArgb(226, 226, 230))))
                    {
                        g.FillPath(cb, cp);
                    }
                    using (var tb = new SolidBrush(c == mode ? ink : dim)) { g.DrawString(Modes[c], chipFont, tb, r.X + S(12), r.Y + (r.Height - size.Height) / 2); }
                    chipRects.Add(r);
                    cx = r.Right + S(8);
                }
                using (var tb = new SolidBrush(dim)) { g.DrawString("Tab or Alt+0-3", keyFont, tb, x0 + W - S(22) - g.MeasureString("Tab or Alt+0-3", keyFont).Width, y + S(19)); }
                y += S(52);
                if (mode == 1) { DrawGrid(g, x0, y, ink, dim); } else { DrawRows(g, x0, y, ink, dim); }
            }
            Layered.Apply(this, bmp, Where(bmp.Size));
        }
    }

    Rectangle on;       // the screen it was opened on
    Point Where(Size size)
    {
        var area = Displays.Free(Displays.Again(on));
        return new Point(area.Left + (area.Width - size.Width) / 2, area.Top + area.Height / 7 - M);
    }

    void DrawRows(Graphics g, int x0, int y, Color ink, Color dim)
    {
        if (hits.Count == 0)
        {
            using (var b = new SolidBrush(dim)) { g.DrawString(mode == 2 ? "No files with that name" : "No results", rowFont, b, x0 + S(28), y + S(16)); }
            return;
        }
        for (int i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            var r = new Rectangle(x0 + S(10), y + i * RowH, W - S(20), RowH - S(2));
            itemRects.Add(r);
            bool sel = i == selected;
            if (sel) { using (var path = Theme.Round(r, S(12))) using (var b = new SolidBrush(Theme.Accent)) { g.FillPath(b, path); } }
            var box = new Rectangle(r.X + S(12), r.Y + (r.Height - S(36)) / 2, S(36), S(36));
            if (hit.Icon != null) { g.DrawImage(hit.Icon.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? Tiles.Get(hit.Icon, box.Width) : Icons.Get(hit.Icon, S(48)), box); } else { DrawGlyph(g, hit.Kind, box); }
            Color t = sel ? Color.White : ink, d = sel ? Color.FromArgb(225, 232, 245) : dim;
            float tx = box.Right + S(14), tw = r.Right - S(16) - tx;
            using (var tb = new SolidBrush(t))
            using (var db = new SolidBrush(d))
            using (var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
            {
                if (string.IsNullOrEmpty(hit.Sub)) { g.DrawString(hit.Title, rowFont, tb, new RectangleF(tx, r.Y + (r.Height - rowFont.GetHeight(g)) / 2, tw, rowFont.GetHeight(g) + 2), fmt); }
                else
                {
                    g.DrawString(hit.Title, rowFont, tb, new RectangleF(tx, r.Y + S(6), tw, rowFont.GetHeight(g) + 2), fmt);
                    g.DrawString(hit.Sub, subFont, db, new RectangleF(tx, r.Y + S(28), tw, subFont.GetHeight(g) + 2), fmt);
                }
            }
        }
    }

    void DrawGrid(Graphics g, int x0, int y, Color ink, Color dim)
    {
        if (grid.Count == 0)
        {
            using (var b = new SolidBrush(dim)) { g.DrawString(AppIndex.Apps.Count == 0 ? "Reading the apps\u2026" : "No apps with that name", rowFont, b, x0 + S(28), y + S(16)); }
            return;
        }
        int cw = (W - S(28)) / Cols;
        using (var fmt = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
        using (var tb = new SolidBrush(ink))
        {
            for (int k = 0; k < Cols * GridRows; k++)
            {
                int i = scroll * Cols + k;
                if (i >= grid.Count) { break; }
                var cell = new Rectangle(x0 + S(14) + (k % Cols) * cw, y + (k / Cols) * CellH, cw, CellH);
                itemRects.Add(cell);
                if (i == selected)
                {
                    using (var path = Theme.Round(Rectangle.Inflate(cell, -S(4), -S(3)), S(14)))
                    using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0))) { g.FillPath(b, path); }
                }
                int ic = S(64);
                g.DrawImage(Tiles.Get(grid[i].Value, ic), new Rectangle(cell.X + (cw - ic) / 2, cell.Y + S(10), ic, ic));
                g.DrawString(grid[i].Key, gridFont, tb, new RectangleF(cell.X + S(4), cell.Y + S(80), cw - S(8), gridFont.GetHeight(g) + 2), fmt);
            }
        }
        int rows = (grid.Count + Cols - 1) / Cols;
        if (rows > GridRows)   // where the grid is, at the right edge
        {
            float th = GridRows * CellH, bar = th * GridRows / rows, top = y + th * scroll / rows;
            using (var path = Theme.Round(new RectangleF(x0 + W - S(9), top, S(4), bar), S(2)))
            using (var b = new SolidBrush(Color.FromArgb(90, dim))) { g.FillPath(b, path); }
        }
    }

    void DrawTips(Graphics g, int x0, int y, Color ink, Color dim)
    {
        int tx = x0 + S(110), ix = x0 + S(52);
        y += S(26);
        // apps, files, settings
        var t1 = new Rectangle(ix, y, S(42), S(42));
        Glyphs.Tile(g, t1, Color.FromArgb(0, 122, 255), "\uE71D");
        using (var tb = new SolidBrush(ink)) { g.DrawString("Browse more places", boldFont, tb, tx, y); }
        int ky = y + S(28);
        KeyTip(g, tx, ky, "1", "for Applications", ink, dim);
        KeyTip(g, tx + S(250), ky, "2", "for Files", ink, dim);
        KeyTip(g, tx, ky + S(32), "3", "for Settings", ink, dim);
        KeyTip(g, tx + S(250), ky + S(32), "0", "for everything", ink, dim);
        y += S(104);
        Glyphs.Tile(g, new Rectangle(ix, y, S(42), S(42)), Color.FromArgb(255, 149, 0), "\uE8EF");
        using (var tb = new SolidBrush(ink)) { g.DrawString("Sums and timers", boldFont, tb, tx, y); }
        using (var db = new SolidBrush(ink)) { g.DrawString("Type  12*7+1  to work it out, or  timer 5  to count down five minutes.", tipFont, db, tx, y + S(26)); }
        y += S(70);
        Glyphs.Tile(g, new Rectangle(ix, y, S(42), S(42)), Color.FromArgb(88, 86, 214), "\uE897");
        using (var tb = new SolidBrush(ink)) { g.DrawString("Ask", boldFont, tb, tx, y); }
        using (var db = new SolidBrush(ink)) { g.DrawString("Type a question, then choose Ask: it opens on " + AskHost() + ".", tipFont, db, tx, y + S(26)); }
        y += S(74);
        string note = "What you type stays on this PC. Only Ask sends it, and only when you choose it. ";
        string link = "Search settings";
        var nw = g.MeasureString(note, keyFont).Width;
        var lw = g.MeasureString(link, keyFont).Width;
        float nx = x0 + (W - nw - lw) / 2;
        using (var db = new SolidBrush(dim)) { g.DrawString(note, keyFont, db, nx, y); }
        using (var lb = new SolidBrush(Theme.Accent)) { g.DrawString(link, keyFont, lb, nx + nw, y); }
        settingsLink = new Rectangle((int)(nx + nw), y, (int)lw, S(18));
    }

    void KeyTip(Graphics g, int x, int y, string key, string text, Color ink, Color dim)
    {
        float cx = x;
        foreach (string k in new[] { "Alt", key })
        {
            var size = g.MeasureString(k, keyFont);
            var r = new RectangleF(cx, y, Math.Max(S(24), size.Width + S(10)), S(24));
            using (var path = Theme.Round(r, S(6)))
            using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(64, 64, 70) : Color.FromArgb(222, 222, 226))) { g.FillPath(b, path); }
            using (var tb = new SolidBrush(ink)) { g.DrawString(k, keyFont, tb, r.X + (r.Width - size.Width) / 2, r.Y + (r.Height - size.Height) / 2); }
            cx = r.Right + S(6);
        }
        using (var tb = new SolidBrush(ink)) { g.DrawString(text, tipFont, tb, cx + S(4), y + S(2)); }
    }

    void DrawGlyph(Graphics g, string kind, Rectangle r)
    {
        if (kind == "Timer") { Glyphs.Tile(g, r, Color.FromArgb(255, 149, 0), "\uE916"); return; }
        if (kind == "Calculator") { Glyphs.Tile(g, r, Color.FromArgb(120, 120, 128), "\uE8EF"); return; }
        if (kind == "Ask") { Glyphs.Tile(g, r, Color.FromArgb(88, 86, 214), "\uE897"); return; }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Round(r, r.Width * 0.24f)) using (var b = new SolidBrush(Color.FromArgb(0, 122, 255))) { g.FillPath(b, path); }
        using (var b = new SolidBrush(Color.White))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) { g.DrawString("J", glyphFont, b, r, fmt); }
    }
}

// A small notice under the menu bar, top right (a timer that ended). Click it to close it; it closes by itself too.
class Notice : Form
{
    readonly string title, text;
    readonly float scale;
    readonly Font bold = new Font("Segoe UI Semibold", 10f), font = new Font("Segoe UI", 9.5f);
    readonly System.Windows.Forms.Timer close = new System.Windows.Forms.Timer { Interval = 60000 };

    int S(float v) { return (int)Math.Round(v * scale); }

    public Notice(string title, string text, float scale)
    {
        this.title = title;
        this.text = text;
        this.scale = scale;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        Size = new Size(S(320), S(66));
        var area = Displays.Free(Displays.Main);
        Location = new Point(area.Right - Width - S(12), area.Top + S(10));
        close.Tick += (s, e) => Close();
        close.Start();
        Click += (s, e) => Close();
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; cp.ExStyle |= 0x80 | 0x08000000 | 0x8; return cp; }
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2;
        Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { close.Dispose(); base.OnFormClosed(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.MenuBack);
        using (var p = new Pen(Theme.Line)) { g.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }
        var r = new Rectangle(S(14), S(17), S(32), S(32));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Round(r, S(7))) using (var b = new SolidBrush(Color.FromArgb(255, 149, 0))) { g.FillPath(b, path); }
        Program.DrawStopwatch(g, Rectangle.Inflate(r, -S(8), -S(7)), Color.White, scale);
        const TextFormatFlags one = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, title, bold, new Rectangle(S(58), S(13), Width - S(70), S(22)), Theme.MenuText, one);
        TextRenderer.DrawText(g, text, font, new Rectangle(S(58), S(35), Width - S(70), S(20)), Theme.MenuDim, one);
    }
}

// ---------------------------------------------------------------- motion
// Mac-like animation for JanOS's own windows. One shared clock ticks only while something moves (no CPU at rest).
// Every animation is short (120-250 ms) and eases out. With Windows' "Animation effects" off (Accessibility, Reduce
// motion) or motion=off in desktop.txt, everything jumps to its end at once.
static class Motion
{
    static readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer { Interval = 15 };
    static readonly List<Func<bool>> frames = new List<Func<bool>>();
    static int checkedAt = -100000;
    static bool reduced;

    static Motion() { clock.Tick += (s, e) => Tick(); }

    public static bool Reduced
    {
        get
        {
            if (Program.Hidden && !Program.MotionTest) { return true; }   // pictures of hidden previews show the end state (-motion: they move, for tests)
            if (Program.GenieTest) { return false; }
            if (Environment.TickCount - checkedAt > 3000)
            {
                checkedAt = Environment.TickCount;
                // motion=on: JanOS moves, motion=off: it does not, motion=windows: as Windows' animation effects say
                string m = Prefs.Get("motion", "on").ToLowerInvariant();
                reduced = m == "off" || (m == "windows" && Access.ReduceMotion);
            }
            return reduced;
        }
    }

    public static void Forget() { checkedAt = -100000; }

    // step runs on every tick on the UI thread; it returns false when it has nothing more to move
    public static void Run(Func<bool> step)
    {
        if (!frames.Contains(step)) { frames.Add(step); }
        if (!clock.Enabled) { clock.Start(); }
    }

    static void Tick()
    {
        foreach (var f in frames.ToArray())
        {
            bool more = false;
            try { more = f(); } catch (Exception ex) { Log.Write("animation: " + ex.Message); }
            if (!more) { frames.Remove(f); }
        }
        if (frames.Count == 0) { clock.Stop(); }
    }

    public static double EaseOut(double t) { t = Clamp(t); return 1 - Math.Pow(1 - t, 3); }
    // a small overshoot at the end, like a spring
    public static double Spring(double t) { t = Clamp(t); const double c = 1.4; return 1 + (c + 1) * Math.Pow(t - 1, 3) + c * Math.Pow(t - 1, 2); }
    public static double Clamp(double t) { return t < 0 ? 0 : (t > 1 ? 1 : t); }
    public static float Lerp(float a, float b, double t) { return (float)(a + (b - a) * t); }
    public static Color Blend(Color a, Color b, double t)
    {
        t = Clamp(t);
        return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
}

// One animated number: Go(target) moves it there over ms; Value is where it is now.
class Anim
{
    float from, to;
    int start, ms;
    bool spring, set;
    public Anim() { }
    public Anim(float v) { Set(v); }
    public float Target { get { return to; } }
    public bool Moving { get { return ms > 0 && Environment.TickCount - start < ms; } }
    public float Value
    {
        get
        {
            if (!Moving) { return to; }
            double t = (Environment.TickCount - start) / (double)ms;
            return Motion.Lerp(from, to, spring ? Motion.Spring(t) : Motion.EaseOut(t));
        }
    }
    public void Set(float v) { from = to = v; ms = 0; set = true; }
    // the first Go only sets it (nothing to move from); later ones move, unless motion is reduced
    public bool Go(float target, int duration, bool springy = false)
    {
        if (!set) { Set(target); return false; }
        if (target == to) { return false; }
        if (Motion.Reduced || duration <= 0) { Set(target); return false; }
        from = Value;
        to = target;
        start = Environment.TickCount;
        ms = duration;
        spring = springy;
        return true;
    }
}

// Animated values of one window by name (a switch's knob, a highlight's place), redrawn while any moves.
class Anims
{
    readonly Dictionary<string, Anim> all = new Dictionary<string, Anim>();
    readonly Action redraw;
    readonly Func<bool> step;
    public Anims(Action redraw)
    {
        this.redraw = redraw;
        step = () => { bool any = all.Values.Any(a => a.Moving) || Extra(); redraw(); return any; };
    }
    public Func<bool> Extra = () => false;    // something else that needs frames (a shimmer, smooth scrolling)
    public Anim this[string key] { get { Anim a; if (!all.TryGetValue(key, out a)) { a = new Anim(); all[key] = a; } return a; } }
    // moves key toward target; returns its value now
    public float To(string key, float target, int ms, bool springy = false)
    {
        var a = this[key];
        if (a.Go(target, ms, springy)) { Wake(); }
        return a.Value;
    }
    public void Wake() { Motion.Run(step); }
}

// ---------------------------------------------------------------- notices: %LOCALAPPDATA%\JanOS\notices.txt
// JanOS's own notifications (timers, JanOS updates, JanOS Protect, Windows updates), oldest first, one a line:
// time (ticks) TAB app TAB title TAB text TAB what a click opens. JanOS's PowerShell part writes here too.
static class NoticeBoard
{
    public class Item { public DateTime When; public string App, Title, Text, Open, Line; }
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JanOS");
    public static readonly string FilePath = Path.Combine(Dir, "notices.txt");
    static readonly string SeenFile = Path.Combine(Dir, "notices-seen.txt");
    public static event Action Changed;     // on a pool thread
    public static bool Test;                // a preview: reads the notices, changes nothing
    static FileSystemWatcher watcher;
    static List<Item> items = new List<Item>();
    static DateTime seen = DateTime.MinValue;                                               // everything up to here was seen
    static readonly Dictionary<string, DateTime> seenOn = new Dictionary<string, DateTime>();   // and later ones, by page of JanOS Settings
    static readonly object gate = new object();

    public static void Watch()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            long t;
            foreach (string line in File.Exists(SeenFile) ? File.ReadAllLines(SeenFile) : new string[0])
            {
                var p = line.Split('\t');
                if (!long.TryParse(p[p.Length - 1].Trim(), out t)) { continue; }
                if (p.Length == 1) { seen = new DateTime(t); } else { seenOn[p[0]] = new DateTime(t); }
            }
            Read();
            watcher = new FileSystemWatcher(Dir, "notices.txt") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
            FileSystemEventHandler on = (s, e) => { Thread.Sleep(60); Read(); Fire(); };
            watcher.Changed += on;
            watcher.Created += on;
            watcher.Deleted += on;
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Write("notices: " + ex.Message); }
    }

    static void Fire() { var c = Changed; if (c != null) { try { c(); } catch (Exception) { } } }

    static void Read()
    {
        var list = new List<Item>();
        try
        {
            if (File.Exists(FilePath))
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    var p = line.Split('\t');
                    long t;
                    if (p.Length < 4 || !long.TryParse(p[0], out t)) { continue; }
                    list.Add(new Item { When = new DateTime(t), App = p[1], Title = p[2], Text = p[3], Open = p.Length > 4 ? p[4] : "", Line = line });
                }
            }
        }
        catch (IOException) { return; }   // being written: the watcher comes back
        catch (Exception ex) { Log.Write("notices: " + ex.Message); }
        list.Reverse();
        lock (gate) { items = list; }
    }

    // newest first
    public static List<Item> All() { lock (gate) { return items.ToList(); } }
    public static bool Unread { get { lock (gate) { return items.Any(IsNew); } } }

    // the page of JanOS Settings a notice is about, or null
    static string PageOf(Item i) { return i.Open.StartsWith("settings:", StringComparison.Ordinal) ? i.Open.Substring(9) : null; }
    static bool IsNew(Item i)
    {
        DateTime t;
        string page = PageOf(i);
        return i.When > seen && !(page != null && seenOn.TryGetValue(page, out t) && i.When <= t);
    }

    // the ones about this PC: how many of them each page of JanOS Settings has, and the page of the newest
    public static Dictionary<string, int> UnreadPages
    {
        get { lock (gate) { return items.Where(i => PageOf(i) != null && IsNew(i)).GroupBy(PageOf).ToDictionary(p => p.Key, p => p.Count()); } }
    }
    public static string UnreadPage { get { lock (gate) { return items.Where(IsNew).Select(PageOf).FirstOrDefault(p => p != null); } } }

    static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim(); }

    public static void Add(string app, string title, string text, string open)
    {
        if (Test) { return; }
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Dir);
                string line = string.Join("\t", new[] { DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture), Clean(app), Clean(title), Clean(text), Clean(open) });
                var lines = File.Exists(FilePath) ? File.ReadAllLines(FilePath).ToList() : new List<string>();
                lines.Add(line);
                if (lines.Count > 60) { lines = lines.Skip(lines.Count - 40).ToList(); }
                File.WriteAllLines(FilePath, lines.ToArray(), new UTF8Encoding(false));
            }
            Read();
            Fire();
        }
        catch (Exception ex) { Log.Write("notice not kept: " + ex.Message); }
    }

    public static void Remove(Item it)
    {
        if (Test) { return; }
        try
        {
            lock (gate)
            {
                var lines = File.Exists(FilePath) ? File.ReadAllLines(FilePath).ToList() : new List<string>();
                lines.Remove(it.Line);
                File.WriteAllLines(FilePath, lines.ToArray(), new UTF8Encoding(false));
            }
            Read();
            Fire();
        }
        catch (Exception ex) { Log.Write("notice not removed: " + ex.Message); }
    }

    public static void Clear()
    {
        if (Test) { return; }
        try { lock (gate) { File.WriteAllText(FilePath, ""); } Read(); Fire(); }
        catch (Exception ex) { Log.Write("notices not cleared: " + ex.Message); }
    }

    // page: only the notices about this page of JanOS Settings, which is open now
    public static void MarkSeen(string page = null)
    {
        string text;
        lock (gate)
        {
            if (page == null) { seen = DateTime.Now; seenOn.Clear(); }
            else if (items.Any(i => PageOf(i) == page && IsNew(i))) { seenOn[page] = DateTime.Now; }
            else { return; }
            text = string.Join("\n", new[] { seen.Ticks.ToString(CultureInfo.InvariantCulture) }.Concat(seenOn.Select(p => p.Key + "\t" + p.Value.Ticks.ToString(CultureInfo.InvariantCulture))));
        }
        if (!Test) { try { File.WriteAllText(SeenFile, text); } catch (Exception) { } }
        Fire();
    }
}

// ---------------------------------------------------------------- the red numbers in JanOS Settings and on its icon in the Dock
// A number is something real: notices about a page that was not opened since, Windows updates that wait, a new JanOS.
// Notices go when their page is opened; updates stay until they are installed.
static class Badges
{
    public static event Action Changed;     // on any thread
    static readonly string[] General = { "update", "winupdate", "storage", "about", "apps", "datetime", "language", "loginitems" };   // the pages inside General
    static volatile int windows;
    static volatile string janos;           // the newer JanOS release, or null
    static DateTime looked;

    // Windows updates that wait (a restart that finishes them counts as one)
    public static int Windows { set { if (windows != value) { windows = value; Fire(); } } }
    public static string JanOS { set { if (janos != value) { janos = value; Fire(); } } }

    static void Fire() { var c = Changed; if (c != null) { try { c(); } catch (Exception) { } } }

    static int One(Dictionary<string, int> notices, string page)
    {
        int n;
        notices.TryGetValue(page, out n);
        return Math.Max(n, page == "winupdate" ? windows : page == "update" && janos != null ? 1 : 0);   // a notice about the same updates is not counted twice
    }

    // the number on every page that has one; General has its pages' numbers together, as on a Mac
    public static Dictionary<string, int> All()
    {
        var notices = NoticeBoard.UnreadPages;
        var all = new[] { "update", "winupdate" }.Concat(notices.Keys).Distinct().ToDictionary(p => p, p => One(notices, p));
        int inside = all.Where(p => p.Key == "general" || General.Contains(p.Key)).Sum(p => p.Value);
        all["general"] = inside;
        return all.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => p.Value);
    }

    // everything once: General, and the pages outside it
    public static int Total { get { return All().Where(p => !General.Contains(p.Key)).Sum(p => p.Value); } }

    // the JanOS release that janos update check (the weekly task) has noted, when it is newer than this one
    public static string NewerJanOS(string noted, string mine)
    {
        Version a, b;
        return Version.TryParse(noted ?? "", out a) && Version.TryParse(mine ?? "", out b) && a > b ? noted : null;
    }

    public static void ReadJanOS() { JanOS = NewerJanOS(Program.StateValue("UpdateNotified"), Program.JanOSVersion()); }

    // on a pool thread: what Windows Update knows already, without the internet (about 3 s), at most every 6 hours
    public static void Look(bool now = false)
    {
        ReadJanOS();
        if (!now && DateTime.Now - looked < TimeSpan.FromHours(6)) { return; }
        looked = DateTime.Now;
        try { Windows = Math.Max(WinUpdate.Find(false).Count, WinUpdate.RestartNeeded ? 1 : 0); } catch (Exception ex) { Log.Write("waiting updates: " + ex.Message); }
    }

    // a red pill with the number; at says where its top left corner goes, once its width is known. Returns that width
    public static float Draw(Graphics g, int n, float h, Func<float, PointF> at)
    {
        if (n <= 0) { return 0; }
        string t = n > 99 ? "99+" : n.ToString(CultureInfo.CurrentCulture);
        using (var f = new Font("Segoe UI Semibold", h * 0.68f, GraphicsUnit.Pixel))
        using (var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            float w = Math.Max(h, g.MeasureString(t, f, PointF.Empty, StringFormat.GenericTypographic).Width + h * 0.6f);
            var box = new RectangleF(at(w), new SizeF(w, h));
            using (var p = Theme.Round(box, h / 2)) using (var b = new SolidBrush(Color.FromArgb(255, 59, 48))) { g.FillPath(b, p); }
            g.DrawString(t, f, Brushes.White, new RectangleF(box.X, box.Y - h * 0.02f, box.Width, box.Height), fmt);
            return w;
        }
    }
}

// ---------------------------------------------------------------- notices JanOS gives by itself
// Every 30 minutes (and soon after sign-in), only reading: a notice when the system drive is almost full, or when
// Microsoft Defender's real-time protection is off. Each at most once a day. JanOS changes nothing itself.
static class Checks
{
    static System.Threading.Timer timer;

    public static void Start() { timer = new System.Threading.Timer(_ => Run(), null, 90000, 30 * 60000); }

    static bool Once(string key)
    {
        string today = DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        if (Prefs.Get(key, "") == today) { return false; }
        Prefs.Set(key, today);
        return true;
    }

    static void Run()
    {
        Badges.Look();
        try
        {
            var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            if (d.TotalSize > 0 && (d.AvailableFreeSpace < d.TotalSize / 10 || d.AvailableFreeSpace < 5L << 30) && Once("notice_storage"))
            {
                NoticeBoard.Add("Storage", "Your disk is almost full", ThisPC.Size(d.AvailableFreeSpace) + " free on " + d.Name.TrimEnd('\\') + ". Empty the Trash or remove files you do not need.", "settings:storage");
            }
            var df = Privacy.Defender();
            object rt;
            if (df != null && df.TryGetValue("RealTimeProtectionEnabled", out rt) && rt is bool && !(bool)rt && Once("notice_defender"))
            {
                NoticeBoard.Add("JanOS Protect", "Real-time protection is off", "Microsoft Defender is not scanning files as they open. Turn it back on in Windows Security.", "settings:privacy");
            }
        }
        catch (Exception ex) { Log.Write("checks: " + ex.Message); }
    }
}

// ---------------------------------------------------------------- weather (Open-Meteo, only once a city is chosen)
// weather_place=Name|latitude|longitude in desktop.txt. JanOS sends Open-Meteo the city's name once (to find it),
// then only its coordinates, at most every 30 minutes while Notification Center shows the Weather widget.
static class Weather
{
    public class Now { public string Place; public double Temp, High, Low; public int Code; public bool Day; public DateTime At; }
    static Now last;
    static bool busy;

    public static string Place { get { var p = Prefs.Get("weather_place", "").Split('|'); return p.Length == 3 ? p[0] : null; } }
    public static bool Metric { get { try { return new RegionInfo(CultureInfo.CurrentCulture.Name).IsMetric; } catch (Exception) { return true; } } }

    static string Fetch(string url)
    {
        System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;   // TLS 1.2
        var r = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
        r.UserAgent = "JanOS";
        r.Timeout = 10000;
        using (var resp = r.GetResponse())
        using (var s = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) { return s.ReadToEnd(); }
    }

    static double Num(string json, string name)
    {
        var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\\[?\\s*(-?[0-9.]+)");
        return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : double.NaN;
    }

    // finds a city by name; null when Open-Meteo knows none
    public static string Find(string city)
    {
        string json = Fetch("https://geocoding-api.open-meteo.com/v1/search?count=1&format=json&name=" + Uri.EscapeDataString(city.Trim()));
        int at = json.IndexOf("\"results\"", StringComparison.Ordinal);
        if (at < 0) { return null; }
        json = json.Substring(at);
        var name = Regex.Match(json, "\"name\"\\s*:\\s*\"([^\"]*)\"");
        double lat = Num(json, "latitude"), lon = Num(json, "longitude");
        if (!name.Success || double.IsNaN(lat) || double.IsNaN(lon)) { return null; }
        return name.Groups[1].Value.Replace("|", " ") + "|" + lat.ToString(CultureInfo.InvariantCulture) + "|" + lon.ToString(CultureInfo.InvariantCulture);
    }

    // the last reading (null before the first); a new one is asked for in the background when it is old
    public static Now Get(Action arrived)
    {
        var p = Prefs.Get("weather_place", "").Split('|');
        if (p.Length != 3) { return null; }
        var l = last;
        if (l != null && l.Place == p[0] && (DateTime.Now - l.At).TotalMinutes < 30) { return l; }
        if (busy) { return l != null && l.Place == p[0] ? l : null; }
        busy = true;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                string json = Fetch("https://api.open-meteo.com/v1/forecast?latitude=" + p[1] + "&longitude=" + p[2] +
                    "&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&forecast_days=1&timezone=auto" +
                    (Metric ? "" : "&temperature_unit=fahrenheit"));
                int c = json.IndexOf("\"current\":", StringComparison.Ordinal), d = json.IndexOf("\"daily\":", StringComparison.Ordinal);
                string cur = c >= 0 ? json.Substring(c) : json, day = d >= 0 ? json.Substring(d) : json;
                last = new Now { Place = p[0], Temp = Num(cur, "temperature_2m"), Code = (int)Num(cur, "weather_code"), Day = Num(cur, "is_day") != 0,
                    High = Num(day, "temperature_2m_max"), Low = Num(day, "temperature_2m_min"), At = DateTime.Now };
            }
            catch (Exception ex) { Log.Write("weather: " + ex.Message); }
            busy = false;
            if (arrived != null) { arrived(); }
        });
        return l != null && l.Place == p[0] ? l : null;
    }

    public static string Text(int code)
    {
        if (code == 0) { return "Clear"; }
        if (code == 1) { return "Mostly Clear"; }
        if (code == 2) { return "Partly Cloudy"; }
        if (code == 3) { return "Cloudy"; }
        if (code == 45 || code == 48) { return "Fog"; }
        if (code >= 51 && code <= 57) { return "Drizzle"; }
        if (code >= 61 && code <= 67) { return "Rain"; }
        if (code >= 71 && code <= 77) { return "Snow"; }
        if (code >= 80 && code <= 82) { return "Showers"; }
        if (code == 85 || code == 86) { return "Snow Showers"; }
        if (code >= 95) { return "Thunderstorms"; }
        return "";
    }
}

// ---------------------------------------------------------------- Windows Settings goes to JanOS Settings
// When Windows Settings comes to the front (Windows+I, a link in an app, the Start menu) and JanOS did not open it,
// JanOS moves it out of sight, reads which page it shows (the page names Windows gives screen readers), closes it and
// opens the same page in JanOS Settings. A page JanOS does not have yet shows a page that offers Windows Settings,
// which then comes back where it was. Off with settings_redirect=0.
static class WinSettings
{
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Native.RECT r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    delegate bool ChildProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, ChildProc p, IntPtr l);

    public static DateTime AllowUntil = DateTime.MinValue;    // JanOS opened a Windows Settings page itself
    static readonly HashSet<IntPtr> allowed = new HashSet<IntPtr>();
    static IntPtr held, busy;
    static Rectangle heldAt;
    public static string HeldPage;

    public static bool On { get { return Prefs.Get("settings_redirect", "1") != "0"; } }

    static bool IsSettingsProcess(IntPtr h)
    {
        uint pid;
        Native.GetWindowThreadProcessId(h, out pid);
        try { using (var p = Process.GetProcessById((int)pid)) { return p.ProcessName.Equals("SystemSettings", StringComparison.OrdinalIgnoreCase); } }
        catch (Exception) { return false; }
    }

    static bool IsSettings(IntPtr h)
    {
        if (IsSettingsProcess(h)) { return true; }
        if (Apps.ClassOf(h) != "ApplicationFrameWindow") { return false; }
        bool found = false;
        EnumChildWindows(h, (c, l) =>
        {
            if (IsSettingsProcess(c)) { found = true; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    // from the menu bar, when a window comes to the front
    public static void Front(IntPtr h, Control ui, float scale) { Front(h, ui, scale, 0); }

    static void Front(IntPtr h, Control ui, float scale, int again)
    {
        if (!On || h == IntPtr.Zero || h == busy) { return; }
        try
        {
            if (allowed.Contains(h)) { if (IsWindow(h)) { return; } allowed.Remove(h); }
            if (!IsSettings(h))
            {
                // a starting Windows Settings shows its frame before its page: look again a little later
                if (again < 30 && Apps.ClassOf(h) == "ApplicationFrameWindow")
                {
                    var t = new System.Windows.Forms.Timer { Interval = 150 };
                    t.Tick += (s, e) => { t.Stop(); t.Dispose(); if (Native.GetForegroundWindow() == h) { Front(h, ui, scale, again + 1); } };
                    t.Start();
                }
                return;
            }
            if (DateTime.Now < AllowUntil && h != held) { allowed.Add(h); return; }
            busy = h;
            Native.RECT r;
            if (h != held && GetWindowRect(h, out r)) { heldAt = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom); }
            SetWindowPos(h, IntPtr.Zero, -32000, -32000, 0, 0, 0x0001 | 0x0004 | 0x0010);   // out of sight: no size, no z-order, no activation
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var crumbs = Crumbs(h);
                ui.BeginInvoke(new Action(() =>
                {
                    busy = IntPtr.Zero;
                    string page = Map(crumbs);
                    Log.Write("Windows Settings opened at " + (crumbs.Count > 0 ? string.Join(" > ", crumbs) : "its first page") + ": JanOS Settings " + (page ?? "has no such page yet"));
                    if (page != null)
                    {
                        if (held == h) { held = IntPtr.Zero; }
                        Native.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);
                        SettingsWindow.Show(page, scale);
                    }
                    else
                    {
                        if (held != IntPtr.Zero && held != h) { CloseHeld(); }
                        held = h;
                        HeldPage = crumbs.Count > 0 ? string.Join(" \u203A ", crumbs) : "Windows Settings";
                        SettingsWindow.Show("elsewhere", scale);
                    }
                }));
            });
        }
        catch (Exception ex) { busy = IntPtr.Zero; Log.Write("Windows Settings: " + ex.Message); }
    }

    // "Open in Windows Settings": the window comes back where it was, and stays
    public static void ShowHeld()
    {
        var h = held;
        held = IntPtr.Zero;
        if (h == IntPtr.Zero || !IsWindow(h)) { AllowUntil = DateTime.Now.AddSeconds(15); Apps.Open("ms-settings:"); return; }
        allowed.Add(h);
        SetWindowPos(h, IntPtr.Zero, heldAt.X, heldAt.Y, 0, 0, 0x0001 | 0x0004);
        Native.ShowWindow(h, 9);
        Native.SetForegroundWindow(h);
    }

    public static void CloseHeld()
    {
        var h = held;
        held = IntPtr.Zero;
        if (h != IntPtr.Zero && IsWindow(h)) { Native.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); }
    }

    // the page's path, as Windows Settings shows it above the page ("Privacy & security", "Camera")
    static List<string> Crumbs(IntPtr h)
    {
        var list = new List<string>();
        try
        {
            var client = Assembly.Load("UIAutomationClient, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35");
            var types = Assembly.Load("UIAutomationTypes, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35");
            var ae = client.GetType("System.Windows.Automation.AutomationElement");
            object el = ae.GetMethod("FromHandle").Invoke(null, new object[] { h });
            object cls = ae.GetField("ClassNameProperty").GetValue(null);
            object cond = Activator.CreateInstance(client.GetType("System.Windows.Automation.PropertyCondition"), cls, "Microsoft.UI.Xaml.Controls.BreadcrumbBarItem");
            object scope = Enum.ToObject(types.GetType("System.Windows.Automation.TreeScope"), 4);   // descendants
            var current = ae.GetProperty("Current");
            for (int i = 0; i < 25 && list.Count == 0; i++)
            {
                var found = ae.GetMethod("FindAll").Invoke(el, new[] { scope, cond }) as System.Collections.IEnumerable;
                if (found != null)
                {
                    foreach (object e in found)
                    {
                        object info = current.GetValue(e, null);
                        string name = info.GetType().GetProperty("Name").GetValue(info, null) as string;
                        if (!string.IsNullOrEmpty(name)) { list.Add(name.Trim()); }
                    }
                }
                if (list.Count == 0) { Thread.Sleep(120); }
            }
        }
        catch (Exception ex) { Log.Write("Windows Settings page: " + (ex.InnerException ?? ex).Message); }
        return list;
    }

    // Windows Settings' page names (English) and the JanOS Settings page with the same settings
    static readonly Dictionary<string, string> Pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
        { "Home", "general" }, { "System", "general" }, { "Display", "displays" }, { "Night light", "displays" }, { "Sound", "sound" },
        { "Volume mixer", "sound" }, { "Notifications", "notifications" }, { "Focus", "focus" }, { "Power & battery", "battery" },
        { "Power", "battery" }, { "Battery", "battery" }, { "Storage", "storage" }, { "About", "about" },
        { "Bluetooth & devices", "bluetooth" }, { "Devices", "bluetooth" }, { "Mouse", "mouse" },
        { "Network & internet", "network" }, { "Wi-Fi", "wifi" }, { "Ethernet", "network" }, { "Proxy", "network" },
        { "Personalization", "appearance" }, { "Background", "wallpaper" }, { "Colors", "appearance" }, { "Themes", "appearance" },
        { "Lock screen", "lockscreen" }, { "Taskbar", "dock" }, { "Start", "dock" },
        { "Apps", "apps" }, { "Installed apps", "apps" }, { "Apps & features", "apps" }, { "Startup", "loginitems" },
        { "Accounts", "users" }, { "Your info", "users" }, { "Other users", "users" }, { "Sign-in options", "users" },
        { "Time & language", "datetime" }, { "Date & time", "datetime" }, { "Language & region", "language" }, { "Typing", "keyboard" },
        { "Accessibility", "accessibility" }, { "Privacy & security", "privacy" }, { "Camera", "privacy" }, { "Microphone", "privacy" },
        { "Location", "privacy" }, { "Windows Security", "privacy" },
        { "Windows Update", "winupdate" }, { "Update history", "winupdate" } };

    static string Map(List<string> crumbs)
    {
        if (crumbs.Count == 0) { return "general"; }
        string page;
        return Pages.TryGetValue(crumbs[crumbs.Count - 1], out page) ? page : null;
    }
}

// ---------------------------------------------------------------- Windows Update, read through Windows' own update agent
static class WinUpdate
{
    public class Entry { public string Title; public DateTime When; public int Result; public long Size; }
    public class State { public DateTime LastCheck; public bool Restart; public List<Entry> History = new List<Entry>(); }

    static object Call(object o, string name, params object[] args) { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args); }
    static object Prop(object o, string name, params object[] args) { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, args); }

    static object Session()
    {
        object s = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session"));
        s.GetType().InvokeMember("ClientApplicationID", BindingFlags.SetProperty, null, s, new object[] { "JanOS" });
        return s;
    }

    public static bool RestartNeeded
    {
        get
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) { if (k != null) { return true; } }
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) { return k != null; }
        }
    }

    // what is fast to read: the last check, whether Windows waits for a restart, and the last updates
    public static State Read()
    {
        var st = new State { Restart = RestartNeeded };
        try
        {
            object au = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.AutoUpdate"));
            object r = Prop(au, "Results");
            object d = Prop(r, "LastSearchSuccessDate");
            if (d is DateTime) { st.LastCheck = ((DateTime)d).ToLocalTime(); }
        }
        catch (Exception ex) { Log.Write("windows update last check: " + ex.Message); }
        object searcher = Call(Session(), "CreateUpdateSearcher");
        int total = Convert.ToInt32(Call(searcher, "GetTotalHistoryCount"));
        if (total > 0)
        {
            object hist = Call(searcher, "QueryHistory", 0, Math.Min(total, 25));
            int n = Convert.ToInt32(Prop(hist, "Count"));
            for (int i = 0; i < n; i++)
            {
                object e = Prop(hist, "Item", i);
                string t = Convert.ToString(Prop(e, "Title"));
                if (string.IsNullOrEmpty(t)) { continue; }
                st.History.Add(new Entry { Title = t, When = ((DateTime)Prop(e, "Date")).ToLocalTime(), Result = Convert.ToInt32(Prop(e, "ResultCode")) });
            }
        }
        return st;
    }

    // what Windows Update offers now (can take a minute); not online: what it found the last time it looked by itself
    public static List<Entry> Find(bool online = true)
    {
        var list = new List<Entry>();
        object searcher = Call(Session(), "CreateUpdateSearcher");
        searcher.GetType().InvokeMember("Online", BindingFlags.SetProperty, null, searcher, new object[] { online });
        object result = Call(searcher, "Search", "IsInstalled=0 and IsHidden=0");
        object ups = Prop(result, "Updates");
        int n = Convert.ToInt32(Prop(ups, "Count"));
        for (int i = 0; i < n; i++)
        {
            object u = Prop(ups, "Item", i);
            long size = 0;
            try { size = Convert.ToInt64(Prop(u, "MaxDownloadSize")); } catch (Exception) { }
            list.Add(new Entry { Title = Convert.ToString(Prop(u, "Title")), Size = size });
        }
        return list;
    }

    public static string ResultText(int code)
    {
        switch (code)
        {
            case 1: return "Installing";
            case 2: return "Installed";
            case 3: return "Installed, with errors";
            case 4: return "Failed";
            case 5: return "Stopped";
            default: return "";
        }
    }
}

// ---------------------------------------------------------------- installed apps (Windows' uninstall list)
static class Installed
{
    public class App { public string Name, Publisher, Version, Uninstall, Key; public long Bytes; public DateTime Date; public bool Machine; }

    public static List<App> List()
    {
        var all = new Dictionary<string, App>(StringComparer.OrdinalIgnoreCase);
        var places = new List<KeyValuePair<RegistryKey, string>> {
            new KeyValuePair<RegistryKey, string>(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            new KeyValuePair<RegistryKey, string>(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            new KeyValuePair<RegistryKey, string>(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall") };
        foreach (var place in places)
        {
            try
            {
                using (var root = place.Key.OpenSubKey(place.Value))
                {
                    if (root == null) { continue; }
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        using (var k = root.OpenSubKey(sub))
                        {
                            if (k == null) { continue; }
                            string name = Convert.ToString(k.GetValue("DisplayName", "")).Trim();
                            string un = Convert.ToString(k.GetValue("UninstallString", "")).Trim();
                            if (name.Length == 0 || un.Length == 0) { continue; }
                            if (Convert.ToString(k.GetValue("SystemComponent", "0")) == "1" || k.GetValue("ParentKeyName") != null) { continue; }
                            var a = new App { Name = name, Publisher = Convert.ToString(k.GetValue("Publisher", "")).Trim(), Version = Convert.ToString(k.GetValue("DisplayVersion", "")).Trim(),
                                Uninstall = un, Key = sub, Machine = place.Key == Registry.LocalMachine };
                            try { a.Bytes = Convert.ToInt64(k.GetValue("EstimatedSize", 0)) * 1024; } catch (Exception) { }
                            DateTime d;
                            if (DateTime.TryParseExact(Convert.ToString(k.GetValue("InstallDate", "")), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) { a.Date = d; }
                            if (!all.ContainsKey(name)) { all[name] = a; }
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write("installed apps: " + ex.Message); }
        }
        return all.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // runs the app's own uninstaller (Windows asks for administrator rights when it needs them); returns when it ends
    public static string Remove(App a)
    {
        string cmd = a.Uninstall, exe, args;
        if (cmd.StartsWith("\"", StringComparison.Ordinal))
        {
            int end = cmd.IndexOf('"', 1);
            exe = end > 0 ? cmd.Substring(1, end - 1) : cmd.Trim('"');
            args = end > 0 ? cmd.Substring(end + 1).Trim() : "";
        }
        else
        {
            int at = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            exe = at > 0 ? cmd.Substring(0, at + 4) : cmd;
            args = at > 0 ? cmd.Substring(at + 4).Trim() : "";
        }
        if (Path.GetFileName(exe).Equals("MsiExec.exe", StringComparison.OrdinalIgnoreCase)) { args = Regex.Replace(args, @"(?i)/I\s*\{", "/X{"); }
        try
        {
            using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true }))
            {
                if (p != null) { p.WaitForExit(30 * 60000); }
            }
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            if (ex.NativeErrorCode == 1223) { return "Nothing was removed: Windows did not get administrator rights."; }
            return "The uninstaller of " + a.Name + " did not start: " + ex.Message;
        }
        catch (Exception ex) { return "The uninstaller of " + a.Name + " did not start: " + ex.Message; }
    }
}

// ---------------------------------------------------------------- Notification Center
// Opens from the clock in the menu bar, at the right of the screen: JanOS's notifications, then widgets (calendar,
// weather, clock, battery, system, storage, security). It slides in, reads its widgets' data in the background, and
// redraws once a second only while it shows.
class NotificationCenter : Form
{
    readonly float scale;
    readonly Font head, bold, font, small, tiny, huge, big;
    readonly List<KeyValuePair<Rectangle, Action>> hits = new List<KeyValuePair<Rectangle, Action>>();
    readonly List<KeyValuePair<Rectangle, NoticeBoard.Item>> cards = new List<KeyValuePair<Rectangle, NoticeBoard.Item>>();
    readonly Anim show = new Anim(0);
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 1000 };
    bool closing, reading;
    DateTime hidden = DateTime.MinValue;
    int scroll, contentH, ticks;
    Point mouse = new Point(-1, -1);
    NoticeBoard.Item hovered;
    Bitmap content, last;
    public Action<string> OpenSettings;
    public static NotificationCenter Current;

    // widget data, read in the background
    int cpu = -1, memory = -1;
    long driveFree = -1, driveSize;
    bool? defender, firewall, protect;
    DateTime securityAt = DateTime.MinValue;

    public static readonly string[] WidgetKeys = { "calendar", "weather", "clock", "battery", "system", "storage", "security" };
    public static readonly string[] WidgetNames = { "Calendar", "Weather", "Clock", "Battery", "System", "Storage", "Security" };

    int S(float v) { return (int)Math.Round(v * scale); }
    int M { get { return S(24); } }
    int W { get { return S(356); } }

    public NotificationCenter(float scale)
    {
        this.scale = scale;
        Current = this;
        Text = "JanOS Notification Center";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        head = new Font("Segoe UI Semibold", S(15), GraphicsUnit.Pixel);
        bold = new Font("Segoe UI Semibold", S(13.5f), GraphicsUnit.Pixel);
        font = new Font("Segoe UI", S(13), GraphicsUnit.Pixel);
        small = new Font("Segoe UI", S(12), GraphicsUnit.Pixel);
        tiny = new Font("Segoe UI Semibold", S(10.5f), GraphicsUnit.Pixel);
        big = new Font("Segoe UI Semibold", S(24), GraphicsUnit.Pixel);
        huge = new Font("Segoe UI Light", S(40), GraphicsUnit.Pixel);
        Deactivate += (s, e) => { if (!Program.Hidden) { Close(true); } };
        tick.Tick += (s, e) =>
        {
            if (!Visible || closing) { return; }
            ticks++;
            if (ticks % 5 == 0) { ReadData(); }
            if (Shows("clock") || ticks % 5 == 0) { Render(); }
        };
        NoticeBoard.Changed += () => { try { if (IsHandleCreated && Visible) { BeginInvoke(new Action(Render)); } } catch (Exception) { } };
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80; return cp; } }   // layered, tool window
    protected override bool ShowWithoutActivation { get { return Program.Hidden; } }

    public bool JustHidden { get { return (DateTime.Now - hidden).TotalMilliseconds < 350; } }

    public static List<string> Widgets()
    {
        string v = Prefs.Get("widgets", "calendar,weather,battery,system,storage,security,clock");
        return v.Split(',').Select(w => w.Trim().ToLowerInvariant()).Where(w => WidgetKeys.Contains(w)).Distinct().ToList();
    }
    static bool Shows(string key) { return Widgets().Contains(key); }

    Rectangle on;       // the screen it is on
    public void Open(Rectangle screen)
    {
        on = screen;
        closing = false;
        scroll = 0;
        hovered = null;
        show.Set(0);
        ReadData();
        Render();
        Show();
        if (!Program.Hidden) { Activate(); Native.SetForegroundWindow(Handle); }
        if (show.Go(1, 240, true)) { Motion.Run(() => { if (!Visible || closing) { return false; } Compose(); return show.Moving; }); } else { show.Set(1); Compose(); }
        ticks = 0;
        tick.Start();
        NoticeBoard.MarkSeen();
    }

    public void Close(bool animated)
    {
        if (!Visible || closing) { return; }
        hidden = DateTime.Now;
        tick.Stop();
        if (!animated || Motion.Reduced) { Hide(); return; }
        closing = true;
        show.Go(0, 160);
        Motion.Run(() =>
        {
            if (!Visible) { closing = false; return false; }
            Compose();
            if (show.Moving) { return true; }
            Hide();
            closing = false;
            return false;
        });
    }

    public static bool Picture(string file)
    {
        var c = Current;
        if (c == null || !c.Visible || c.last == null) { return false; }
        if (Program.Hidden && c.content != null)   // a test: all of it, also what is scrolled away
        {
            using (var all = c.content.Clone(new Rectangle(0, 0, c.content.Width, Math.Min(c.content.Height, c.contentH + c.M * 2)), c.content.PixelFormat)) { all.Save(file, ImageFormat.Png); }
            return true;
        }
        c.last.Save(file, ImageFormat.Png);
        return true;
    }

    // ---- data for the widgets
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    void ReadData()
    {
        if (reading) { return; }
        reading = true;
        bool security = (DateTime.Now - securityAt).TotalSeconds > 60;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                long i1, k1, u1, i2, k2, u2;
                if (GetSystemTimes(out i1, out k1, out u1))
                {
                    Thread.Sleep(400);
                    if (GetSystemTimes(out i2, out k2, out u2))
                    {
                        long total = (k2 - k1) + (u2 - u1);
                        cpu = total > 0 ? (int)Math.Round(100.0 * (total - (i2 - i1)) / total) : 0;
                    }
                }
                memory = ThisPC.MemoryLoad();
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                driveFree = d.AvailableFreeSpace;
                driveSize = d.TotalSize;
                if (security)
                {
                    var df = Privacy.Defender();
                    object rt;
                    defender = df != null && df.TryGetValue("RealTimeProtectionEnabled", out rt) && rt is bool ? (bool?)(bool)rt : null;
                    firewall = Privacy.FirewallOn();
                    protect = Shield.On();
                    securityAt = DateTime.Now;
                }
            }
            catch (Exception ex) { Log.Write("widgets: " + ex.Message); }
            reading = false;
            try { if (IsHandleCreated && Visible) { BeginInvoke(new Action(Render)); } } catch (Exception) { }
        });
    }

    // ---- drawing
    Color Ink { get { return Theme.Dark ? Color.FromArgb(240, 240, 242) : Color.FromArgb(28, 28, 30); } }
    Color Dim { get { return Theme.Dark ? Color.FromArgb(160, 160, 166) : Color.FromArgb(112, 112, 118); } }
    Color Card { get { return Theme.Dark ? Color.FromArgb(255, 54, 54, 59) : Color.FromArgb(255, 252, 252, 253); } }
    Color Track { get { return Theme.Dark ? Color.FromArgb(70, 70, 76) : Color.FromArgb(226, 226, 230); } }
    static readonly Color Red = Color.FromArgb(255, 59, 48), Green = Color.FromArgb(52, 199, 89), Orange = Color.FromArgb(255, 149, 0), Blue = Color.FromArgb(0, 122, 255);

    void Hit(Rectangle r, Action a) { hits.Add(new KeyValuePair<Rectangle, Action>(r, a)); }

    void Label(Graphics g, string t, Font f, Color c, RectangleF r, bool center = false, bool right = false, bool wrap = false)
    {
        using (var b = new SolidBrush(c))
        using (var sf = new StringFormat { Alignment = center ? StringAlignment.Center : (right ? StringAlignment.Far : StringAlignment.Near), LineAlignment = wrap ? StringAlignment.Near : StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
        {
            if (!wrap) { sf.FormatFlags = StringFormatFlags.NoWrap; }
            g.DrawString(t ?? "", f, b, r, sf);
        }
    }

    void Glyph(Graphics g, string glyph, float px, Color c, RectangleF r)
    {
        using (var f = new Font(Glyphs.IconFont, px, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(c))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) { g.DrawString(glyph, f, b, r, sf); }
    }

    void Box(Graphics g, Rectangle r, Color c, int radius)
    {
        using (var path = Theme.Round(r, radius))
        using (var b = new SolidBrush(c)) { g.FillPath(b, path); }
    }

    void Ring(Graphics g, RectangleF r, double part, Color c, float width)
    {
        using (var p = new Pen(Track, width)) { g.DrawEllipse(p, r); }
        if (part > 0.001)
        {
            using (var p = new Pen(c, width) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawArc(p, r, -90, (float)(360 * Math.Min(1, part))); }
        }
    }

    void Render()
    {
        if (!IsHandleCreated) { CreateHandle(); }
        hits.Clear();
        cards.Clear();
        var bmp = new Bitmap(W + M * 2, S(2200), PixelFormat.Format32bppPArgb);
        int y;
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            y = DrawAll(g, M + S(12), M + S(12), W - S(24));
        }
        if (content != null) { content.Dispose(); }
        content = bmp;
        contentH = y + S(12) - M;
        Compose();
    }

    int DrawAll(Graphics g, int x, int y, int w)
    {
        // notifications
        var list = NoticeBoard.All();
        Label(g, "Notifications", head, Ink, new RectangleF(x + S(4), y, w / 2, S(26)));
        if (list.Count > 0)
        {
            var clear = new Rectangle(x + w - S(80), y, S(80), S(26));
            Label(g, "Clear All", small, Dim, clear, false, true);
            Hit(clear, () => { NoticeBoard.Clear(); Render(); });
        }
        y += S(32);
        if (list.Count == 0)
        {
            var r = new Rectangle(x, y, w, S(52));
            Box(g, r, Card, S(16));
            Label(g, "No Notifications", font, Dim, r, true);
            y = r.Bottom + S(8);
        }
        foreach (var it in list.Take(6))
        {
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisWord })
            {
                var textSize = g.MeasureString(it.Text, small, w - S(70), sf);
                int th = Math.Min((int)Math.Ceiling(small.GetHeight(g) * 2), (int)Math.Ceiling(textSize.Height));   // two lines at most
                var r = new Rectangle(x, y, w, S(46) + th);
                Box(g, r, Card, S(16));
                string glyph; Color tile;
                AppLook(it, out glyph, out tile);
                Glyphs.Tile(g, new Rectangle(r.X + S(12), r.Y + S(12), S(34), S(34)), tile, glyph);
                Label(g, Ago(it.When), tiny, Dim, new RectangleF(r.Right - S(90), r.Y + S(10), S(78), S(18)), false, true);
                Label(g, it.Title, bold, Ink, new RectangleF(r.X + S(56), r.Y + S(9), w - S(150), S(20)));
                Label(g, it.Text, small, Dim, new RectangleF(r.X + S(56), r.Y + S(30), w - S(70), th + S(2)), false, false, true);
                if (hovered != null && hovered.Line == it.Line)
                {
                    var x0 = new Rectangle(r.X - S(6), r.Y - S(6), S(20), S(20));
                    Box(g, x0, Theme.Dark ? Color.FromArgb(90, 90, 96) : Color.FromArgb(214, 214, 220), S(10));
                    Glyph(g, "\uE711", S(9), Ink, x0);
                    var gone = it;
                    Hit(Rectangle.Inflate(x0, S(4), S(4)), () => { hovered = null; NoticeBoard.Remove(gone); });
                }
                var target = it;
                cards.Add(new KeyValuePair<Rectangle, NoticeBoard.Item>(r, it));
                Hit(r, () => OpenNotice(target));
                y = r.Bottom + S(8);
            }
        }
        if (list.Count > 6) { Label(g, (list.Count - 6) + " more, older", small, Dim, new RectangleF(x + S(4), y, w, S(20))); y += S(24); }
        var other = new Rectangle(x + S(4), y, w - S(8), S(22));
        Label(g, "Other apps' notifications are in Windows' list \u203A", small, Dim, other);
        Hit(other, () => { Close(false); Apps.Keys(0x5B, 0x4E); });
        y += S(34);

        // widgets: two small ones side by side, a wide one alone
        var keys = Widgets();
        int half = (w - S(12)) / 2;
        int col = 0;
        foreach (string k in keys)
        {
            bool wide = k == "calendar";
            if (wide && col == 1) { y += half + S(12); col = 0; }
            var r = wide ? new Rectangle(x, y, w, half) : new Rectangle(x + col * (half + S(12)), y, half, half);
            Box(g, r, Card, S(20));
            switch (k)
            {
                case "calendar": CalendarWidget(g, r); break;
                case "weather": WeatherWidget(g, r); break;
                case "clock": ClockWidget(g, r); break;
                case "battery": BatteryWidget(g, r); break;
                case "system": SystemWidget(g, r); break;
                case "storage": StorageWidget(g, r); break;
                case "security": SecurityWidget(g, r); break;
            }
            if (wide) { y += half + S(12); }
            else if (col == 1) { y += half + S(12); col = 0; }
            else { col = 1; }
        }
        if (col == 1) { y += half + S(12); }
        var edit = new Rectangle(x + (w - S(130)) / 2, y + S(2), S(130), S(30));
        Box(g, edit, Card, S(15));
        Label(g, "Edit Widgets\u2026", small, Ink, edit, true);
        Hit(edit, () => Settings("notifications"));
        return edit.Bottom;
    }

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) { return "now"; }
        if (d.TotalHours < 1) { return (int)d.TotalMinutes + "m ago"; }
        if (d.TotalDays < 1) { return (int)d.TotalHours + "h ago"; }
        if (d.TotalDays < 7) { return t.ToString("ddd", CultureInfo.CurrentCulture); }
        return t.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern, CultureInfo.CurrentCulture);
    }

    public static void AppLook(NoticeBoard.Item it, out string glyph, out Color tile)
    {
        string a = (it.App ?? "").ToLowerInvariant();
        if (a.Contains("protect")) { glyph = "\uEA18"; tile = Green; }
        else if (a.Contains("windows update")) { glyph = "\uE895"; tile = Blue; }
        else if (a.Contains("update")) { glyph = "\uE895"; tile = Color.FromArgb(142, 142, 147); }
        else if (a.Contains("clock") || a.Contains("timer")) { glyph = "\uE916"; tile = Orange; }
        else if (a.Contains("storage")) { glyph = "\uEDA2"; tile = Color.FromArgb(142, 142, 147); }
        else if (a.Contains("watch")) { glyph = "\uE774"; tile = Blue; }
        else if (a == "janos") { glyph = "\uE713"; tile = Color.FromArgb(142, 142, 147); }
        else { glyph = "\uEA8F"; tile = Red; }
    }

    void OpenNotice(NoticeBoard.Item it)
    {
        string o = it.Open ?? "";
        if (o.StartsWith("settings:", StringComparison.OrdinalIgnoreCase)) { Settings(o.Substring(9)); }
        else if (o.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { Close(false); Apps.Open(o); }
    }

    void Settings(string page) { Close(false); if (OpenSettings != null) { OpenSettings(page); } }

    // ---- widgets
    void CalendarWidget(Graphics g, Rectangle r)
    {
        var now = DateTime.Now;
        var c = CultureInfo.CurrentCulture;
        int lw = S(118);
        Label(g, now.ToString("dddd", c).ToUpper(c), tiny, Red, new RectangleF(r.X + S(16), r.Y + S(14), lw, S(18)));
        Label(g, now.Day.ToString(c), huge, Ink, new RectangleF(r.X + S(10), r.Y + S(30), lw, S(56)));
        Label(g, now.ToString("MMMM yyyy", c), small, Dim, new RectangleF(r.X + S(16), r.Y + S(88), lw, S(18)));
        int up = Math.Max(0, (new DateTime(now.Year, 12, 31) - now).Days);
        Label(g, "Week " + c.Calendar.GetWeekOfYear(now, c.DateTimeFormat.CalendarWeekRule, c.DateTimeFormat.FirstDayOfWeek).ToString(c), small, Dim, new RectangleF(r.X + S(16), r.Bottom - S(52), lw, S(18)));
        Label(g, up + " days left this year", small, Dim, new RectangleF(r.X + S(16), r.Bottom - S(32), lw + S(20), S(18)));
        // the month
        int gx = r.X + lw + S(28), gw = r.Right - S(14) - gx, cw = gw / 7, ch = (r.Height - S(30)) / 7;
        var first = new DateTime(now.Year, now.Month, 1);
        int start = ((int)first.DayOfWeek - (int)c.DateTimeFormat.FirstDayOfWeek + 7) % 7;
        int days = DateTime.DaysInMonth(now.Year, now.Month);
        for (int i = 0; i < 7; i++)
        {
            string dn = c.DateTimeFormat.GetShortestDayName((DayOfWeek)(((int)c.DateTimeFormat.FirstDayOfWeek + i) % 7));
            Label(g, dn.Substring(0, 1), tiny, Dim, new RectangleF(gx + i * cw, r.Y + S(14), cw, ch), true);
        }
        for (int d = 1; d <= days; d++)
        {
            int cell = start + d - 1;
            var rc = new RectangleF(gx + (cell % 7) * cw, r.Y + S(14) + (cell / 7 + 1) * ch, cw, ch);
            if (d == now.Day)
            {
                float s = Math.Min(cw, ch) - S(2);
                using (var b = new SolidBrush(Red)) { g.FillEllipse(b, rc.X + (cw - s) / 2, rc.Y + (ch - s) / 2, s, s); }
                Label(g, d.ToString(c), tiny, Color.White, rc, true);
            }
            else { Label(g, d.ToString(c), tiny, Ink, rc, true); }
        }
    }

    void WeatherWidget(Graphics g, Rectangle r)
    {
        var now = Weather.Get(() => { try { if (IsHandleCreated && Visible) { BeginInvoke(new Action(Render)); } } catch (Exception) { } });
        bool day = now == null || now.Day;
        using (var path = Theme.Round(r, S(20)))
        using (var b = new LinearGradientBrush(r, day ? Color.FromArgb(52, 120, 214) : Color.FromArgb(30, 40, 82), day ? Color.FromArgb(118, 176, 236) : Color.FromArgb(58, 72, 128), LinearGradientMode.Vertical)) { g.FillPath(b, path); }
        if (Weather.Place == null)
        {
            WeatherIcon(g, new RectangleF(r.X + S(16), r.Y + S(16), S(40), S(40)), 2, true);
            Label(g, "Weather", bold, Color.White, new RectangleF(r.X + S(16), r.Y + S(66), r.Width - S(32), S(20)));
            Label(g, "Choose a city \u203A", small, Color.FromArgb(230, 255, 255, 255), new RectangleF(r.X + S(16), r.Y + S(88), r.Width - S(32), S(20)));
            Hit(r, () => Settings("notifications"));
            return;
        }
        Label(g, Weather.Place, bold, Color.White, new RectangleF(r.X + S(14), r.Y + S(12), r.Width - S(28), S(20)));
        if (now == null || double.IsNaN(now.Temp))
        {
            Label(g, "Reading\u2026", small, Color.White, new RectangleF(r.X + S(14), r.Y + S(36), r.Width - S(28), S(20)));
            return;
        }
        Label(g, Math.Round(now.Temp).ToString(CultureInfo.CurrentCulture) + "\u00B0", big, Color.White, new RectangleF(r.X + S(12), r.Y + S(32), r.Width - S(24), S(36)));
        WeatherIcon(g, new RectangleF(r.X + S(16), r.Bottom - S(66), S(26), S(26)), now.Code, now.Day);
        Label(g, Weather.Text(now.Code), small, Color.White, new RectangleF(r.X + S(14), r.Bottom - S(40), r.Width - S(28), S(18)));
        if (!double.IsNaN(now.High))
        {
            Label(g, "H:" + Math.Round(now.High) + "\u00B0  L:" + Math.Round(now.Low) + "\u00B0", small, Color.White, new RectangleF(r.X + S(14), r.Bottom - S(22), r.Width - S(28), S(18)));
        }
        Hit(r, () => Settings("notifications"));
    }

    // a sun, a moon, clouds, rain, snow or a storm, drawn
    void WeatherIcon(Graphics g, RectangleF r, int code, bool day)
    {
        bool cloud = code >= 2, rain = (code >= 51 && code <= 67) || (code >= 80 && code <= 82) || code >= 95, snow = (code >= 71 && code <= 77) || code == 85 || code == 86;
        if (code <= 2)
        {
            var sun = new RectangleF(r.X + r.Width * 0.12f, r.Y + r.Height * 0.08f, r.Width * 0.52f, r.Width * 0.52f);
            if (day)
            {
                using (var b = new SolidBrush(Color.FromArgb(255, 214, 10))) { g.FillEllipse(b, sun); }
            }
            else
            {
                using (var b = new SolidBrush(Color.FromArgb(240, 240, 250))) { g.FillEllipse(b, sun); }
                using (var b = new SolidBrush(Color.FromArgb(40, 52, 100))) { g.FillEllipse(b, sun.X + sun.Width * 0.3f, sun.Y - sun.Height * 0.1f, sun.Width * 0.85f, sun.Height * 0.85f); }
            }
        }
        if (cloud)
        {
            float cx = r.X + r.Width * 0.1f, cy = r.Y + r.Height * 0.35f, cw = r.Width * 0.82f, chh = r.Height * 0.38f;
            using (var b = new SolidBrush(Color.FromArgb(245, 255, 255, 255)))
            {
                g.FillEllipse(b, cx, cy + chh * 0.25f, cw * 0.45f, chh * 0.75f);
                g.FillEllipse(b, cx + cw * 0.22f, cy - chh * 0.15f, cw * 0.5f, chh * 0.95f);
                g.FillEllipse(b, cx + cw * 0.5f, cy + chh * 0.15f, cw * 0.5f, chh * 0.85f);
                g.FillRectangle(b, cx + cw * 0.2f, cy + chh * 0.5f, cw * 0.6f, chh * 0.5f);
            }
        }
        if (rain || snow)
        {
            using (var p = new Pen(Color.FromArgb(200, 225, 255), Math.Max(1.5f, r.Width * 0.06f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var b = new SolidBrush(Color.White))
            {
                for (int i = 0; i < 3; i++)
                {
                    float x = r.X + r.Width * (0.28f + i * 0.22f), y = r.Y + r.Height * 0.82f;
                    if (snow) { g.FillEllipse(b, x - r.Width * 0.04f, y, r.Width * 0.08f, r.Width * 0.08f); }
                    else { g.DrawLine(p, x, y, x - r.Width * 0.06f, y + r.Height * 0.14f); }
                }
            }
        }
        if (code >= 95)
        {
            using (var b = new SolidBrush(Color.FromArgb(255, 214, 10)))
            {
                g.FillPolygon(b, new[] { new PointF(r.X + r.Width * 0.52f, r.Y + r.Height * 0.6f), new PointF(r.X + r.Width * 0.38f, r.Y + r.Height * 0.86f),
                    new PointF(r.X + r.Width * 0.5f, r.Y + r.Height * 0.84f), new PointF(r.X + r.Width * 0.44f, r.Y + r.Height * 1.02f), new PointF(r.X + r.Width * 0.62f, r.Y + r.Height * 0.74f),
                    new PointF(r.X + r.Width * 0.5f, r.Y + r.Height * 0.76f) });
            }
        }
    }

    void ClockWidget(Graphics g, Rectangle r)
    {
        var now = DateTime.Now;
        float d = r.Height - S(44);
        var face = new RectangleF(r.X + (r.Width - d) / 2, r.Y + S(10), d, d);
        using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(28, 28, 30) : Color.White)) { g.FillEllipse(b, face); }
        float cx = face.X + d / 2, cy = face.Y + d / 2;
        for (int i = 0; i < 12; i++)
        {
            double a = i * Math.PI / 6;
            float r1 = d / 2 - S(5), r0 = r1 - (i % 3 == 0 ? S(7) : S(4));
            using (var p = new Pen(Theme.Dark ? Color.FromArgb(200, 200, 205) : Color.FromArgb(60, 60, 66), i % 3 == 0 ? S(2) : S(1)))
            {
                g.DrawLine(p, cx + (float)Math.Sin(a) * r0, cy - (float)Math.Cos(a) * r0, cx + (float)Math.Sin(a) * r1, cy - (float)Math.Cos(a) * r1);
            }
        }
        Action<double, float, float, Color> hand = (turns, length, width, color) =>
        {
            double a = turns * 2 * Math.PI;
            using (var p = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(p, cx, cy, cx + (float)Math.Sin(a) * length, cy - (float)Math.Cos(a) * length); }
        };
        Color handC = Theme.Dark ? Color.White : Color.FromArgb(28, 28, 30);
        hand((now.Hour % 12 + now.Minute / 60.0) / 12.0, d * 0.25f, S(3.5f), handC);
        hand((now.Minute + now.Second / 60.0) / 60.0, d * 0.36f, S(2.5f), handC);
        hand(now.Second / 60.0, d * 0.4f, S(1.2f), Orange);
        using (var b = new SolidBrush(Orange)) { g.FillEllipse(b, cx - S(3), cy - S(3), S(6), S(6)); }
        Label(g, now.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern, CultureInfo.CurrentCulture) + "  " + Place(),
            small, Dim, new RectangleF(r.X + S(6), r.Bottom - S(28), r.Width - S(12), S(20)), true);
    }

    // the first city of the time zone ("(UTC+01:00) Amsterdam, Berlin, ..." gives Amsterdam)
    static string Place()
    {
        string d = TimeZoneInfo.Local.DisplayName;
        int at = d.IndexOf(") ", StringComparison.Ordinal);
        if (at >= 0) { d = d.Substring(at + 2); }
        return d.Split(',')[0].Trim();
    }

    void BatteryWidget(Graphics g, Rectangle r)
    {
        var ps = SystemInformation.PowerStatus;
        bool has = Power.HasBattery;
        int pct = has ? (int)Math.Round(ps.BatteryLifePercent * 100) : 100;
        bool charging = ps.PowerLineStatus == PowerLineStatus.Online;
        float d = r.Height * 0.5f;
        var ring = new RectangleF(r.X + (r.Width - d) / 2, r.Y + S(16), d, d);
        Ring(g, ring, pct / 100.0, pct <= 20 && !charging ? Red : Green, S(6));
        Glyph(g, charging ? "\uE83E" : "\uE83F", S(20), Ink, ring);
        Label(g, has ? pct + "%" : "No battery", bold, Ink, new RectangleF(r.X, ring.Bottom + S(8), r.Width, S(20)), true);
        string t = !has ? "Plugged in" : (charging ? (pct >= 100 ? "Charged" : "Charging") : (Power.TimeLeft() != null ? Power.TimeLeft() + " left" : "On battery"));
        Label(g, t, small, Dim, new RectangleF(r.X + S(6), ring.Bottom + S(28), r.Width - S(12), S(18)), true);
        Hit(r, () => Settings("battery"));
    }

    void SystemWidget(Graphics g, Rectangle r)
    {
        Label(g, "System", bold, Ink, new RectangleF(r.X + S(14), r.Y + S(10), r.Width - S(28), S(20)));
        float d = (r.Width - S(42)) / 2f;
        for (int i = 0; i < 2; i++)
        {
            int v = i == 0 ? cpu : memory;
            var ring = new RectangleF(r.X + S(14) + i * (d + S(14)), r.Y + S(42), d, d);
            Ring(g, ring, Math.Max(0, v) / 100.0, v >= 85 ? Orange : Blue, S(5));
            Label(g, v < 0 ? "\u2013" : v + "%", tiny, Ink, ring, true);
            Label(g, i == 0 ? "CPU" : "Memory", small, Dim, new RectangleF(ring.X - S(6), ring.Bottom + S(6), d + S(12), S(18)), true);
        }
        Hit(r, () => { Close(false); Apps.Open("taskmgr.exe"); });
    }

    void StorageWidget(Graphics g, Rectangle r)
    {
        Label(g, "Storage", bold, Ink, new RectangleF(r.X + S(14), r.Y + S(10), r.Width - S(28), S(20)));
        float d = r.Height * 0.42f;
        var ring = new RectangleF(r.X + (r.Width - d) / 2, r.Y + S(38), d, d);
        double used = driveSize > 0 ? 1 - driveFree / (double)driveSize : 0;
        Ring(g, ring, used, used > 0.9 ? Red : Color.FromArgb(142, 142, 147), S(6));
        Glyph(g, "\uEDA2", S(18), Ink, ring);
        Label(g, driveFree < 0 ? "\u2013" : ThisPC.Size(driveFree) + " free", bold, Ink, new RectangleF(r.X + S(6), ring.Bottom + S(8), r.Width - S(12), S(20)), true);
        Label(g, driveSize > 0 ? "of " + ThisPC.Size(driveSize) + " on " + Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\') : "", small, Dim,
            new RectangleF(r.X + S(6), ring.Bottom + S(28), r.Width - S(12), S(18)), true);
        Hit(r, () => Settings("storage"));
    }

    void SecurityWidget(Graphics g, Rectangle r)
    {
        bool ok = defender != false && firewall != false;
        Glyphs.Tile(g, new Rectangle(r.X + S(14), r.Y + S(14), S(34), S(34)), ok ? Green : Orange, "\uEA18");
        Label(g, ok ? "Protected" : "Check this", bold, Ink, new RectangleF(r.X + S(56), r.Y + S(20), r.Width - S(64), S(22)));
        string[] names = { "Defender", "Firewall", "JanOS Protect" };
        bool?[] states = { defender, firewall, protect };
        for (int i = 0; i < 3; i++)
        {
            float yy = r.Y + S(62) + i * S(24);
            using (var b = new SolidBrush(states[i] == null ? Track : (states[i].Value ? Green : (i == 2 ? Track : Orange)))) { g.FillEllipse(b, r.X + S(16), yy + S(6), S(8), S(8)); }
            Label(g, names[i], small, Ink, new RectangleF(r.X + S(30), yy, r.Width - S(80), S(20)));
            Label(g, states[i] == null ? "\u2013" : (states[i].Value ? "On" : "Off"), small, Dim, new RectangleF(r.Right - S(50), yy, S(38), S(20)), false, true);
        }
        Hit(r, () => Settings("privacy"));
    }

    // ---- the window: a rounded glass panel at the right, sliding in
    void Compose()
    {
        if (content == null) { return; }
        var screen = Displays.Free(Displays.Again(on));
        int maxH = Math.Max(S(200), screen.Height - S(12));
        int h = Math.Min(contentH, maxH - M * 2);
        scroll = Math.Max(0, Math.Min(scroll, contentH - h));
        bool dark = Theme.Dark;
        var frame = new Bitmap(W + M * 2, h + M * 2, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(frame))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var box = new RectangleF(M, M, W, h);
            for (int i = M; i > 0; i -= 3)
            {
                using (var sp = Theme.Round(new RectangleF(box.X - i + S(2), box.Y - i + S(8), box.Width + i * 2 - S(4), box.Height + i * 2 - S(8)), S(22) + i))
                using (var sb = new SolidBrush(Color.FromArgb(dark ? 11 : 7, 0, 0, 0))) { g.FillPath(sb, sp); }
            }
            using (var path = Theme.Round(box, S(22)))
            {
                using (var b = new SolidBrush(dark ? Color.FromArgb(246, 36, 36, 40) : Color.FromArgb(246, 232, 232, 236))) { g.FillPath(b, path); }
                var clip = g.Clip;
                g.SetClip(path, CombineMode.Intersect);
                g.DrawImage(content, new Rectangle(0, M, W + M * 2, h), new Rectangle(0, M + scroll, W + M * 2, h), GraphicsUnit.Pixel);
                g.Clip = clip;
                using (var p = new Pen(dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(36, 0, 0, 0))) { g.DrawPath(p, path); }
            }
        }
        double v = show.Value;
        byte alpha = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(255 * Motion.Clamp(v))));
        int slide = (int)Math.Round((1 - Motion.Clamp(v)) * S(36));
        int left = screen.Right - W - M - S(6) + slide, top = screen.Top + S(6) - M;
        if (Program.Hidden) { left = -32000; top = -32000; }
        Layered.Apply(this, frame, new Point(left, top), alpha);
        if (last != null) { last.Dispose(); }
        last = frame;
    }

    // ---- the pointer and keys
    Point ContentPoint(Point p) { return new Point(p.X, p.Y + scroll); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = ContentPoint(e.Location);
        NoticeBoard.Item over = null;
        foreach (var c in cards) { if (Rectangle.Inflate(c.Key, S(8), S(8)).Contains(p)) { over = c.Value; break; } }
        if ((over == null) != (hovered == null) || (over != null && hovered != null && over.Line != hovered.Line)) { hovered = over; Render(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hovered != null) { hovered = null; Render(); } }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) { return; }
        var p = ContentPoint(e.Location);
        // the last one added is on top (the close button of a notice comes after its card)
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            if (hits[i].Key.Contains(p)) { hits[i].Value(); return; }
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        scroll -= Math.Sign(e.Delta) * S(80);
        Compose();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & Keys.KeyCode) == Keys.Escape) { Close(true); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

// Control Center: quick switches under the menu bar. The main view has Wi-Fi, Bluetooth, Focus, Night Shift,
// brightness, volume, Now Playing and small buttons; Wi-Fi, Bluetooth, Focus, Display, Sound and Battery open their
// own view inside the panel. It opens with a short fade and grow, and moves between views with a cross-fade while
// its height follows. Slow readings (networks, devices, brightness, energy use) come from background threads.
class ControlCenter : Form
{
    readonly float scale;
    readonly Font font, bold, small, tiny, big;
    readonly List<KeyValuePair<Rectangle, Action>> hits = new List<KeyValuePair<Rectangle, Action>>();
    class Slide { public string Key; public Rectangle Track; public Action<int> Live; }
    readonly List<Slide> slides = new List<Slide>();
    readonly System.Windows.Forms.Timer again = new System.Windows.Forms.Timer { Interval = 2500 };
    readonly Anims anims;
    readonly Anim show = new Anim(0), swap = new Anim(1);
    Slide drag;
    int dragValue;
    DateTime dragLast, hidden = DateTime.MinValue;
    Point mouse = new Point(-1, -1), anchor;
    Rectangle pressed;
    Bitmap content, before, last;      // this view's content, the view before it (while they swap), the last frame
    int contentH, beforeH;
    string view = "main";
    bool fromMain, closing, asking;
    int hover = -1;
    // what is shown; read in the background
    Wifi.Info wifi;
    bool? bt;
    bool btKnown, reading, scanning;
    int bright = -2;
    List<Bluetooth.Device> devices;
    List<Sound.Device> outputs;
    List<KeyValuePair<string, double>> energy;
    string joining;
    public Action<string> OpenSettings;
    public Action<TimeSpan> StartTimer;
    public static ControlCenter Current;

    static readonly string[] FocusModes = { "Do Not Disturb", "Sleep", "Work", "Personal", "Gaming" };
    static readonly string[] FocusGlyphs = { "\uE708", "\uE708", "\uE821", "\uE77B", "\uE7FC" };
    static readonly Color[] FocusTiles = { Color.FromArgb(88, 86, 214), Color.FromArgb(48, 176, 199), Color.FromArgb(0, 122, 255), Color.FromArgb(175, 82, 222), Color.FromArgb(52, 199, 89) };

    int S(float v) { return (int)Math.Round(v * scale); }
    int M { get { return S(24); } }     // the shadow around the panel
    int W { get { return S(340); } }
    public string View { get { return view; } }

    public ControlCenter(float scale)
    {
        this.scale = scale;
        Current = this;
        Text = "JanOS Control Center";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        font = new Font("Segoe UI Semibold", S(13.5f), GraphicsUnit.Pixel);
        bold = new Font("Segoe UI Semibold", S(14), GraphicsUnit.Pixel);
        big = new Font("Segoe UI Semibold", S(16), GraphicsUnit.Pixel);
        small = new Font("Segoe UI", S(12), GraphicsUnit.Pixel);
        tiny = new Font("Segoe UI", S(11), GraphicsUnit.Pixel);
        anims = new Anims(() => { if (Visible && !closing) { Refresh(); } });
        Deactivate += (s, e) => { if (!Program.Hidden && !asking) { Close(true); } };
        again.Tick += (s, e) => { if (Visible && drag == null && !closing) { Read(); } };
        VisibleChanged += (s, e) => { if (Visible) { again.Start(); } else { again.Stop(); drag = null; } };
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80; return cp; } }   // layered, tool window
    protected override bool ShowWithoutActivation { get { return Program.Hidden; } }

    // true for a moment after it closed by itself: the click on the menu bar that closed it should not open it again
    public bool JustHidden { get { return (DateTime.Now - hidden).TotalMilliseconds < 350; } }

    public void Open(string what, Point topRight)
    {
        anchor = topRight;
        view = what ?? "main";
        fromMain = false;
        closing = false;
        if (before != null) { before.Dispose(); before = null; }
        swap.Set(1);
        show.Set(0);
        Render();
        Show();
        if (!Program.Hidden) { Activate(); Native.SetForegroundWindow(Handle); }
        if (show.Go(1, 220, true)) { Motion.Run(OpenStep); } else { show.Set(1); Compose(); }
        Read();
        ReadFor(view);
    }

    bool OpenStep() { if (!Visible || closing) { return false; } Compose(); return show.Moving || swap.Moving; }

    public void Close(bool animated)
    {
        if (!Visible || closing) { return; }
        hidden = DateTime.Now;
        if (!animated || Motion.Reduced) { Hide(); return; }
        closing = true;
        show.Go(0, 130);
        Motion.Run(() =>
        {
            if (!Visible) { closing = false; return false; }
            Compose();
            if (show.Moving) { return true; }
            Hide();
            closing = false;
            return false;
        });
    }

    public static bool Picture(string file)
    {
        var c = Current;
        if (c == null || !c.Visible || c.last == null) { return false; }
        c.last.Save(file, ImageFormat.Png);
        return true;
    }

    void Ui(Action a) { try { if (IsHandleCreated && !IsDisposed) { BeginInvoke(a); } } catch (Exception) { } }

    // ---- reading
    void Read()
    {
        if (reading) { return; }
        reading = true;
        bool scan = view == "wifi";
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Wifi.Info w = null;
            bool? b = null;
            int br = -1;
            try { w = Wifi.Read(scan); } catch (Exception ex) { Log.Write("control center, Wi-Fi: " + ex.Message); }
            try { b = Bluetooth.On(); } catch (Exception ex) { Log.Write("control center, Bluetooth: " + ex.Message); }
            try { br = drag != null && drag.Key == "bright" ? bright : Screens.Brightness(); } catch (Exception ex) { Log.Write("control center, brightness: " + ex.Message); }
            Ui(() =>
            {
                wifi = w;
                bt = b;
                btKnown = true;
                if (drag == null || drag.Key != "bright") { bright = br; }
                reading = false;
                scanning = false;
                if (Visible && !closing) { Refresh(); }
            });
        });
    }

    // what a view reads when it opens
    void ReadFor(string v)
    {
        if (v == "wifi") { scanning = true; reading = false; Read(); }
        if (v == "bluetooth") { Later(() => Bluetooth.Paired(), r => devices = r); }
        if (v == "sound") { Later(() => Sound.Devices(true), r => outputs = r); }
        if (v == "battery") { energy = null; Later(() => Energy(), r => energy = r); }
    }

    void Later<T>(Func<T> read, Action<T> done)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            T r = default(T);
            try { r = read(); } catch (Exception ex) { Log.Write("control center: " + ex.Message); }
            Ui(() => { done(r); if (Visible && !closing) { Refresh(); } });
        });
    }

    // apps using the most processor time over two seconds (the energy they use follows it)
    static List<KeyValuePair<string, double>> Energy()
    {
        var first = new Dictionary<int, TimeSpan>();
        foreach (var p in Process.GetProcesses()) { try { first[p.Id] = p.TotalProcessorTime; } catch (Exception) { } finally { p.Dispose(); } }
        var t0 = DateTime.Now;
        Thread.Sleep(2000);
        double span = (DateTime.Now - t0).TotalMilliseconds * Environment.ProcessorCount;
        var use = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                TimeSpan was;
                if (p.Id == 0 || !first.TryGetValue(p.Id, out was)) { continue; }
                double share = (p.TotalProcessorTime - was).TotalMilliseconds / span * 100;
                string name = p.ProcessName;
                try { string d = p.MainModule.FileVersionInfo.FileDescription; if (!string.IsNullOrEmpty(d)) { name = d.Trim(); } } catch (Exception) { }
                double v;
                use.TryGetValue(name, out v);
                use[name] = v + share;
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
        return use.Where(x => x.Value >= 3).OrderByDescending(x => x.Value).Take(5).ToList();
    }

    // runs a switch in the background, then reads everything again
    void Flip(Func<bool> job, string what)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            bool ok = false;
            try { ok = job(); } catch (Exception ex) { Log.Write("control center, " + what + ": " + ex.Message); }
            if (!ok) { Log.Write("control center: " + what + " did not change"); }
            Ui(() => { reading = false; Read(); if (view == "bluetooth") { ReadFor("bluetooth"); } });
        });
    }

    void Settings(string page) { Close(false); if (OpenSettings != null) { OpenSettings(page); } }

    // another view inside the panel: the old one fades out, the new one in, and the height follows
    public static void TestMotion(int step)
    {
        if (Current == null || Current.IsDisposed || !Current.Visible) { return; }
        string[] views = { "wifi", "main", "display", "main", "battery", "main", "sound", "main" };
        Current.Go(views[step % views.Length]);
    }

    void Go(string to)
    {
        if (to == view) { return; }
        fromMain = to != "main";
        if (before != null) { before.Dispose(); }
        before = content;
        beforeH = contentH;
        content = null;
        view = to;
        ReadFor(to);
        DrawContent();
        swap.Set(0);
        if (Motion.Reduced) { swap.Set(1); Compose(); return; }
        swap.Go(1, 230);
        Motion.Run(OpenStep);
    }

    void Hot(Rectangle r, Action a) { hits.Add(new KeyValuePair<Rectangle, Action>(r, a)); }

    // ---- drawing: the content of the view (no panel), then the frame
    new void Refresh() { DrawContent(); Compose(); }

    void Render() { DrawContent(); }

    Color Ink { get { return Theme.Dark ? Color.FromArgb(240, 240, 242) : Color.FromArgb(28, 28, 30); } }
    Color Dim { get { return Theme.Dark ? Color.FromArgb(160, 160, 166) : Color.FromArgb(112, 112, 118); } }
    Color Off { get { return Theme.Dark ? Color.FromArgb(88, 88, 94) : Color.FromArgb(222, 222, 226); } }
    Color TileColor { get { return Theme.Dark ? Color.FromArgb(255, 58, 58, 63) : Color.FromArgb(255, 252, 252, 253); } }

    void DrawContent()
    {
        if (!IsHandleCreated) { CreateHandle(); }
        hits.Clear();
        slides.Clear();
        var bmp = new Bitmap(W + M * 2, S(900), PixelFormat.Format32bppPArgb);
        int h;
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            int x = M + S(12), y = M + S(12), inner = W - S(24);
            switch (view)
            {
                case "wifi": y = WifiView(g, x, y, inner); break;
                case "bluetooth": y = BluetoothView(g, x, y, inner); break;
                case "focus": y = FocusView(g, x, y, inner); break;
                case "display": y = DisplayView(g, x, y, inner); break;
                case "sound": y = SoundView(g, x, y, inner); break;
                case "battery": y = BatteryView(g, x, y, inner); break;
                default: y = MainView(g, x, y, inner); break;
            }
            h = y + S(12) - M;
        }
        if (content != null) { content.Dispose(); }
        content = bmp;
        contentH = h;
    }

    void Compose()
    {
        if (content == null) { DrawContent(); }
        double sw = swap.Value;
        int h = before != null && swap.Moving ? (int)Motion.Lerp(beforeH, contentH, Motion.EaseOut(sw)) : contentH;
        if (!swap.Moving && before != null) { before.Dispose(); before = null; }
        bool dark = Theme.Dark;
        var frame = new Bitmap(W + M * 2, h + M * 2, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(frame))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var box = new RectangleF(M, M, W, h);
            for (int i = M; i > 0; i -= 3)   // the shadow
            {
                using (var sp = Theme.Round(new RectangleF(box.X - i + S(2), box.Y - i + S(8), box.Width + i * 2 - S(4), box.Height + i * 2 - S(8)), S(22) + i))
                using (var sb = new SolidBrush(Color.FromArgb(dark ? 11 : 7, 0, 0, 0))) { g.FillPath(sb, sp); }
            }
            using (var path = Theme.Round(box, S(22)))
            {
                using (var b = new SolidBrush(dark ? Color.FromArgb(250, 38, 38, 42) : Color.FromArgb(250, 234, 234, 238))) { g.FillPath(b, path); }
                var clip = g.Clip;
                g.SetClip(path, CombineMode.Intersect);
                var src = new Rectangle(0, 0, W + M * 2, h + M);
                if (before != null && swap.Moving)
                {
                    Faded(g, before, src, 1 - sw);
                    Faded(g, content, src, sw);
                }
                else { g.DrawImage(content, src, src, GraphicsUnit.Pixel); }
                g.Clip = clip;
                using (var p = new Pen(dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(36, 0, 0, 0))) { g.DrawPath(p, path); }
            }
        }
        // opening and closing: grow from 94% at the top right, under the menu bar icon, and fade
        double v = show.Value;
        byte alpha = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(255 * Motion.Clamp(v))));
        Bitmap shown = frame;
        if (v < 0.999)
        {
            float s = (float)(0.94 + 0.06 * v);
            shown = new Bitmap(frame.Width, frame.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(shown))
            {
                g.InterpolationMode = InterpolationMode.Bilinear;
                float px = M + W - S(24), py = M;
                g.TranslateTransform(px, py);
                g.ScaleTransform(s, s);
                g.TranslateTransform(-px, -py);
                g.DrawImage(frame, 0, 0);
            }
            frame.Dispose();
        }
        var screen = Displays.Free(Displays.At(anchor));
        int left = anchor.X - W - M, top = anchor.Y - M;
        if (!Program.Hidden) { left = Math.Max(screen.Left - M + S(4), Math.Min(left, screen.Right - W - M - S(6))); }
        Layered.Apply(this, shown, new Point(left, top), alpha);
        if (last != null) { last.Dispose(); }
        last = shown;
    }

    static void Faded(Graphics g, Bitmap b, Rectangle src, double alpha)
    {
        if (alpha <= 0.01) { return; }
        using (var ia = new ImageAttributes())
        {
            ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)Motion.Clamp(alpha) });
            g.DrawImage(b, src, src.X, src.Y, src.Width, src.Height, GraphicsUnit.Pixel, ia);
        }
    }

    void Card(Graphics g, Rectangle r)
    {
        using (var path = Theme.Round(r, S(16)))
        using (var b = new SolidBrush(TileColor))
        using (var p = new Pen(Theme.Dark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(18, 0, 0, 0)))
        {
            g.FillPath(b, path);
            g.DrawPath(p, path);
            if (!pressed.IsEmpty && r.Contains(pressed)) { using (var d = new SolidBrush(Color.FromArgb(Theme.Dark ? 30 : 18, Theme.Dark ? 255 : 0, Theme.Dark ? 255 : 0, Theme.Dark ? 255 : 0))) { g.FillPath(d, path); } }
        }
    }

    // ---- the main view
    int MainView(Graphics g, int x, int y, int inner)
    {
        int gap = S(10), half = (inner - gap) / 2;
        var conn = new Rectangle(x, y, half, S(140));
        Card(g, conn);
        bool wifiOn = wifi != null && wifi.On;
        string wifiSub = wifi == null ? "\u2026" : !wifi.Present ? "Not available" : wifi.HardwareOff ? "Off (Wi-Fi switch)" : !wifi.On ? "Off" : (string.IsNullOrEmpty(wifi.Name) ? "Not connected" : wifi.Name);
        Switch(g, new Rectangle(conn.X + S(10), conn.Y + S(16), conn.Width - S(16), S(44)), "wifi", "\uE701", "Wi-Fi", wifiSub, wifiOn,
            wifi != null && wifi.Present && !wifi.HardwareOff ? (Action)(() => FlipWifi(!wifiOn)) : null, () => Go("wifi"));
        bool btOn = bt == true;
        string btSub = !btKnown ? "\u2026" : bt == null ? "Not available" : (btOn ? "On" : "Off");
        Switch(g, new Rectangle(conn.X + S(10), conn.Y + S(80), conn.Width - S(16), S(44)), "bt", "\uE702", "Bluetooth", btSub, btOn,
            bt != null ? (Action)(() => FlipBluetooth(!btOn)) : null, () => Go("bluetooth"));

        var focus = new Rectangle(conn.Right + gap, y, half, (S(140) - gap) / 2);
        Card(g, focus);
        bool focusOn = Notify.FocusOn;
        Switch(g, new Rectangle(focus.X + S(10), focus.Y + (focus.Height - S(44)) / 2, focus.Width - S(16), S(44)), "focus", "\uE708", "Focus",
            focusOn ? Prefs.Get("focus_mode", "Do Not Disturb") : "Off", focusOn,
            () => { if (Notify.FocusOn) { Notify.EndFocus(); } else { Notify.StartFocus(null); } Refresh(); }, () => Go("focus"));
        var night = new Rectangle(focus.X, focus.Bottom + gap, half, focus.Height);
        Card(g, night);
        bool nightOn = Screens.NightShiftNow();
        string ns = Prefs.Get("nightshift", "off").ToLowerInvariant();
        Switch(g, new Rectangle(night.X + S(10), night.Y + (night.Height - S(44)) / 2, night.Width - S(16), S(44)), "night", "\uE706", "Night Shift",
            ns == "schedule" ? (nightOn ? "On until 7 AM" : "From 10 PM") : (nightOn ? "On" : "Off"), nightOn,
            () => { Prefs.Set("nightshift", nightOn ? "off" : "on"); Screens.Follow(false); Refresh(); }, () => Go("display"));
        y = conn.Bottom + gap;

        if (bright >= 0)
        {
            var r = new Rectangle(x, y, inner, S(64));
            Card(g, r);
            Bar(g, r, "Display", "bright", Now("bright", bright), "\uE706", v => { bright = v; Screens.SetBrightnessSoon(v); }, null);
            Hot(new Rectangle(r.X, r.Y, r.Width, S(26)), () => Go("display"));
            y = r.Bottom + gap;
        }
        int vol = Sound.Volume(true);
        if (vol >= 0)
        {
            bool muted = Sound.Muted(true);
            var r = new Rectangle(x, y, inner, S(64));
            Card(g, r);
            Bar(g, r, "Sound", "vol", Now("vol", muted ? 0 : vol), muted ? "\uE74F" : "\uE767", SetVolume, () => { Sound.SetMuted(true, !Sound.Muted(true)); Refresh(); });
            Hot(new Rectangle(r.X, r.Y, r.Width, S(26)), () => Go("sound"));
            y = r.Bottom + gap;
        }
        if (NowPlaying.Has && Prefs.Get("nowplaying", "1") != "0")
        {
            var r = new Rectangle(x, y, inner, S(64));
            Card(g, r);
            Glyphs.Tile(g, new Rectangle(r.X + S(12), r.Y + S(12), S(40), S(40)), Color.FromArgb(255, 45, 85), "\uE8D6");
            int bx = r.Right - S(110);
            Label(g, NowPlaying.Title, bold, Ink, new Rectangle(r.X + S(62), r.Y + S(12), bx - r.X - S(66), S(20)), false);
            Label(g, NowPlaying.Artist.Length > 0 ? NowPlaying.Artist : "Now Playing", small, Dim, new Rectangle(r.X + S(62), r.Y + S(32), bx - r.X - S(66), S(18)), false);
            string[] gl = { "\uE892", NowPlaying.Playing ? "\uE769" : "\uE768", "\uE893" };
            Action[] act = { NowPlaying.Previous, NowPlaying.Toggle, NowPlaying.Next };
            for (int i = 0; i < 3; i++)
            {
                var b = new Rectangle(bx + i * S(34), r.Y + S(16), S(32), S(32));
                if (b.Contains(mouse)) { using (var hb = new SolidBrush(Color.FromArgb(Theme.Dark ? 30 : 16, Ink))) { g.FillEllipse(hb, b); } }
                Glyph(g, gl[i], i == 1 ? S(17) : S(14), Ink, b);
                var a = act[i];
                Hot(b, () => { a(); });
            }
            y = r.Bottom + gap;
        }

        // the small buttons, four in a row
        bool dark = Theme.Dark, low = Power.Mode() == Power.Efficiency;
        string[] names = { "Lock Screen", "Screenshot", "Dark Mode", "Low Power", "Cast", "Zoom", "Keyboard", "Timer" };
        string[] glyphs = { "\uE72E", "\uE722", "\uE793", "\uE83F", "\uEC15", "\uE71E", "\uE765", "\uE916" };
        bool[] lit = { false, false, dark, low, false, Access.Running("Magnify"), Access.Running("osk"), false };
        Action[] acts = {
            () => { Close(false); Locker.Now(); },
            () => { Close(false); Soon(250, () => Apps.Keys(0x5B, 0x10, 0x53)); },
            () => { SetDark(!Theme.Dark); },
            () => { Power.SetMode(low ? Power.Balanced : Power.Efficiency); Refresh(); },
            () => { Close(false); Soon(200, () => Apps.Keys(0x5B, 0x4B)); },
            () => { if (Access.Running("Magnify")) { Apps.Keys(0x5B, 0x1B); } else { Apps.Open("magnify.exe"); } Soon(700, Refresh); },
            () => { if (Access.Running("osk")) { foreach (var p in Process.GetProcessesByName("osk")) { try { p.CloseMainWindow(); } catch (Exception) { } } } else { Apps.Open("osk.exe"); } Soon(700, Refresh); },
            null };
        int gap2 = S(8), quarter = (inner - gap2 * 3) / 4;
        for (int i = 0; i < names.Length; i++)
        {
            var r = new Rectangle(x + (i % 4) * (quarter + gap2), y + (i / 4) * (S(74) + gap2), quarter, S(74));
            Card(g, r);
            var c = new Rectangle(r.X + (r.Width - S(32)) / 2, r.Y + S(9), S(32), S(32));
            Circle(g, c, glyphs[i], "small" + i, lit[i], r.Contains(mouse));
            Label(g, names[i], tiny, Ink, new Rectangle(r.X + S(1), c.Bottom + S(3), r.Width - S(2), S(22)), true);
            var a = acts[i];
            var rr = r;
            if (a != null) { Hot(r, a); } else { Hot(r, () => TimerMenu(rr)); }
        }
        y += (S(74) + gap2) * 2 - gap2 + gap;
        return Footer(g, x, y, inner, "JanOS Settings\u2026", () => Settings("general"));
    }

    int Now(string key, int value) { return drag != null && drag.Key == key ? dragValue : value; }

    void SetVolume(int v) { Sound.SetVolume(true, v); if (v > 0 && Sound.Muted(true)) { Sound.SetMuted(true, false); } }

    void FlipWifi(bool to) { wifi.On = to; Refresh(); Flip(() => Wifi.SetOn(to), "Wi-Fi"); }
    void FlipBluetooth(bool to) { bt = to; Refresh(); Flip(() => Bluetooth.SetOn(to), "Bluetooth"); }

    // Windows' dark mode for apps and for Windows itself
    void SetDark(bool on)
    {
        const string key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        Reg.Set(key, "AppsUseLightTheme", on ? 0 : 1, RegistryValueKind.DWord);
        Reg.Set(key, "SystemUsesLightTheme", on ? 0 : 1, RegistryValueKind.DWord);
        ThreadPool.QueueUserWorkItem(_ => Reg.Announce("ImmersiveColorSet"));
        Theme.Load();
        Refresh();
    }

    void Soon(int ms, Action a)
    {
        var t = new System.Windows.Forms.Timer { Interval = ms };
        t.Tick += (s, e) => { t.Stop(); t.Dispose(); try { a(); } catch (Exception ex) { Log.Write("control center: " + ex.Message); } };
        t.Start();
    }

    void TimerMenu(Rectangle r)
    {
        var m = Menus.New();
        foreach (int min in new[] { 1, 3, 5, 10, 15, 30, 60 })
        {
            int k = min;
            Menus.Add(m, k == 60 ? "1 hour" : k + (k == 1 ? " minute" : " minutes"), () => { if (StartTimer != null) { StartTimer(TimeSpan.FromMinutes(k)); } Close(false); });
        }
        asking = true;
        m.Closed += (s, e) => { asking = false; };
        m.Show(this, new Point(r.X, r.Bottom));
    }

    // ---- the views opened from it
    int Head(Graphics g, int x, int y, int inner, string name, string key, bool? on, Action<bool> set)
    {
        int tx = x + S(4);
        if (fromMain)
        {
            var back = new Rectangle(x, y + S(2), S(28), S(28));
            if (back.Contains(mouse)) { using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 30 : 16, Ink))) { g.FillEllipse(b, back); } }
            Glyphs.Chevron(g, new Rectangle(back.X + S(8), back.Y + S(7), S(10), S(14)), Ink, scale * 0.8f, true);
            Hot(back, () => Go("main"));
            tx = back.Right + S(6);
        }
        Label(g, name, big, Ink, new Rectangle(tx, y, inner - (tx - x) - S(60), S(32)), false);
        if (on.HasValue && set != null)
        {
            var sw = new Rectangle(x + inner - S(46), y + S(4), S(42), S(24));
            DrawSwitch(g, sw, key, on.Value);
            bool to = !on.Value;
            Hot(Rectangle.Inflate(sw, S(4), S(4)), () => set(to));
        }
        return y + S(42);
    }

    int Line(Graphics g, int x, int y, int inner)
    {
        using (var p = new Pen(Theme.Dark ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(30, 0, 0, 0))) { g.DrawLine(p, x + S(4), y + S(4), x + inner - S(4), y + S(4)); }
        return y + S(10);
    }

    int Section(Graphics g, int x, int y, int inner, string t)
    {
        Label(g, t, tiny, Dim, new Rectangle(x + S(4), y, inner, S(20)), false);
        return y + S(22);
    }

    // a row with a circle, a name, an optional note and what it does
    int Row(Graphics g, int x, int y, int inner, string key, string glyph, bool lit, Color litColor, string name, string note, string right, Action act)
    {
        var r = new Rectangle(x, y, inner, S(40));
        if (act != null && r.Contains(mouse)) { using (var path = Theme.Round(r, S(8))) using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 26 : 14, Ink))) { g.FillPath(b, path); } }
        var c = new Rectangle(r.X + S(6), r.Y + S(6), S(28), S(28));
        Circle(g, c, glyph, key, lit, false, litColor);
        int rw = right != null ? S(80) : 0;
        if (note == null) { Label(g, name, font, Ink, new Rectangle(c.Right + S(10), r.Y, r.Width - c.Width - S(22) - rw, r.Height), false); }
        else
        {
            Label(g, name, font, Ink, new Rectangle(c.Right + S(10), r.Y + S(2), r.Width - c.Width - S(22) - rw, S(20)), false);
            Label(g, note, tiny, Dim, new Rectangle(c.Right + S(10), r.Y + S(20), r.Width - c.Width - S(22) - rw, S(18)), false);
        }
        if (right != null && right.Length == 1 && right[0] >= '\uE000') { Glyph(g, right, S(12), Dim, new Rectangle(r.Right - S(30), r.Y, S(24), r.Height)); }
        else if (right != null) { Label(g, right, small, Dim, new Rectangle(r.Right - rw - S(6), r.Y, rw, r.Height), false, true); }
        if (act != null) { Hot(r, act); }
        return r.Bottom + S(2);
    }

    int Footer(Graphics g, int x, int y, int inner, string text, Action act)
    {
        var foot = new Rectangle(x, y, inner, S(32));
        if (foot.Contains(mouse)) { using (var path = Theme.Round(foot, S(9))) using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 26 : 14, Ink))) { g.FillPath(b, path); } }
        Label(g, text, font, Ink, new Rectangle(foot.X + S(8), foot.Y, foot.Width - S(16), foot.Height), false);
        Hot(foot, act);
        return foot.Bottom;
    }

    static string Bars(int signal) { return signal >= 75 ? "\uE701" : signal >= 50 ? "\uE874" : signal >= 25 ? "\uE873" : "\uE872"; }

    int WifiView(Graphics g, int x, int y, int inner)
    {
        bool on = wifi != null && wifi.On;
        y = Head(g, x, y, inner, "Wi-Fi", "wifi-head", wifi != null && wifi.Present && !wifi.HardwareOff ? (bool?)on : null, FlipWifi);
        if (wifi == null || scanning && wifi.Networks.Count == 0) { y = Row(g, x, y, inner, "w-wait", "\uE721", false, Theme.Accent, "Looking for networks\u2026", null, null, null); }
        else if (!wifi.Present) { y = Row(g, x, y, inner, "w-none", "\uE701", false, Theme.Accent, "This PC has no Wi-Fi", null, null, null); }
        else if (!on) { y = Row(g, x, y, inner, "w-off", "\uE701", false, Theme.Accent, wifi.HardwareOff ? "Turned off with the PC's Wi-Fi switch" : "Wi-Fi is off", null, null, null); }
        else
        {
            var joined = wifi.Networks.FirstOrDefault(n => n.Connected);
            if (joined != null)
            {
                y = Section(g, x, y, inner, "Known Network");
                y = Row(g, x, y, inner, "w-" + joined.Ssid, Bars(wifi.Signal), true, Theme.Accent, joined.Ssid, wifi.Speed > 0 ? wifi.Speed + " Mbit/s" : null, null, null);
            }
            var others = wifi.Networks.Where(n => !n.Connected).OrderByDescending(n => n.Saved).ThenByDescending(n => n.Signal).Take(7).ToList();
            if (others.Count > 0)
            {
                y = Section(g, x, y + S(4), inner, "Other Networks");
                foreach (var n in others)
                {
                    var net = n;
                    string note = joining == n.Ssid ? "Joining\u2026" : (n.Saved ? "Saved" : null);
                    y = Row(g, x, y, inner, "w-" + n.Ssid, Bars(n.Signal), false, Theme.Accent, n.Ssid, note, Wifi.NeedsPassword(n) ? "\uE72E" : null, () => Join(net));
                }
            }
        }
        y = Line(g, x, y + S(4), inner);
        return Footer(g, x, y, inner, "Wi-Fi Settings\u2026", () => Settings("wifi"));
    }

    void Join(Wifi.Network n)
    {
        if (joining != null) { return; }
        if (n.Enterprise) { Settings("wifi"); return; }
        string key = null;
        if (Wifi.NeedsPassword(n))
        {
            asking = true;
            try { key = AskBox.Run(this, scale, Theme.Accent, "\uE701", "Join \"" + n.Ssid + "\"", "This Wi-Fi network needs a password.", "Join", "Cancel", 2); }
            finally { asking = false; }
            if (key == null) { Activate(); return; }
            Activate();
        }
        joining = n.Ssid;
        Refresh();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string err;
            try { err = Wifi.Join(n, key); } catch (Exception ex) { err = ex.Message; }
            Ui(() =>
            {
                joining = null;
                if (err != null)
                {
                    asking = true;
                    try { AskBox.Run(this, scale, Color.FromArgb(255, 149, 0), "\uE7BA", "Not joined", err, "OK", null, 0); } finally { asking = false; }
                }
                reading = false;
                Read();
            });
        });
    }

    int BluetoothView(Graphics g, int x, int y, int inner)
    {
        bool on = bt == true;
        y = Head(g, x, y, inner, "Bluetooth", "bt-head", bt, FlipBluetooth);
        if (!btKnown) { y = Row(g, x, y, inner, "b-wait", "\uE702", false, Theme.Accent, "\u2026", null, null, null); }
        else if (bt == null) { y = Row(g, x, y, inner, "b-none", "\uE702", false, Theme.Accent, "This PC has no Bluetooth", null, null, null); }
        else if (!on) { y = Row(g, x, y, inner, "b-off", "\uE702", false, Theme.Accent, "Bluetooth is off", null, null, null); }
        else
        {
            y = Section(g, x, y, inner, "Devices");
            if (devices == null) { y = Row(g, x, y, inner, "b-look", "\uE721", false, Theme.Accent, "Looking\u2026", null, null, null); }
            else if (devices.Count == 0) { y = Row(g, x, y, inner, "b-zero", "\uE702", false, Theme.Accent, "No devices yet", "Connect one in Bluetooth Settings", null, () => Settings("bluetooth")); }
            else
            {
                foreach (var d in devices.Take(7))
                {
                    y = Row(g, x, y, inner, "b-" + d.Name, Bluetooth.Glyph(d), d.Connected, Theme.Accent, d.Name, d.Connected ? "Connected" : "Not connected", null, () => Settings("bluetooth"));
                }
            }
        }
        y = Line(g, x, y + S(4), inner);
        return Footer(g, x, y, inner, "Bluetooth Settings\u2026", () => Settings("bluetooth"));
    }

    int FocusView(Graphics g, int x, int y, int inner)
    {
        y = Head(g, x, y, inner, "Focus", null, null, null);
        string now = Prefs.Get("focus_mode", "Do Not Disturb");
        bool on = Notify.FocusOn;
        for (int i = 0; i < FocusModes.Length; i++)
        {
            string m = FocusModes[i];
            bool thisOn = on && now == m;
            DateTime until = Notify.FocusUntil();
            y = Row(g, x, y, inner, "f-" + i, FocusGlyphs[i], thisOn, FocusTiles[i], m, thisOn ? (until == DateTime.MaxValue ? "On" : "Until " + until.ToString("t", CultureInfo.CurrentCulture)) : null, null, () =>
            {
                if (thisOn) { Notify.EndFocus(); } else { Prefs.Set("focus_mode", m); Notify.StartFocus(null); }
                Refresh();
            });
        }
        y = Line(g, x, y + S(4), inner);
        return Footer(g, x, y, inner, "Focus Settings\u2026", () => Settings("focus"));
    }

    int DisplayView(Graphics g, int x, int y, int inner)
    {
        y = Head(g, x, y, inner, "Display", null, null, null);
        if (bright >= 0)
        {
            var r = new Rectangle(x - S(10), y - S(30), inner + S(20), S(64));
            Bar(g, r, "", "bright", Now("bright", bright), "\uE706", v => { bright = v; Screens.SetBrightnessSoon(v); }, null);
            y += S(42);
        }
        bool dark = Theme.Dark, night = Screens.NightShiftNow();
        y = Row(g, x, y, inner, "d-dark", "\uE793", dark, Theme.Accent, "Dark Mode", null, null, () => SetDark(!Theme.Dark));
        y = Row(g, x, y, inner, "d-night", "\uE706", night, Color.FromArgb(255, 149, 0), "Night Shift", Prefs.Get("nightshift", "off") == "schedule" ? "From 10 PM to 7 AM" : null, null, () =>
        {
            Prefs.Set("nightshift", night ? "off" : "on");
            Screens.Follow(false);
            Refresh();
        });
        y = Line(g, x, y + S(4), inner);
        return Footer(g, x, y, inner, "Displays Settings\u2026", () => Settings("displays"));
    }

    int SoundView(Graphics g, int x, int y, int inner)
    {
        y = Head(g, x, y, inner, "Sound", null, null, null);
        int vol = Sound.Volume(true);
        if (vol >= 0)
        {
            bool muted = Sound.Muted(true);
            var r = new Rectangle(x - S(10), y - S(30), inner + S(20), S(64));
            Bar(g, r, "", "vol", Now("vol", muted ? 0 : vol), muted ? "\uE74F" : "\uE767", SetVolume, () => { Sound.SetMuted(true, !Sound.Muted(true)); Refresh(); });
            y += S(42);
        }
        y = Section(g, x, y, inner, "Output");
        if (outputs == null) { y = Row(g, x, y, inner, "s-wait", "\uE767", false, Theme.Accent, "Looking\u2026", null, null, null); }
        else
        {
            foreach (var d in outputs.Take(6))
            {
                var dev = d;
                y = Row(g, x, y, inner, "s-" + d.Id, "\uE767", d.Default, Theme.Accent, d.Name, null, null, () =>
                {
                    Later(() => Sound.SetDefault(dev.Id), ok => { ReadFor("sound"); });
                });
            }
        }
        y = Line(g, x, y + S(4), inner);
        return Footer(g, x, y, inner, "Sound Settings\u2026", () => Settings("sound"));
    }

    int BatteryView(Graphics g, int x, int y, int inner)
    {
        var ps = SystemInformation.PowerStatus;
        int pct = (int)Math.Round(ps.BatteryLifePercent * 100);
        bool plugged = ps.PowerLineStatus == PowerLineStatus.Online;
        Label(g, "Battery", big, Ink, new Rectangle(x + S(4), y, inner - S(80), S(32)), false);
        if (Power.HasBattery) { Label(g, pct + "%", big, Dim, new Rectangle(x + inner - S(84), y, S(80), S(32)), false, true); }
        y += S(36);
        string left = Power.TimeLeft();
        Label(g, "Power Source: " + (plugged ? "Power Adapter" : "Battery") + (!plugged && left != null ? ", " + left + " left" : ""), small, Dim, new Rectangle(x + S(4), y, inner, S(20)), false);
        y += S(26);
        bool low = Power.Mode() == Power.Efficiency;
        y = Row(g, x, y, inner, "bat-low", "\uE83F", low, Color.FromArgb(255, 204, 0), "Low Power", null, null, () => { Power.SetMode(low ? Power.Balanced : Power.Efficiency); Refresh(); });
        y = Line(g, x, y + S(2), inner);
        y = Section(g, x, y, inner, "Using Significant Energy");
        if (energy == null) { y = Row(g, x, y, inner, "e-wait", "\uE9D9", false, Theme.Accent, "Measuring\u2026", null, null, null); }
        else if (energy.Count == 0) { Label(g, "No Apps Using Significant Energy", small, Dim, new Rectangle(x + S(4), y, inner, S(26)), false); y += S(30); }
        else
        {
            foreach (var e in energy) { y = Row(g, x, y, inner, "e-" + e.Key, "\uE9D9", false, Theme.Accent, e.Key, null, Math.Round(e.Value) + "%", null); }
        }
        y = Line(g, x, y + S(4), inner);
        return Footer(g, x, y, inner, "Battery Settings\u2026", () => Settings("battery"));
    }

    // ---- pieces
    // a round switch with its name: the circle turns it on or off, the name opens its view
    void Switch(Graphics g, Rectangle r, string key, string glyph, string name, string sub, bool on, Action flip, Action open)
    {
        var c = new Rectangle(r.X, r.Y + (r.Height - S(34)) / 2, S(34), S(34));
        Circle(g, c, glyph, key, on, flip != null && Rectangle.Inflate(c, S(4), S(4)).Contains(mouse));
        Label(g, name, bold, Ink, new Rectangle(c.Right + S(9), r.Y + S(3), r.Right - c.Right - S(9), S(20)), false);
        Label(g, sub, small, Dim, new Rectangle(c.Right + S(9), r.Y + S(22), r.Right - c.Right - S(9), S(18)), false);
        if (flip != null) { Hot(Rectangle.Inflate(c, S(4), S(4)), flip); }
        Hot(new Rectangle(c.Right + S(4), r.Y, r.Right - c.Right - S(4), r.Height), open);
    }

    void Circle(Graphics g, Rectangle c, string glyph, string key, bool on, bool hot, Color? litColor = null)
    {
        double v = anims.To(key, on ? 1 : 0, 160);
        Color fill = Motion.Blend(Off, litColor ?? Theme.Accent, v);
        if (hot) { fill = Glyphs.Lighter(fill, 0.08f); }
        using (var b = new SolidBrush(fill)) { g.FillEllipse(b, c); }
        Glyph(g, glyph, (int)(c.Height * 0.44), Motion.Blend(Ink, Color.White, v), c);
    }

    void Glyph(Graphics g, string glyph, int px, Color color, Rectangle r)
    {
        bool emoji = glyph.Length == 2 && char.IsSurrogate(glyph[0]);
        using (var f = emoji ? new Font("Segoe UI Emoji", px * 0.8f, GraphicsUnit.Pixel) : new Font(Glyphs.IconFont, px, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(color))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.DrawString(glyph, f, b, new RectangleF(r.X, r.Y + S(1), r.Width, r.Height), fmt);
        }
    }

    void DrawSwitch(Graphics g, Rectangle r, string key, bool on)
    {
        double v = anims.To(key, on ? 1 : 0, 170);
        using (var path = Theme.Round(r, r.Height / 2f))
        using (var b = new SolidBrush(Motion.Blend(Off, Theme.Accent, v))) { g.FillPath(b, path); }
        int k = r.Height - S(4);
        float kx = Motion.Lerp(r.X + S(2), r.Right - k - S(2), v);
        using (var sb = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) { g.FillEllipse(sb, kx, r.Y + S(3), k, k); }
        g.FillEllipse(Brushes.White, kx, r.Y + S(2), k, k);
    }

    // a titled slider; the icon at its left may do something (mute)
    void Bar(Graphics g, Rectangle r, string name, string key, int value, string glyph, Action<int> live, Action iconClick)
    {
        if (name.Length > 0) { Label(g, name, bold, Ink, new Rectangle(r.X + S(14), r.Y + S(6), r.Width - S(28), S(22)), false); }
        var icon = new Rectangle(r.X + S(10), r.Y + S(30), S(26), S(26));
        Glyph(g, glyph, S(14), Dim, icon);
        if (iconClick != null) { Hot(icon, iconClick); }
        var track = new Rectangle(icon.Right + S(8), icon.Y, r.Right - icon.Right - S(22), S(26));
        // the knob glides to a value set from elsewhere, and follows the mouse at once while dragged
        float shown = drag != null && drag.Key == key ? value : anims.To("bar-" + key, value, 180);
        float frac = Math.Max(0, Math.Min(1, shown / 100f));
        float cy = track.Y + track.Height / 2f;
        using (var path = Theme.Round(new RectangleF(track.X, cy - S(4), track.Width, S(8)), S(4))) using (var b = new SolidBrush(Off)) { g.FillPath(b, path); }
        float kx = track.X + S(9) + (track.Width - S(18)) * frac;
        using (var path = Theme.Round(new RectangleF(track.X, cy - S(4), Math.Max(S(8), kx - track.X), S(8)), S(4))) using (var b = new SolidBrush(Theme.Accent)) { g.FillPath(b, path); }
        var knob = new RectangleF(kx - S(9), cy - S(9), S(18), S(18));
        using (var sb = new SolidBrush(Color.FromArgb(60, 0, 0, 0))) { g.FillEllipse(sb, knob.X, knob.Y + S(1), knob.Width, knob.Height); }
        g.FillEllipse(Brushes.White, knob);
        slides.Add(new Slide { Key = key, Track = track, Live = live });
    }

    void Label(Graphics g, string t, Font f, Color c, Rectangle r, bool center, bool right = false)
    {
        using (var b = new SolidBrush(c))
        using (var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center, Alignment = center ? StringAlignment.Center : (right ? StringAlignment.Far : StringAlignment.Near) })
        {
            g.DrawString(t ?? "", f, b, r, fmt);
        }
    }

    int ValueAt(Slide s, int px) { return Math.Max(0, Math.Min(100, (int)Math.Round((px - s.Track.X - S(9)) * 100.0 / Math.Max(1, s.Track.Width - S(18))))); }

    void Live(bool force)
    {
        if (drag == null || (!force && (DateTime.Now - dragLast).TotalMilliseconds < 40)) { return; }
        dragLast = DateTime.Now;
        try { drag.Live(dragValue); } catch (Exception ex) { Log.Write("control center slider: " + ex.Message); }
    }

    // ---- input
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || swap.Moving) { return; }
        foreach (var s in slides)
        {
            if (Rectangle.Inflate(s.Track, S(4), S(6)).Contains(e.Location))
            {
                drag = s;
                dragValue = ValueAt(s, e.X);
                Capture = true;
                Live(true);
                Refresh();
                return;
            }
        }
        pressed = new Rectangle(e.Location, new Size(1, 1));
        Refresh();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse = e.Location;
        if (drag != null) { dragValue = ValueAt(drag, e.X); Live(false); Refresh(); return; }
        int h = -1;
        for (int i = 0; i < hits.Count; i++) { if (hits[i].Key.Contains(e.Location)) { h = i; break; } }
        if (h != hover) { hover = h; Cursor = h >= 0 || slides.Any(s => s.Track.Contains(e.Location)) ? Cursors.Hand : Cursors.Default; if (!swap.Moving && !show.Moving) { Refresh(); } }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = new Point(-1, -1); hover = -1; pressed = Rectangle.Empty; if (Visible && !closing && !swap.Moving) { Refresh(); } }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        pressed = Rectangle.Empty;
        if (drag != null) { Live(true); drag = null; Capture = false; Refresh(); return; }
        if (e.Button != MouseButtons.Left || swap.Moving) { return; }
        foreach (var hit in hits.ToList())
        {
            if (hit.Key.Contains(e.Location))
            {
                try { hit.Value(); } catch (Exception ex) { Log.Write("control center: " + ex.Message); }
                if (Visible && !closing && !swap.Moving) { Refresh(); }
                return;
            }
        }
        Refresh();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) { if (view != "main" && fromMain) { Go("main"); } else { Close(true); } }
    }
}

// One on every screen. The main screen's looks after everything they share (keys, the timer, the app in front, Search,
// Control Center); the others show the same and pass clicks on to it.
class MenuBar : Form
{
    static readonly List<MenuBar> bars = new List<MenuBar>();
    readonly MenuBar first;     // the main screen's bar (null: this is it)
    Rectangle screen;
    MenuBar Boss { get { return first ?? this; } }
    public static List<MenuBar> All { get { return bars.ToList(); } }
    public static MenuBar On(Rectangle screen) { return bars.FirstOrDefault(b => b.screen == screen); }
    // where it goes (a preview's is lower, so the real one stays in sight)
    public Rectangle Place { get { return new Rectangle(screen.Left, preview && !Displays.Pretending ? screen.Top + screen.Height / 4 : screen.Top, screen.Width, barHeight); } }
    readonly System.Windows.Forms.Timer coveredSoon = new System.Windows.Forms.Timer { Interval = 250 };
    readonly bool preview;
    readonly float scale;
    public float UiScale { get { return scale; } }
    readonly int barHeight;
    readonly Font font = new Font("Segoe UI", 9.75f);
    readonly Font bold = new Font("Segoe UI Semibold", 9.75f);
    readonly System.Windows.Forms.Timer minute = new System.Windows.Forms.Timer();
    readonly Native.WinEventProc foregroundProc;
    readonly IntPtr foregroundHook;
    readonly uint taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    ContextMenuStrip logoMenu;
    AppBar appBar;
    string appName = "Desktop";
    IntPtr appWindow = IntPtr.Zero;
    Rectangle soundRect, logoRect, appRect, batteryRect, clockRect, openRect, searchRect, mediaRect, timerRect, netRect, controlRect;
    readonly List<KeyValuePair<string, Rectangle>> menuRects = new List<KeyValuePair<string, Rectangle>>();
    static readonly string[] AppMenuTitles = { "File", "Edit", "View", "Window", "Help" };
    Bitmap back;            // the wallpaper strip behind the bar (null: a solid bar)
    Color ink, paper;       // text on the bar, and the color of the J in the badge
    public DockBar DockWindow;
    readonly SearchBox search;
    readonly ControlCenter control;
    readonly NotificationCenter notices;
    readonly System.Windows.Forms.Timer second = new System.Windows.Forms.Timer { Interval = 1000 };
    DateTime timerEnd;
    TimeSpan timerLeft, timerLength;
    bool timerOn, timerPaused, hotkey;
    public Rectangle SearchBounds { get { return search.Visible ? search.Bounds : Rectangle.Empty; } }
    public IntPtr SearchHandle { get { return search.Handle; } }
    public Rectangle LogoMenuBounds { get { return logoMenu != null && logoMenu.Visible ? logoMenu.Bounds : Rectangle.Empty; } }

    int S(float v) { return (int)Math.Round(v * scale); }

    public MenuBar(bool preview, float scale)
    {
        this.preview = preview;
        this.scale = scale;
        barHeight = S(28);
        SetUp(Displays.Main);
        // what changes here (the time, the app in front, a timer, the network) changes on the other screens' bars too
        Invalidated += (o, e) => { foreach (var b in bars) { if (b != this) { b.Invalidate(); } } };
        coveredSoon.Tick += (o, e) => { coveredSoon.Stop(); HideCovered(); };
        minute.Tick += (o, e) => { NextMinute(); if (!preview) { Screens.Follow(false); Notify.Follow(); } Invalidate(); };
        NextMinute();
        minute.Start();
        foregroundProc = OnForeground;
        foregroundHook = Native.SetWinEventHook(3, 3, IntPtr.Zero, foregroundProc, 0, 0, 0);
        SystemEvents.UserPreferenceChanged += OnPreferences;
        SystemEvents.DisplaySettingsChanged += OnDisplay;
        SystemEvents.PowerModeChanged += OnPower;
        OnForeground(IntPtr.Zero, 3, Native.GetForegroundWindow(), 0, 0, 0, 0);
        search = new SearchBox(scale);
        search.StartTimer = StartTimer;
        search.OpenSettings = page => SettingsWindow.Show(page, scale);
        control = new ControlCenter(scale);
        control.OpenSettings = page => SettingsWindow.Show(page, scale);
        control.StartTimer = StartTimer;
        notices = new NotificationCenter(scale);
        notices.OpenSettings = page => SettingsWindow.Show(page, scale);
        NoticeBoard.Test = preview;
        NoticeBoard.Watch();
        if (!preview) { Checks.Start(); Banner.Start(this, scale, page => SettingsWindow.Show(page, scale)); }
        Badges.ReadJanOS();
        Action numbers = () => { try { BeginInvoke(new Action(() => { Invalidate(); if (DockWindow != null) { DockWindow.Render(); } })); } catch (Exception) { } };
        NoticeBoard.Changed += numbers;
        Badges.Changed += numbers;
        second.Tick += (o, e) => TimerTick();
        NowPlaying.Changed += () => { try { BeginInvoke(new Action(Invalidate)); } catch (Exception) { } };
        Net.Changed += () => { try { BeginInvoke(new Action(Invalidate)); } catch (Exception) { } };
        Prefs.Changed += OnPrefs;
    }

    MenuBar(MenuBar first, Rectangle screen)
    {
        this.first = first;
        preview = first.preview;
        scale = first.scale;
        barHeight = first.barHeight;
        search = first.search;
        control = first.control;
        notices = first.notices;
        SetUp(screen);
    }

    void SetUp(Rectangle on)
    {
        bars.Add(this);
        screen = on;
        Text = "JanOS Menu Bar";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        Put();
        LoadBack();
        BuildLogoMenu();
    }

    void Put()
    {
        if (appBar != null) { appBar.Screen = screen; appBar.Place(); Bounds = appBar.Rect; return; }
        var p = Place;
        Bounds = new Rectangle(Program.Hidden ? -32000 : p.X, p.Y, p.Width, p.Height);
    }

    // a bar on every other screen, unless turned off (Settings > Displays)
    void OtherScreens()
    {
        var want = Prefs.Get("menubar_all", "1") == "0" || (preview && !Displays.Pretending) ? new List<Rectangle>() : Displays.All.Where(r => r != screen).ToList();
        foreach (var b in All) { if (b != this && !want.Contains(b.screen)) { b.Close(); b.Dispose(); } }
        foreach (var r in want) { var b = On(r); if (b == null) { new MenuBar(this, r).Show(); } else { b.Put(); b.LoadBack(); b.Invalidate(); } }
    }

    // the other bars show what the main one knows
    void Copy()
    {
        if (first == null) { return; }
        appName = first.appName;
        appWindow = first.appWindow;
        timerOn = first.timerOn;
        timerPaused = first.timerPaused;
        timerLeft = first.timerLeft;
    }

    // several screens: only the bar, Dock and corners of a screen filled by an app go away
    void HideCovered()
    {
        if (preview || !Displays.Several) { return; }
        foreach (var b in All) { b.Visible = !Displays.Covered(b.screen); }
        if (DockWindow != null) { DockWindow.Visible = !Displays.Covered(DockWindow.Home); }
        HotCorner.HideCovered();
    }

    // the see-through look: the wallpaper's strip, with white or dark text, whichever reads better on it
    void LoadBack()
    {
        if (back != null) { back.Dispose(); back = null; }
        if (first == null) { Wallpaper.Forget(); }
        ink = Theme.BarText;
        paper = Theme.Bar;
        if (Prefs.Get("menubar", "clear").Equals("solid", StringComparison.OrdinalIgnoreCase)) { return; }
        var b = Wallpaper.Strip(screen, barHeight);
        bool light = Wallpaper.IsLight(b);
        using (var g = Graphics.FromImage(b))
        using (var veil = new SolidBrush(light ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(34, 0, 0, 0)))
        {
            g.FillRectangle(veil, 0, 0, b.Width, b.Height);
        }
        back = b;
        ink = light ? Color.FromArgb(18, 18, 20) : Color.White;
        paper = light ? Color.White : Color.FromArgb(24, 24, 26);
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000 | 0x8; return cp; }   // tool window, no activation, topmost
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!preview) { appBar = new AppBar(this, 1, barHeight, screen); Bounds = appBar.Rect; }
        if (first != null) { return; }
        if (!preview) { SearchKey(); HotCorner.Set(); Locker.Start(this, scale); }
        BeginInvoke(new Action(OtherScreens));
        if (!preview || Program.KeysTest)
        {
            WinKey.Apps = () => AppsGrid.Toggle(scale);
            WinKey.Overview = () => OverviewWindow.Toggle(scale);
            WinKey.Files = () => FilesWindow.Bring(scale);
            WinKey.Start(this);
        }
        if (!preview || Program.DeskTest) { Desk.Start(this, scale); }
        Prefs.Watch(this);
        NowPlaying.Start();
        Net.Start();
    }

    // Alt+Space opens Search or Ask (Alt is the Mac's Command key with janos keys mac)
    void SearchKey()
    {
        if (hotkey) { Native.UnregisterHotKey(Handle, 1); hotkey = false; }
        if (Prefs.Get("search_key", "alt+space").Equals("off", StringComparison.OrdinalIgnoreCase)) { return; }
        hotkey = Native.RegisterHotKey(Handle, 1, 0x1 | 0x4000, 0x20);
        if (!hotkey) { Log.Write("Alt+Space is used by another app (PowerToys Run?): Search or Ask opens from the magnifier in the menu bar"); }
    }

    void OnPrefs()
    {
        Theme.Load();
        LoadBack();
        Invalidate();
        OtherScreens();
        if (DockWindow != null) { DockWindow.Reload(); }
        if (!preview) { SearchKey(); Screens.Follow(false); Notify.Follow(); WinKey.Choices(); HotCorner.Set(); Locker.Choices(); }
        WindowButtons.Choices();
        Desk.Choices();
    }

    // Control Center opens under the switches icon, its right edge lined up with the icon's
    public void ToggleControl() { ToggleControl("main", controlRect); }
    public void OpenControl(string view) { ToggleControl(view, view == "wifi" ? netRect : view == "battery" ? batteryRect : controlRect); }

    // Wi-Fi and the battery open their own view of it, under their icon
    public void ToggleControl(string view, Rectangle under)
    {
        if (control.Visible && control.View == view) { control.Close(true); return; }
        if (control.Visible) { control.Close(false); }
        else if (control.JustHidden) { return; }
        control.Open(view, new Point((Displays.Pretending ? screen.Left : Left) + under.Right + S(6), (Displays.Pretending ? Place.Bottom : Bottom) + S(6)));
    }

    // Notification Center: from the clock, at the right of the screen
    public void ToggleNotices()
    {
        if (notices.Visible) { notices.Close(true); return; }
        if (notices.JustHidden) { return; }
        if (control.Visible) { control.Close(false); }
        notices.Open(screen);
        Invalidate();
    }

    public void ToggleSearch() { if (search.Visible) { search.Hide(); } else { search.Open(""); } }
    public void OpenSearch(string text)
    {
        int m = 0;
        if (text.Length >= 2 && text[0] == '@' && char.IsDigit(text[1])) { m = Math.Min(3, text[1] - '0'); text = text.Substring(2).TrimStart(); }
        search.Open(text, m);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (appBar != null) { appBar.Remove(); }
        bars.Remove(this);
        if (first != null) { if (back != null) { back.Dispose(); back = null; } logoMenu.Dispose(); base.OnFormClosed(e); return; }
        if (hotkey) { Native.UnregisterHotKey(Handle, 1); }
        Prefs.Changed -= OnPrefs;
        if (foregroundHook != IntPtr.Zero) { Native.UnhookWinEvent(foregroundHook); }
        SystemEvents.UserPreferenceChanged -= OnPreferences;
        SystemEvents.DisplaySettingsChanged -= OnDisplay;
        SystemEvents.PowerModeChanged -= OnPower;
        base.OnFormClosed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (appBar != null && appBar.Handle(ref m, () => Bounds = appBar.Rect, FullScreen)) { return; }
        if (m.Msg == 0x312 && m.WParam.ToInt32() == 1) { ToggleSearch(); return; }   // WM_HOTKEY
        if (m.Msg == (int)taskbarCreated && !preview)
        {
            // Explorer started again: it forgot the strips of screen, and shows its taskbar again
            appBar.Register(); Bounds = appBar.Rect;
            if (first == null)
            {
                Log.Write("Explorer restarted: screen space and hidden taskbar set again");
                if (DockWindow != null) { DockWindow.Reserve(); }
                Program.ShowTaskbar(false);
            }
        }
        base.WndProc(ref m);
    }

    void FullScreen(bool full)
    {
        if (Displays.Several || first != null) { Boss.coveredSoon.Stop(); Boss.coveredSoon.Start(); return; }
        if (full && (AppsGrid.IsOpen || OverviewWindow.IsOpen)) { return; }     // JanOS's own full-screen windows keep the Dock
        HotCorner.FullScreen(full);
        if (full) { Hide(); if (DockWindow != null) { DockWindow.Hide(); } }
        else { Show(); if (DockWindow != null) { DockWindow.Show(); } }
    }

    void NextMinute()
    {
        var now = DateTime.Now;
        minute.Interval = Math.Max(1000, (60 - now.Second) * 1000 - now.Millisecond + 40);
    }

    void OnPreferences(object s, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.Locale) { Program.LocaleChanged(); return; }
        if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color && e.Category != UserPreferenceCategory.VisualStyle && e.Category != UserPreferenceCategory.Desktop) { return; }
        Theme.Load();
        LoadBack();
        Invalidate();
        OtherScreens();
        if (DockWindow != null) { DockWindow.Render(); }
        WindowButtons.LookAtAll();
    }

    void OnDisplay(object s, EventArgs e) { ScreensChanged(); }
    public void ScreensChanged()
    {
        // the main screen may be another one now: its other bar goes first, so no screen has two
        foreach (var b in All) { if (b != this && b.screen == Displays.Main) { b.Close(); b.Dispose(); } }
        screen = Displays.Main;
        if (!preview && !Visible && !Displays.Covered(screen)) { Show(); if (DockWindow != null) { DockWindow.Show(); } }
        Put();
        LoadBack();
        OtherScreens();
        if (!preview) { Program.KeepTaskbarHidden(); }     // a screen plugged in brings its own taskbar
        if (DockWindow != null) { DockWindow.ScreensChanged(); }
        if (!preview) { HotCorner.Set(); }
        if (!preview) { Screens.Follow(true); }   // Windows resets the screens' colors when they change
        Invalidate();
    }

    void OnPower(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) { NextMinute(); if (!preview) { Screens.Follow(true); Notify.Follow(); } } Invalidate(); }

    void OnForeground(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        try
        {
            if (hwnd == IntPtr.Zero) { return; }
            bool isApp;
            string name = Apps.NameOfWindow(hwnd, out isApp);
            if (name == null) { return; }
            appWindow = isApp ? hwnd : IntPtr.Zero;
            if (name != appName) { appName = name; Invalidate(); }
            if (DockWindow != null) { DockWindow.SoonRefresh(); }
            if (Displays.Several) { coveredSoon.Stop(); coveredSoon.Start(); }
            if (!preview) { WinSettings.Front(hwnd, this, scale); }
        }
        catch (Exception ex) { Log.Write("front window: " + ex.Message); }
    }

    void BuildLogoMenu()
    {
        logoMenu = Menus.New();
        Menus.Add(logoMenu, "About This PC", () => SettingsWindow.Show("about", scale));
        Menus.Line(logoMenu);
        Menus.Add(logoMenu, "JanOS Settings\u2026", () => SettingsWindow.Show("general", scale));
        if (!WinSettings.On) { Menus.Add(logoMenu, "Windows Settings\u2026", () => Apps.Open("ms-settings:")); }
        Menus.Add(logoMenu, "App Store\u2026", () => Apps.Open("ms-windows-store:"));
        Menus.Add(logoMenu, "JanOS Update\u2026", () => Program.RunJanOS("update"));
        Menus.Line(logoMenu);
        Menus.Add(logoMenu, "Force Quit\u2026", () => Apps.Open("taskmgr.exe"), "Ctrl+Shift+Esc");
        Menus.Line(logoMenu);
        Menus.Add(logoMenu, "Sleep", () => Application.SetSuspendState(PowerState.Suspend, false, false));
        Menus.Add(logoMenu, "Restart\u2026", () => { if (Ask("Restart this PC now?")) { Apps.Open("shutdown.exe", "/r /t 0"); } });
        Menus.Add(logoMenu, "Shut Down\u2026", () => { if (Ask("Shut down this PC now?")) { Apps.Open("shutdown.exe", "/s /hybrid /t 0"); } });
        Menus.Line(logoMenu);
        var lockItem = Menus.Add(logoMenu, "Lock Screen", Locker.Now, "Win+L") as ToolStripMenuItem;
        logoMenu.Opening += (s, e) => { if (lockItem != null) { lockItem.ShortcutKeyDisplayString = Locker.Ready ? "" : "Win+L"; } };
        Menus.Add(logoMenu, "Log Out " + Environment.UserName + "\u2026", () => { if (Ask("Log out now? Apps that are open will close.")) { Native.ExitWindowsEx(0, 0); } });
        Menus.Line(logoMenu);
        Menus.Add(logoMenu, "Restart JanOS Desktop", Program.RestartSelf);
        Menus.Add(logoMenu, "Quit JanOS Desktop (back to the Windows taskbar)", Application.Exit);
        logoMenu.Closed += (s, e) => { openRect = Rectangle.Empty; Invalidate(); };
    }

    ContextMenuStrip AppMenu()
    {
        var m = Menus.New();
        IntPtr w = appWindow;
        string name = appName;
        if (w != IntPtr.Zero)
        {
            Menus.Add(m, "Hide " + name, () => Apps.Minimize(w));
            Menus.Add(m, "Quit " + name, () => Native.PostMessage(w, 0x10, IntPtr.Zero, IntPtr.Zero));
            Menus.Line(m);
        }
        Menus.Add(m, "Show Desktop", Program.ToggleDesktop);
        Menus.Add(m, "Overview", () => OverviewWindow.Toggle(scale), "Win+Tab");
        Menus.Add(m, "Apps", () => AppsGrid.Toggle(scale), "Win");
        m.Closed += (s, e) => { openRect = Rectangle.Empty; Invalidate(); BeginInvoke(new Action(m.Dispose)); };
        return m;
    }

    // File, Edit, View, Window, Help: the usual keys, sent to the app in front (most Windows apps know them)
    ContextMenuStrip TitleMenu(string title)
    {
        const byte ctrl = 0x11, shift = 0x10, win = 0x5B;
        var m = Menus.New();
        IntPtr w = appWindow;
        string name = appName;
        if (title == "File")
        {
            Menus.Add(m, "New", () => Send(w, ctrl, 0x4E), "Ctrl+N");
            Menus.Add(m, "New Tab", () => Send(w, ctrl, 0x54), "Ctrl+T");
            Menus.Add(m, "Open\u2026", () => Send(w, ctrl, 0x4F), "Ctrl+O");
            Menus.Line(m);
            Menus.Add(m, "Save", () => Send(w, ctrl, 0x53), "Ctrl+S");
            Menus.Add(m, "Save As\u2026", () => Send(w, ctrl, shift, 0x53), "Ctrl+Shift+S");
            Menus.Add(m, "Print\u2026", () => Send(w, ctrl, 0x50), "Ctrl+P");
            Menus.Line(m);
            Menus.Add(m, "Close Tab", () => Send(w, ctrl, 0x57), "Ctrl+W");
            Menus.Add(m, "Close Window", () => Native.PostMessage(w, 0x10, IntPtr.Zero, IntPtr.Zero), "Alt+F4");
        }
        else if (title == "Edit")
        {
            Menus.Add(m, "Undo", () => Send(w, ctrl, 0x5A), "Ctrl+Z");
            Menus.Add(m, "Redo", () => Send(w, ctrl, 0x59), "Ctrl+Y");
            Menus.Line(m);
            Menus.Add(m, "Cut", () => Send(w, ctrl, 0x58), "Ctrl+X");
            Menus.Add(m, "Copy", () => Send(w, ctrl, 0x43), "Ctrl+C");
            Menus.Add(m, "Paste", () => Send(w, ctrl, 0x56), "Ctrl+V");
            Menus.Add(m, "Select All", () => Send(w, ctrl, 0x41), "Ctrl+A");
            Menus.Line(m);
            Menus.Add(m, "Find\u2026", () => Send(w, ctrl, 0x46), "Ctrl+F");
            Menus.Add(m, "Clipboard History", () => Send(w, win, 0x56), "Win+V");
            Menus.Add(m, "Emoji & Symbols", () => Send(w, win, 0xBE), "Win+.");
        }
        else if (title == "View")
        {
            Menus.Add(m, "Zoom In", () => Send(w, ctrl, 0xBB), "Ctrl+=");
            Menus.Add(m, "Zoom Out", () => Send(w, ctrl, 0xBD), "Ctrl+-");
            Menus.Add(m, "Actual Size", () => Send(w, ctrl, 0x30), "Ctrl+0");
            Menus.Line(m);
            Menus.Add(m, "Reload", () => Send(w, 0x74), "F5");
            Menus.Add(m, "Enter Full Screen", () => Send(w, 0x7A), "F11");
        }
        else if (title == "Window")
        {
            Menus.Add(m, "Minimize", () => Apps.Minimize(w), "Win+Down");
            Menus.Add(m, "Zoom", () => Native.ShowWindow(w, Native.IsZoomed(w) ? 9 : 3), "Win+Up");
            Menus.Line(m);
            Menus.Add(m, "Move to Left of Screen", () => Send(w, win, 0x25), "Win+Left");
            Menus.Add(m, "Move to Right of Screen", () => Send(w, win, 0x27), "Win+Right");
            Menus.Add(m, "Snap Layouts", () => Send(w, win, 0x5A), "Win+Z");
            Menus.Line(m);
            Menus.Add(m, "Show All Windows", () => OverviewWindow.Toggle(scale), "Win+Tab");
            Menus.Add(m, "Show Desktop", Program.ToggleDesktop, "Win+D");
        }
        else
        {
            Menus.Add(m, name + " Help (on the web)", () => Apps.Open("https://www.bing.com/search?q=" + Uri.EscapeDataString(name + " help")));
            Menus.Add(m, "Windows Get Help", () => Apps.Open("ms-contact-support:"));
            Menus.Line(m);
            Menus.Add(m, "JanOS Help", () => Apps.Open("https://github.com/janarmel23-gif/JanOS#readme"));
        }
        if (w == IntPtr.Zero) { foreach (ToolStripItem i in m.Items) { if (title != "Help" && !(title == "Window" && i.Text.StartsWith("Show"))) { i.Enabled = false; } } }
        m.Closed += (s, e) => { openRect = Rectangle.Empty; Invalidate(); BeginInvoke(new Action(m.Dispose)); };
        return m;
    }

    // brings the app to the front, then presses the keys (after the menu has closed)
    void Send(IntPtr w, params byte[] keys)
    {
        if (w == IntPtr.Zero) { return; }
        Apps.Bring(w);
        var t = new System.Windows.Forms.Timer { Interval = 90 };
        t.Tick += (s, e) =>
        {
            t.Stop();
            t.Dispose();
            if (Native.GetForegroundWindow() == w) { Apps.Keys(keys); } else { Log.Write("app menu: the app did not come to the front"); }
        };
        t.Start();
    }

    bool Ask(string question)
    {
        Native.SetForegroundWindow(Handle);
        return MessageBox.Show(question, "JanOS", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    public void OpenLogoMenu() { ShowMenu(logoMenu, logoRect); }

    void ShowMenu(ContextMenuStrip m, Rectangle under)
    {
        openRect = under;
        Invalidate();
        ToolStripDropDownClosedEventHandler done = null;
        done = (s, e) => { m.Closed -= done; openRect = Rectangle.Empty; Invalidate(); };
        m.Closed += done;
        Native.SetForegroundWindow(Handle);   // so a click anywhere else closes the menu
        m.Show(this, new Point(under.Left, barHeight));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) { return; }
        Copy();
        if (logoRect.Contains(e.Location)) { ShowMenu(logoMenu, logoRect); }
        else if (appRect.Contains(e.Location)) { ShowMenu(AppMenu(), appRect); }
        else if (clockRect.Contains(e.Location)) { ToggleNotices(); }
        else if (batteryRect.Contains(e.Location)) { ToggleControl("battery", batteryRect); }
        else if (searchRect.Contains(e.Location)) { ToggleSearch(); }
        else if (soundRect.Contains(e.Location)) { ToggleControl("sound", soundRect); }
        else if (mediaRect.Contains(e.Location)) { ShowMenu(MediaMenu(), mediaRect); }
        else if (timerRect.Contains(e.Location)) { ShowMenu(Boss.TimerMenu(), timerRect); }
        else if (netRect.Contains(e.Location)) { ToggleControl("wifi", netRect); }
        else if (controlRect.Contains(e.Location)) { ToggleControl(); }
        else
        {
            foreach (var t in menuRects) { if (t.Value.Contains(e.Location)) { ShowMenu(TitleMenu(t.Key), t.Value); break; } }
        }
    }

    // ---- live items: a timer (from Search or Ask: "timer 5") and Now Playing
    public void StartTimer(TimeSpan t)
    {
        timerLength = t;
        timerLeft = t;
        timerEnd = DateTime.Now + t;
        timerOn = true;
        timerPaused = false;
        second.Start();
        Invalidate();
    }

    void TimerTick()
    {
        if (!timerOn || timerPaused) { return; }
        timerLeft = timerEnd - DateTime.Now;
        if (timerLeft.TotalMilliseconds <= 0)
        {
            timerOn = false;
            second.Stop();
            System.Media.SystemSounds.Exclamation.Play();
            string said = Program.Duration(timerLength) + " timer, ended at " + DateTime.Now.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern, CultureInfo.CurrentCulture);
            new Notice("Timer done", said, scale).Show();
            NoticeBoard.Add("Clock", "Timer done", said, "");
        }
        Invalidate();
    }

    string TimerText()
    {
        int secs = (int)Math.Ceiling(Math.Max(0, timerLeft.TotalSeconds));
        return secs >= 3600 ? string.Format("{0}:{1:00}:{2:00}", secs / 3600, secs / 60 % 60, secs % 60) : string.Format("{0}:{1:00}", secs / 60, secs % 60);
    }

    ContextMenuStrip TimerMenu()
    {
        var m = Menus.New();
        if (timerPaused) { Menus.Add(m, "Resume", () => { timerPaused = false; timerEnd = DateTime.Now + timerLeft; second.Start(); Invalidate(); }); }
        else { Menus.Add(m, "Pause", () => { timerPaused = true; timerLeft = timerEnd - DateTime.Now; second.Stop(); Invalidate(); }); }
        Menus.Add(m, "Add 1 Minute", () =>
        {
            timerLength += TimeSpan.FromMinutes(1);
            if (timerPaused) { timerLeft += TimeSpan.FromMinutes(1); } else { timerEnd = timerEnd.AddMinutes(1); }
            TimerTick();
        });
        Menus.Line(m);
        Menus.Add(m, "Cancel Timer", () => { timerOn = false; second.Stop(); Invalidate(); });
        m.Closed += (s, e) => { openRect = Rectangle.Empty; Invalidate(); BeginInvoke(new Action(m.Dispose)); };
        return m;
    }

    ContextMenuStrip MediaMenu()
    {
        var m = Menus.New();
        Menus.Add(m, NowPlaying.Title.Replace("&", "&&"), () => { }).Enabled = false;
        if (NowPlaying.Artist.Length > 0) { Menus.Add(m, NowPlaying.Artist.Replace("&", "&&"), () => { }).Enabled = false; }
        Menus.Line(m);
        Menus.Add(m, NowPlaying.Playing ? "Pause" : "Play", NowPlaying.Toggle);
        Menus.Add(m, "Next", NowPlaying.Next);
        Menus.Add(m, "Previous", NowPlaying.Previous);
        Menus.Line(m);
        Menus.Add(m, "Hide Now Playing", () => Prefs.Set("nowplaying", "0"));
        m.Closed += (s, e) => { openRect = Rectangle.Empty; Invalidate(); BeginInvoke(new Action(m.Dispose)); };
        return m;
    }

    void DrawPlayState(Graphics g, Rectangle r, bool playing)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(ink))
        {
            if (playing)
            {
                float bw = r.Width / 5f;
                float[] tall = { 0.55f, 1f, 0.75f };
                for (int i = 0; i < 3; i++) { float h = r.Height * tall[i]; g.FillRectangle(b, r.X + i * bw * 2, r.Bottom - h, bw * 1.2f, h); }
            }
            else
            {
                g.FillPolygon(b, new[] { new PointF(r.X + r.Width * 0.15f, r.Y), new PointF(r.Right, r.Y + r.Height / 2f), new PointF(r.X + r.Width * 0.15f, r.Bottom) });
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Copy();
        if (back != null) { g.DrawImageUnscaled(back, 0, 0); } else { g.Clear(Theme.Bar); }
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        if (!openRect.IsEmpty)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new RectangleF(openRect.X, S(3), openRect.Width, barHeight - S(6)), S(6)))
            using (var b = new SolidBrush(back != null ? Color.FromArgb(56, ink) : Theme.Highlight)) { g.FillPath(b, p); }
        }
        int x = S(16);
        int d = S(16);
        LoadLogo();
        int logoW = logoPic == null ? d : Math.Max(d, Math.Min(S(32), (d + S(2)) * logoPic.Width / Math.Max(1, logoPic.Height)));
        logoRect = new Rectangle(x - S(8), 0, logoW + S(16), barHeight);
        DrawLogo(g, new Rectangle(x + (logoW - d) / 2, (barHeight - d) / 2, d, d));
        x += logoW + S(18);

        int maxApp = Math.Max(S(80), Math.Min(S(320), Width / 3));
        var size = TextRenderer.MeasureText(g, appName, bold, new Size(maxApp, barHeight), flags);
        int appW = Math.Min(size.Width, maxApp);
        appRect = new Rectangle(x - S(9), 0, appW + S(18), barHeight);
        TextRenderer.DrawText(g, appName, bold, new Rectangle(x, 0, appW, barHeight), ink, flags);
        x += appW + S(20);
        menuRects.Clear();
        if (!Prefs.Get("appmenus", "1").Equals("0") && Width > S(900))
        {
            foreach (string t in AppMenuTitles)
            {
                int tw = TextRenderer.MeasureText(g, t, font, new Size(int.MaxValue, barHeight), flags).Width;
                TextRenderer.DrawText(g, t, font, new Rectangle(x, 0, tw, barHeight), ink, flags);
                menuRects.Add(new KeyValuePair<string, Rectangle>(t, new Rectangle(x - S(9), 0, tw + S(18), barHeight)));
                x += tw + S(19);
            }
        }

        // right side, from the right: date and time, quick settings, search, network, battery, Now Playing, timer
        int right = Width - S(16);
        var now = DateTime.Now;
        string clock = now.ToString("ddd d MMM", CultureInfo.CurrentCulture) + "  " + now.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern, CultureInfo.CurrentCulture);
        var cs = TextRenderer.MeasureText(g, clock, font, new Size(int.MaxValue, barHeight), flags);
        clockRect = new Rectangle(right - cs.Width - S(8), 0, cs.Width + S(16), barHeight);
        TextRenderer.DrawText(g, clock, font, new Rectangle(right - cs.Width, 0, cs.Width, barHeight), ink, flags);
        if (NoticeBoard.Unread && !notices.Visible)   // a notice not seen yet: a small dot after the clock
        {
            using (var b = new SolidBrush(Color.FromArgb(255, 59, 48))) { g.FillEllipse(b, right + S(3), barHeight / 2f - S(9), S(6), S(6)); }
        }
        right -= cs.Width + S(14);

        controlRect = new Rectangle(right - S(30), 0, S(30), barHeight);
        Glyphs.Switches(g, new RectangleF(controlRect.X + S(7), (barHeight - S(14)) / 2f, S(17), S(14)), ink, scale);
        right = controlRect.Left;

        searchRect = Rectangle.Empty;
        if (Prefs.Get("menubar_search", "1") != "0")
        {
            searchRect = new Rectangle(right - S(30), 0, S(30), barHeight);
            Program.DrawMagnifier(g, new Rectangle(searchRect.X + S(8), (barHeight - S(15)) / 2, S(15), S(15)), ink, scale);
            right = searchRect.Left;
        }

        soundRect = Rectangle.Empty;
        if (Prefs.Get("menubar_sound", "0") == "1")
        {
            soundRect = new Rectangle(right - S(30), 0, S(30), barHeight);
            using (var f = new Font(Glyphs.IconFont, S(15), GraphicsUnit.Pixel))
            using (var b = new SolidBrush(ink))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) { g.TextRenderingHint = TextRenderingHint.AntiAlias; g.DrawString("\uE767", f, b, soundRect, fmt); }
            right = soundRect.Left;
        }

        netRect = Rectangle.Empty;
        if (Net.State >= 0 && Prefs.Get("menubar_wifi", "1") != "0")
        {
            netRect = new Rectangle(right - S(32), 0, S(32), barHeight);
            var nr = new RectangleF(netRect.X + S(7), (barHeight - S(14)) / 2f, S(18), S(14));
            if (Net.State == 2) { Glyphs.Wired(g, nr, ink, scale); }
            else { Glyphs.Wifi(g, nr, Net.State == 1 ? ink : Color.FromArgb(90, ink), scale); }
            right = netRect.Left;
        }

        var ps = SystemInformation.PowerStatus;
        batteryRect = Rectangle.Empty;
        if (Prefs.Get("menubar_battery", "1") != "0" && (ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0 && ps.BatteryLifePercent >= 0 && ps.BatteryLifePercent <= 1f)
        {
            int pct = (int)Math.Round(ps.BatteryLifePercent * 100);
            var body = new Rectangle(right - S(31), (barHeight - S(12)) / 2, S(23), S(12));
            DrawBattery(g, body, pct, ps.PowerLineStatus == PowerLineStatus.Online);
            string t = pct + "%";
            var ts = TextRenderer.MeasureText(g, t, font, new Size(int.MaxValue, barHeight), flags);
            int tx = body.Left - S(6) - ts.Width;
            TextRenderer.DrawText(g, t, font, new Rectangle(tx, 0, ts.Width, barHeight), ink, flags);
            batteryRect = new Rectangle(tx - S(8), 0, right - tx + S(2), barHeight);
            right = batteryRect.Left - S(2);
        }

        mediaRect = Rectangle.Empty;
        if (NowPlaying.Has && Prefs.Get("nowplaying", "1") != "0")
        {
            string song = NowPlaying.Title + (NowPlaying.Artist.Length > 0 ? " \u00B7 " + NowPlaying.Artist : "");
            int most = S(240);
            int sw = Math.Min(TextRenderer.MeasureText(g, song, font, new Size(most, barHeight), flags).Width, most);
            int gx = right - sw - S(20);
            DrawPlayState(g, new Rectangle(gx, (barHeight - S(11)) / 2, S(11), S(11)), NowPlaying.Playing);
            TextRenderer.DrawText(g, song, font, new Rectangle(right - sw, 0, sw, barHeight), ink, flags);
            mediaRect = new Rectangle(gx - S(8), 0, right - gx + S(12), barHeight);
            right = mediaRect.Left - S(4);
        }

        timerRect = Rectangle.Empty;
        if (timerOn)
        {
            string left = TimerText();
            int lw = TextRenderer.MeasureText(g, left, font, new Size(int.MaxValue, barHeight), flags).Width;
            int gx = right - lw - S(20);
            Program.DrawStopwatch(g, new Rectangle(gx, (barHeight - S(13)) / 2, S(12), S(13)), ink, scale);
            TextRenderer.DrawText(g, left, font, new Rectangle(right - lw, 0, lw, barHeight), timerPaused ? Color.FromArgb(150, ink) : ink, flags);
            timerRect = new Rectangle(gx - S(8), 0, right - gx + S(12), barHeight);
        }
    }

    // the JanOS mark: a round badge with a J (JanOS's own; no other company's logo)
    Bitmap logoPic;
    bool logoClear;      // the picture has see-through parts: it can take the bar's text color
    string logoFile;

    void LoadLogo()
    {
        string f = Prefs.Get("logo", "");
        // the same file chosen again with a new picture in it is read again
        string seen = f.Length > 0 && File.Exists(f) ? f + "|" + File.GetLastWriteTimeUtc(f).Ticks : f;
        if (seen == logoFile) { return; }
        logoFile = seen;
        if (logoPic != null) { logoPic.Dispose(); logoPic = null; }
        if (f.Length == 0 || !File.Exists(f)) { return; }
        try
        {
            using (var img = Image.FromStream(new MemoryStream(File.ReadAllBytes(f)), false, true)) { logoPic = new Bitmap(img); }
            logoClear = false;
            for (int y = 0; y < logoPic.Height && !logoClear; y += 2) { for (int x = 0; x < logoPic.Width; x += 2) { if (logoPic.GetPixel(x, y).A < 200) { logoClear = true; break; } } }
        }
        catch (Exception ex) { Log.Write("logo: " + ex.Message); logoPic = null; }
    }

    void DrawLogo(Graphics g, Rectangle r)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        LoadLogo();
        if (logoPic != null)
        {
            int h = r.Height + S(2), w = Math.Min(S(32), h * logoPic.Width / Math.Max(1, logoPic.Height));
            var to = new Rectangle(r.X + (r.Width - w) / 2, r.Y - S(1), w, h);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (logoClear && Prefs.Get("logo_tint", "1") != "0")
            {
                // only the shape is kept; it takes the color of the bar's text, like the other icons
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(new ColorMatrix(new[] {
                        new float[] { 0, 0, 0, 0, 0 }, new float[] { 0, 0, 0, 0, 0 }, new float[] { 0, 0, 0, 0, 0 },
                        new float[] { 0, 0, 0, ink.A / 255f, 0 }, new float[] { ink.R / 255f, ink.G / 255f, ink.B / 255f, 0, 1 } }));
                    g.DrawImage(logoPic, to, 0, 0, logoPic.Width, logoPic.Height, GraphicsUnit.Pixel, ia);
                }
            }
            else { g.DrawImage(logoPic, to); }
            return;
        }
        using (var b = new SolidBrush(ink)) { g.FillEllipse(b, r); }
        using (var f = new Font("Segoe UI", 8.25f, FontStyle.Bold))
        {
            TextRenderer.DrawText(g, "J", f, new Rectangle(r.X, r.Y - S(1), r.Width, r.Height), paper,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    void DrawBattery(Graphics g, Rectangle r, int pct, bool charging)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = new Pen(Color.FromArgb(150, ink), Math.Max(1f, scale)))
        using (var outline = Theme.Round(r, S(3))) { g.DrawPath(p, outline); }
        using (var b = new SolidBrush(Color.FromArgb(150, ink)))
        {
            g.FillRectangle(b, r.Right + S(1), r.Top + r.Height / 3, S(2), r.Height / 3);
        }
        Color fill = charging ? Color.FromArgb(52, 199, 89) : (pct <= 20 ? Color.FromArgb(255, 69, 58) : ink);
        float w = (r.Width - S(4)) * Math.Max(0.08f, pct / 100f);
        using (var b = new SolidBrush(fill))
        using (var inner = Theme.Round(new RectangleF(r.X + S(2), r.Y + S(2), w, r.Height - S(4)), S(1.5f))) { g.FillPath(b, inner); }
    }
}

class DockItem
{
    public string Path;     // what opens: a shortcut, a program, a folder or shell:AppsFolder\...
    public string Exe;      // the program it runs, to know whether it is open (null when that is not known)
    public string Name;
    public bool Pinned, Running, End;   // End: Downloads and the Trash, after the apps
    public bool Recent;     // an app closed lately, shown after the open ones
    public Rectangle Bounds, Icon;      // where it reacts to the pointer, and its picture (in the Dock's window)
}

static class DockList
{
    public static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\dock.txt");
    const string Header = "# JanOS Desktop Dock: one app per line, in order (a shortcut .lnk, a program .exe, a folder, or shell:AppsFolder\\<app id>).";
    public const string SettingsApp = @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";

    public static List<string> Load()
    {
        if (!File.Exists(FilePath)) { Save(Default()); }
        var list = new List<string>();
        try
        {
            foreach (string line in File.ReadAllLines(FilePath))
            {
                string l = line.Trim().TrimStart('\uFEFF');
                if (l.Length > 0 && !l.StartsWith("#")) { list.Add(l); }
            }
        }
        catch (Exception ex) { Log.Write("dock list: " + ex.Message); }
        return list;
    }

    // first time: File Explorer, the apps pinned to the Windows taskbar, then System Settings
    static List<string> Default()
    {
        var list = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe") };
        string pins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        try
        {
            if (Directory.Exists(pins))
            {
                foreach (string f in Directory.GetFiles(pins, "*.lnk").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    if (!Path.GetFileName(f).Equals("File Explorer.lnk", StringComparison.OrdinalIgnoreCase)) { list.Add(f); }
                }
            }
        }
        catch (Exception) { }
        list.Add(SettingsApp);
        return list;
    }

    public static void Save(List<string> paths)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllLines(FilePath, new[] { Header }.Concat(paths).ToArray(), new UTF8Encoding(true));
        }
        catch (Exception ex) { Log.Write("dock list not saved: " + ex.Message); }
    }

    // the usual apps of a Dock, in order; of each line the first one this PC has. What the user kept is never removed.
    const string A = @"shell:AppsFolder\";
    static readonly string[][] Usual = {
        new[] { A + "MSEdge", A + "Chrome" },
        new[] { A + "Microsoft.OutlookForWindows_8wekyb3d8bbwe!Microsoft.OutlookforWindows", A + "Microsoft.Office.OUTLOOK.EXE.15" },
        new[] { A + "Microsoft.Windows.Photos_8wekyb3d8bbwe!App", A + "Microsoft.OneDrive.Photos_8wekyb3d8bbwe!OneDrive.App" },
        new[] { A + "Microsoft.WindowsCamera_8wekyb3d8bbwe!App" },
        new[] { "janos:calendar" },
        new[] { A + "Microsoft.Todos_8wekyb3d8bbwe!App" },
        new[] { A + "Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe!App", A + "Microsoft.Office.OneNote.MemoryPreview" },
        new[] { A + "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", A + "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic" },
        new[] { A + "Microsoft.WindowsStore_8wekyb3d8bbwe!App" } };

    public static List<string> WithUsual(List<string> now)
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var list = new List<string> { now.FirstOrDefault(p => Tiles.Kind(p) == "files") ?? explorer, "janos:apps" };
        var middle = now.Where(p => Tiles.Kind(p) != "files" && !p.Equals("janos:apps", StringComparison.OrdinalIgnoreCase) && !p.Equals(SettingsApp, StringComparison.OrdinalIgnoreCase)).ToList();
        list.AddRange(middle);
        var exes = new HashSet<string>(middle.Select(ExeOf).Where(e => e != null), StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Usual.Length; i++)
        {
            // a browser is there already: no second one
            if (i == 0 && exes.Any(e => Regex.IsMatch(Path.GetFileName(e), @"^(msedge|chrome|firefox|brave|opera|vivaldi)\.exe$", RegexOptions.IgnoreCase))) { continue; }
            string found = Usual[i].FirstOrDefault(p => p.StartsWith("janos:") || AppIndex.Info(p) != null);
            if (found == null || middle.Contains(found, StringComparer.OrdinalIgnoreCase)) { continue; }
            string exe = ExeOf(found);
            if (exe != null && exes.Contains(exe)) { continue; }
            list.Add(found);
        }
        list.Add(SettingsApp);
        return list;
    }

    // once, and only for a Dock nobody changed (File Explorer, the taskbar's pins, System Settings)
    public static void FillOnce()
    {
        if (Prefs.Get("dock_filled", "0") == "1") { return; }
        var now = Load();
        bool own = now.Any(p => Tiles.Kind(p) != "files" && !p.Equals(SettingsApp, StringComparison.OrdinalIgnoreCase) && p.IndexOf(@"\User Pinned\TaskBar\", StringComparison.OrdinalIgnoreCase) < 0);
        if (!own) { Fill(); }
        Prefs.Set("dock_filled", "1");
    }

    public static void Fill()
    {
        try { if (File.Exists(FilePath)) { File.Copy(FilePath, Path.Combine(Path.GetDirectoryName(FilePath), "dock-before.txt"), true); } }
        catch (Exception ex) { Log.Write("dock list not kept: " + ex.Message); return; }
        Save(WithUsual(Load()));
    }

    public static string NameOf(string path)
    {
        if (path.StartsWith("janos:", StringComparison.OrdinalIgnoreCase))
        {
            string part = path.Substring(6).ToLowerInvariant();
            return part.Length == 0 ? path : char.ToUpperInvariant(part[0]) + part.Substring(1);
        }
        if (path.IndexOf("immersivecontrolpanel", StringComparison.OrdinalIgnoreCase) >= 0) { return "System Settings"; }
        if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            var app = AppIndex.Info(path);
            if (app != null && !string.IsNullOrEmpty(app.Name)) { return app.Name; }
            int i = Math.Max(path.LastIndexOf('!'), path.LastIndexOf('\\'));
            return i >= 0 ? path.Substring(i + 1) : path;
        }
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { return Apps.NameOfExe(path); }
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) { return Path.GetFileNameWithoutExtension(path); }
        string n = Path.GetFileName(path.TrimEnd('\\'));
        return n.Length > 0 ? n : path;
    }

    public static string ExeOf(string path)
    {
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { return path; }
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) { return Apps.LinkTarget(path); }
        if (path.StartsWith("shell:AppsFolder", StringComparison.OrdinalIgnoreCase))
        {
            // a Store app is known by its id; another app by the program its shortcut runs
            if (path.IndexOf('!') > 0) { return path; }
            var app = AppIndex.Info(path);
            string t = app == null ? null : app.Target;
            return t != null && t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(t).Equals("chrome_proxy.exe", StringComparison.OrdinalIgnoreCase) ? t : null;
        }
        return null;
    }
}

// The Dock: a see-through, rounded window (per-pixel alpha), redrawn only when something in it changes (and, while the
// pointer is on it with magnification on, as the pointer moves). It sits at the bottom, left or right of the main
// screen, can hide itself, and its icons can be dragged to a new place, or out of it to remove them.
// Settings (desktop.txt): dock_size, dock_magnify, dock_position, dock_autohide, dock_bounce, dock_dots, dock_recents.
class DockBar : Form
{
    public static DockBar Current;
    readonly bool preview;
    readonly float scale;
    int icon, pad, gap, dotSpace, labelSpace, mainMargin, room;
    int wanted, grown;        // the chosen icon size and its magnified size, in pixels, before the Dock is made to fit the screen
    DateTime drawnDay;        // the calendar's icon shows today
    readonly List<DockItem> items = new List<DockItem>();
    readonly List<DockItem> ends = new List<DockItem>();
    List<DockItem> shown = new List<DockItem>();
    long trashCount = -1;
    const string Trash = "shell:RecycleBinFolder";
    readonly System.Windows.Forms.Timer check = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer hideSoon = new System.Windows.Forms.Timer { Interval = 450 };
    readonly Font labelFont = new Font("Segoe UI", 9f);
    AppBar appBar;
    int hover = -1;
    Rectangle body;           // the Dock's glass, in the window
    int cross;                // the window's size across the Dock (from the screen's edge inward)
    public MenuBar Bar;
    public Rectangle Home = Displays.Main;      // the screen it is on: it moves to the one whose edge the pointer is held at
    public Bitmap Last;                         // for tests with pretended screens: the last drawing, and where it goes
    public Point LastAt { get; private set; }

    // choices
    string edge = "bottom";   // bottom, left or right
    bool Vertical { get { return edge != "bottom"; } }
    int magnify;              // icon size under the pointer (0: no magnification)
    bool autoHide, bounce = true, dots = true, recents = true;
    readonly Dictionary<string, int> live = new Dictionary<string, int>();   // a slider in Settings being dragged

    // motion
    readonly Anim mag = new Anim(0), slide = new Anim(0);    // slide: 0 shown, 1 out of sight (auto-hide)
    bool tucked;              // auto-hide: out of sight, only a thin strip at the screen's edge is left
    DockItem bouncing;
    int bounceStart;
    bool menuOpen;

    // dragging an icon
    DockItem pressed;
    Point pressAt;
    bool dragging, dragOut;
    DockGhost ghost;

    // apps closed lately (shown after the open ones)
    readonly List<string> recent = new List<string>();
    static readonly string RecentFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\dock-recent.txt");

    // tests: -dockpointer 0.5 puts a pretend pointer halfway along the Dock, magnified; -dockset key=value changes a
    // choice for this run only
    public static double TestPointer = -1;
    public static readonly Dictionary<string, string> TestPrefs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    static string Pref(string key, string fallback) { string v; return TestPrefs.TryGetValue(key, out v) ? v : Prefs.Get(key, fallback); }

    public void TestPicture()
    {
        if (magnify > 0 && TestPointer >= 0) { mag.Set(1); }
        if (Handle != IntPtr.Zero) { CheckApps(true); }
        if (TestPrefs.ContainsKey("bench"))
        {
            // how long one drawing takes while the pointer moves along a magnified Dock
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 60; i++) { TestPointer = i / 59.0; Render(); }
            Log.Write("dock bench: " + (sw.Elapsed.TotalMilliseconds / 60).ToString("0.0", CultureInfo.InvariantCulture) + " ms a frame");
        }
    }

    int S(float v) { return (int)Math.Round(v * scale); }
    public static string PictureFile;   // a preview's -dockpicture: the next drawing of the Dock is saved there
    public Rectangle BodyBounds { get { return new Rectangle(Left + body.Left, Top + body.Top, body.Width, body.Height); } }

    public DockBar(bool preview, float scale)
    {
        this.preview = preview;
        this.scale = scale;
        Current = this;
        Text = "JanOS Dock";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        LoadChoices();
        if (!preview) { DockList.FillOnce(); }
        LoadPinned();
        LoadEnds();
        LoadRecent();
        check.Interval = 4000;
        check.Tick += (s, e) =>
        {
            check.Interval = 4000;
            if (!preview) { Program.KeepTaskbarHidden(); }
            CheckApps(false);
        };
        check.Start();
        hideSoon.Tick += (s, e) => { hideSoon.Stop(); TuckIfAway(); };
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8; return cp; }   // layered, tool, no activation, topmost
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        PlaceBar();
        CheckApps(true);
        Edges();
        if (autoHide && !preview) { slide.Set(1); tucked = true; Render(); }
    }

    // the first drawing comes before the window is shown, and showing it puts it back at its first place
    protected override void OnShown(EventArgs e) { base.OnShown(e); Render(); }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (appBar != null) { appBar.Remove(); }
        if (ghost != null) { ghost.Dispose(); }
        base.OnFormClosed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (appBar != null && appBar.Handle(ref m, Render, null)) { return; }
        base.WndProc(ref m);
    }

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    // above the Apps grid and Overview, which cover the screen
    public void Raise() { if (IsHandleCreated) { SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); } }
    // the part of the screen's bottom the Dock takes
    public int Room { get { return edge == "bottom" && !autoHide ? Reserved() : S(24); } }
    public int RoomOn(Rectangle screen) { return screen == Home ? Room : S(24); }

    public void Reserve() { if (appBar != null) { appBar.Register(); } }

    // ---- several screens
    public void MoveTo(Rectangle screen)
    {
        if (screen == Home || dragging || menuOpen || !Displays.All.Contains(screen)) { return; }
        Home = screen;
        hover = -1;
        tucked = false;
        slide.Set(Motion.Reduced ? 0 : 1);
        PlaceBar();
        Render();
        Raise();
        if (slide.Go(0, 240)) { Motion.Run(() => { Render(); return slide.Moving; }); }
        if (autoHide) { hideSoon.Start(); }
        Edges();
    }

    public void ScreensChanged()
    {
        Home = Prefs.Get("dock_follow", "1") == "0" ? Displays.Main : Displays.Again(Home);
        PlaceBar();
        Reserve();
        Render();
        Edges();
    }

    void Edges() { if (!preview) { DockEdge.Set(Home, edge, Displays.Several && Prefs.Get("dock_follow", "1") != "0"); } }

    // ---- choices
    int Choice(string key, int fallback, int min, int max)
    {
        int v;
        string t;
        if (TestPrefs.TryGetValue(key, out t) && int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) { return Math.Max(min, Math.Min(max, v)); }
        return live.TryGetValue(key, out v) ? Math.Max(min, Math.Min(max, v)) : Prefs.GetInt(key, fallback, min, max);
    }

    void LoadChoices()
    {
        string e = Pref("dock_position", "bottom").ToLowerInvariant();
        edge = e == "left" || e == "right" ? e : "bottom";
        int size = Choice("dock_size", 48, 28, 96);
        int m = Choice("dock_magnify", 0, 0, 144);
        magnify = m > size ? m : 0;
        autoHide = Pref("dock_autohide", "0") == "1";
        bounce = Pref("dock_bounce", "1") != "0";
        dots = Pref("dock_dots", "1") != "0";
        recents = Pref("dock_recents", "1") != "0";
        wanted = S(size);
        grown = S(magnify);
        SetIcon(wanted);
    }

    void SetIcon(int px)
    {
        icon = px;
        pad = Math.Max(S(5), icon / 7);
        gap = Math.Max(S(4), icon / 8);
        dotSpace = S(8);
        labelSpace = Vertical ? S(240) : S(34);
        mainMargin = Vertical ? S(24) : S(90);
        room = Math.Max(magnify > 0 ? Math.Max(0, grown - icon) : 0, bounce ? icon / 2 + S(4) : 0);
    }

    // Settings and desktop.txt changed: everything is read again
    public void Reload()
    {
        live.Clear();
        bool wasHiding = autoHide;
        string wasEdge = edge;
        LoadChoices();
        LoadEnds();
        if (!recents && recent.Count > 0) { recent.Clear(); SaveRecent(); }
        if (IsHandleCreated)
        {
            if (wasEdge != edge || wasHiding != autoHide) { PlaceBar(); }
            if (!autoHide) { slide.Set(0); tucked = false; }
            else if (!wasHiding) { slide.Set(0); tucked = false; hideSoon.Start(); }
        }
        if (IsHandleCreated && !preview) { ScreensChanged(); }
        CheckApps(true);
        Tiles.KeepSizes(PictureSize(), S(AppsGrid.IconSize), S(FilesWindow.IconSize));
    }

    // a slider in Settings being dragged: the Dock follows it at once, without saving
    public void Try(string key, int value)
    {
        live[key] = value;
        LoadChoices();
        if (IsHandleCreated) { PlaceBar(); }
        Render();
    }

    int Thickness() { return pad * 2 + icon + dotSpace; }
    int Reserved() { return Thickness() + S(8); }

    // the strip of screen kept for the Dock, so maximized windows stop at it (none while it hides itself)
    void PlaceBar()
    {
        if (preview) { return; }
        uint want = edge == "left" ? 0u : (edge == "right" ? 2u : 3u);
        if (appBar != null && (autoHide || appBar.Edge != want)) { appBar.Remove(); appBar = null; }
        if (!autoHide)
        {
            if (appBar == null) { appBar = new AppBar(this, want, Reserved(), Home); }
            else if (appBar.Screen != Home) { appBar.Screen = Home; appBar.Resize(Reserved()); appBar.Place(); }
            else { appBar.Resize(Reserved()); }
        }
    }

    // a check soon after the front window changed: an app may have opened or closed
    public void SoonRefresh() { check.Stop(); check.Interval = 700; check.Start(); }

    // the usual apps join the Dock (Settings > Desktop & Dock)
    public void FillWithUsual() { DockList.Fill(); LoadPinned(); CheckApps(true); }
    public bool Keeps(string path) { return items.Any(i => i.Pinned && i.Path.Equals(path, StringComparison.OrdinalIgnoreCase)); }
    public void Keep(string path, bool keep)
    {
        var list = items.Where(x => x.Pinned && !x.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).Select(x => x.Path).ToList();
        if (keep) { list.Insert(list.Count > 0 && list[list.Count - 1] == DockList.SettingsApp ? list.Count - 1 : list.Count, path); }
        SavePins(list);
    }

    void LoadPinned()
    {
        items.RemoveAll(i => i.Pinned);
        int at = 0;
        // a preview's -dockset usual=1: the Dock as "Add the usual apps" makes it, saved nowhere
        foreach (string p in preview && TestPrefs.ContainsKey("usual") ? DockList.WithUsual(DockList.Load()) : DockList.Load())
        {
            items.Insert(at++, new DockItem { Path = p, Exe = DockList.ExeOf(p), Name = DockList.NameOf(p), Pinned = true });
        }
    }

    public void LoadEnds()
    {
        ends.Clear();
        if (Prefs.Get("dock_ends", "1") == "0") { return; }
        ends.Add(new DockItem { Path = "shell:Downloads", Name = "Downloads", End = true });
        ends.Add(new DockItem { Path = Trash, Name = "Trash", End = true });
    }

    void LoadRecent()
    {
        try
        {
            if (File.Exists(RecentFile))
            {
                foreach (string l in File.ReadAllLines(RecentFile)) { if (l.Trim().Length > 0 && (l.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || File.Exists(l.Trim()))) { recent.Add(l.Trim()); } }
            }
        }
        catch (Exception ex) { Log.Write("dock recent: " + ex.Message); }
    }

    void SaveRecent()
    {
        try { File.WriteAllLines(RecentFile, recent.Take(3).ToArray()); }
        catch (Exception ex) { Log.Write("dock recent not saved: " + ex.Message); }
    }

    // the Trash's picture shows whether it is empty: asked about the system drive only (cheap, wakes no other drive)
    bool TrashChanged()
    {
        if (ends.Count == 0) { return false; }
        long n = 0;
        string root = Path.GetPathRoot(Environment.SystemDirectory);
        if (IntPtr.Size == 8) { var i = new Native.RBINFO64 { cbSize = Marshal.SizeOf(typeof(Native.RBINFO64)) }; if (Native.SHQueryRecycleBin64(root, ref i) == 0) { n = i.Items; } }
        else { var i = new Native.RBINFO32 { cbSize = Marshal.SizeOf(typeof(Native.RBINFO32)) }; if (Native.SHQueryRecycleBin32(root, ref i) == 0) { n = i.Items; } }
        bool changed = trashCount >= 0 && (n == 0) != (trashCount == 0);
        trashCount = n;
        Tiles.TrashFull = n > 0;
        if (changed) { Icons.Forget(Trash); }
        return changed;
    }

    // which apps are open: the dot under them, the open apps that are not kept in the Dock after them, then the apps
    // closed lately
    void CheckApps(bool force)
    {
        try
        {
            var windows = Apps.Windows();
            var open = new HashSet<string>(windows.Select(w => w.Key), StringComparer.OrdinalIgnoreCase);
            bool changed = force;
            var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in items.Where(i => i.Pinned))
            {
                bool r = it.Exe != null && open.Contains(it.Exe);
                if (r != it.Running) { it.Running = r; changed = true; }
                if (it.Exe != null) { kept.Add(it.Exe); }
            }
            var others = new List<string>();
            foreach (var w in windows)
            {
                if (!kept.Contains(w.Key) && !Apps.IsNotApp(w.Key) && !others.Contains(w.Key, StringComparer.OrdinalIgnoreCase)) { others.Add(w.Key); }
            }
            var before = items.Where(i => !i.Pinned && !i.Recent).Select(i => i.Exe).ToList();
            var after = before.Where(b => others.Contains(b, StringComparer.OrdinalIgnoreCase)).ToList();
            foreach (string o in others) { if (!after.Contains(o, StringComparer.OrdinalIgnoreCase)) { after.Add(o); } }
            // an app that was open and is not any more becomes a recent one
            int had = recent.Count;
            string was = string.Join("|", recent);
            if (recents)
            {
                foreach (string b in before.Where(b => !others.Contains(b, StringComparer.OrdinalIgnoreCase)))
                {
                    recent.RemoveAll(r => r.Equals(b, StringComparison.OrdinalIgnoreCase));
                    recent.Insert(0, b);
                }
            }
            recent.RemoveAll(r => others.Contains(r, StringComparer.OrdinalIgnoreCase) || kept.Contains(r));
            if (recent.Count > 3) { recent.RemoveRange(3, recent.Count - 3); }
            if (string.Join("|", recent) != was || had != recent.Count) { SaveRecent(); }
            var lately = recents ? recent.ToList() : new List<string>();
            var nowList = items.Where(i => !i.Pinned).Select(i => (i.Recent ? "r:" : "o:") + i.Exe).ToList();
            var newList = after.Select(a => "o:" + a).Concat(lately.Select(r => "r:" + r)).ToList();
            if (!nowList.SequenceEqual(newList, StringComparer.OrdinalIgnoreCase))
            {
                items.RemoveAll(i => !i.Pinned);
                foreach (string exe in after) { items.Add(new DockItem { Path = exe, Exe = exe, Name = DockList.NameOf(exe), Running = true }); }
                foreach (string exe in lately) { items.Add(new DockItem { Path = exe, Exe = exe, Name = DockList.NameOf(exe), Recent = true }); }
                changed = true;
            }
            if (TrashChanged()) { changed = true; }
            if (drawnDay != DateTime.Today) { changed = true; }
            if (changed) { Render(); }
        }
        catch (Exception ex) { Log.Write("dock check: " + ex.Message); }
    }

    // ---- where things go
    Rectangle ScreenArea()
    {
        var s = Home;
        if (!Vertical) { return s; }
        var above = MenuBar.On(s);
        int top = above != null && above.Visible && above.Place.Top <= s.Top + 2 ? above.Place.Bottom : s.Top;
        return Rectangle.FromLTRB(s.Left, top, s.Right, s.Bottom);
    }

    // a rectangle given along the Dock (main) and inward from the screen's edge (across), in the window
    Rectangle R(int main, int across, int mainLen, int acrossLen)
    {
        if (edge == "left") { return new Rectangle(across, main, acrossLen, mainLen); }
        if (edge == "right") { return new Rectangle(cross - across - acrossLen, main, acrossLen, mainLen); }
        return new Rectangle(main, cross - across - acrossLen, mainLen, acrossLen);
    }

    bool LineBefore(int i, int pinned)
    {
        var it = shown[i];
        return (i == pinned && pinned > 0 && pinned < items.Count) || (i == items.Count && it.End && items.Count > 0);
    }

    // the size of each icon: bigger near the pointer while magnifying
    int[] Sizes(int baseStart, int pinned, out int length)
    {
        int n = shown.Count;
        var sizes = new int[n];
        double f = magnify > 0 ? mag.Value : 0;
        int extra = magnify > 0 ? Math.Max(0, grown - icon) : 0;
        double pointer = double.NaN;
        if (f > 0.001)
        {
            if (TestPointer >= 0) { pointer = baseStart + TestPointer * BaseLength(pinned); }
            else { var c = Cursor.Position; pointer = Vertical ? c.Y : c.X; }
        }
        int pos = baseStart + pad, len = pad * 2;
        for (int i = 0; i < n; i++)
        {
            if (LineBefore(i, pinned)) { pos += gap * 2 + S(1); len += gap * 2 + S(1); }
            double center = pos + icon / 2.0;
            double k = 0;
            if (!double.IsNaN(pointer))
            {
                double range = icon * 2.6, d = Math.Abs(pointer - center);
                if (d < range) { k = (Math.Cos(d / range * Math.PI) + 1) / 2; }
            }
            sizes[i] = icon + (int)Math.Round(extra * k * f);
            pos += icon + gap;
            len += sizes[i] + (i < n - 1 ? gap : 0);
        }
        length = len;
        return sizes;
    }

    int BaseLength(int pinned)
    {
        int n = Math.Max(1, shown.Count);
        int splits = 0;
        for (int i = 0; i < shown.Count; i++) { if (LineBefore(i, pinned)) { splits++; } }
        return pad * 2 + n * icon + (n - 1) * gap + splits * (gap * 2 + S(1));
    }

    public void Render()
    {
        if (!IsHandleCreated) { return; }
        shown = items.Concat(ends).ToList();
        if (hover >= shown.Count) { hover = -1; }
        int pinned = items.Count(i => i.Pinned);
        var area = ScreenArea();
        int areaStart = Vertical ? area.Top : area.Left, areaLen = Vertical ? area.Height : area.Width;
        // more icons than fit: all of them get smaller, like on a Mac
        int before = icon;
        SetIcon(wanted);
        int over = BaseLength(pinned) - (areaLen - S(24));
        if (over > 0) { SetIcon(Math.Max(S(20), wanted - (int)Math.Ceiling(over * 8.0 / 9 / Math.Max(1, shown.Count)))); }
        while (icon > S(20) && BaseLength(pinned) > areaLen - S(24)) { SetIcon(icon - 1); }
        if (icon != before) { PlaceBar(); }
        drawnDay = DateTime.Today;
        int baseLen = BaseLength(pinned);
        int baseStart = areaStart + (areaLen - baseLen) / 2;
        int len;
        var sizes = Sizes(baseStart, pinned, out len);
        int start = areaStart + (areaLen - len) / 2;
        int t = Thickness();
        cross = S(4) + t + room + labelSpace;
        int mainLen = len + mainMargin * 2;
        var screen = Home;

        // auto-hide: out of sight, only a thin strip is left at the edge to bring it back
        if (tucked && !slide.Moving && !preview)
        {
            int strip = S(3);
            cross = strip;
            using (var thin = new Bitmap(Vertical ? strip : baseLen, Vertical ? baseLen : strip, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(thin)) { g.Clear(Color.FromArgb(1, 0, 0, 0)); }
                var edgeAt = edge == "left" ? new Point(screen.Left, baseStart) : edge == "right" ? new Point(screen.Right - strip, baseStart) : new Point(baseStart, screen.Bottom - strip);
                body = new Rectangle(Point.Empty, thin.Size);
                Layered.Apply(this, thin, Program.Hidden ? new Point(-32000, -32000) : edgeAt);
            }
            return;
        }

        body = R(mainMargin, S(4), len, t);
        // where the window goes: at the screen's edge, centered along it, slid out while hiding
        int outBy = (int)Math.Round(slide.Value * (S(4) + t + S(6)));
        Point at;
        int windowStart = start - mainMargin;
        if (edge == "left") { at = new Point(screen.Left - outBy, windowStart); }
        else if (edge == "right") { at = new Point(screen.Right - cross + outBy, windowStart); }
        else { at = new Point(windowStart, (preview && !Program.Hidden && !Program.GenieTest && !Displays.Pretending ? screen.Top + screen.Height / 2 + cross : screen.Bottom) - cross + outBy); }
        using (var bmp = new Bitmap(Vertical ? cross : mainLen, Vertical ? mainLen : cross, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var outer = new RectangleF(body.X + 0.5f, body.Y + 0.5f, body.Width - 1, body.Height - 1);
                using (var path = Theme.Round(outer, S(20) * icon / S(48)))
                using (var p = new Pen(Theme.DockEdge))
                {
                    Frost(g, path, at);
                    g.DrawPath(p, path);
                }
                // the glass rim: a thin light line just inside the edge, brighter on the side away from the screen's edge
                var inner = new RectangleF(body.X + 1.5f, body.Y + 1.5f, body.Width - 3, body.Height - 3);
                var mode = edge == "left" ? LinearGradientMode.Horizontal : LinearGradientMode.Vertical;
                Color bright = Color.FromArgb(Theme.Dark ? 70 : 150, 255, 255, 255), faint = Color.FromArgb(Theme.Dark ? 12 : 40, 255, 255, 255);
                using (var path = Theme.Round(inner, S(19) * icon / S(48)))
                using (var rim = new LinearGradientBrush(body, edge == "left" ? faint : bright, edge == "left" ? bright : faint, mode))
                using (var p = new Pen(rim, Math.Max(1f, scale)))
                {
                    g.DrawPath(p, path);
                }
                int src = PictureSize();
                int pos = mainMargin + pad;
                int iconFrom = S(4) + pad + dotSpace;     // icons start this far in from the screen's edge
                Rectangle hoverIcon = Rectangle.Empty;
                for (int i = 0; i < shown.Count; i++)
                {
                    var it = shown[i];
                    if (LineBefore(i, pinned))
                    {
                        using (var lb = new SolidBrush(Theme.Dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(55, 0, 0, 0)))
                        {
                            g.FillRectangle(lb, R(pos + gap / 2, iconFrom + S(4), Math.Max(1, S(1)), icon - S(8)));
                        }
                        pos += gap * 2 + S(1);
                    }
                    int z = sizes[i];
                    int lift = 0;
                    if (it == bouncing)
                    {
                        double ms = Environment.TickCount - bounceStart;
                        lift = (int)(Math.Abs(Math.Sin(ms / 640.0 * Math.PI)) * icon * 0.45);
                    }
                    var r = R(pos, iconFrom + lift, z, z);
                    it.Bounds = R(pos - gap / 2, S(4), z + gap, t + z - icon);
                    it.Icon = r;
                    bool held = dragging && it == pressed;
                    if (i == hover && magnify == 0 && !dragging)
                    {
                        using (var hl = Theme.Round(new RectangleF(r.X - S(3), r.Y - S(3), r.Width + S(6), r.Height + S(6)), S(11)))
                        using (var hb = new SolidBrush(Color.FromArgb(46, Theme.Dark ? Color.White : Color.Black))) { g.FillPath(hb, hl); }
                    }
                    if (!held) { g.DrawImage(Tiles.Get(it.Path, src), r); }
                    if (!held && it.Path == DockList.SettingsApp) { float h = Math.Max(S(14), r.Height * 0.36f); Badges.Draw(g, Badges.Total, h, w => new PointF(r.Right - w * 0.82f, r.Y - h * 0.14f)); }
                    if (it.Running && dots && !held)
                    {
                        var dot = R(pos + z / 2 - S(2), S(4) + pad + S(2), S(4), S(4));
                        using (var db = new SolidBrush(Theme.Dot)) { g.FillEllipse(db, dot); }
                    }
                    if (i == hover && !dragging) { hoverIcon = r; }
                    pos += z + gap;
                }
                if (hover >= 0 && !hoverIcon.IsEmpty) { DrawLabel(g, shown[hover], hoverIcon, bmp.Size); }
            }
            if (Displays.Pretending) { if (Last != null) { Last.Dispose(); } Last = new Bitmap(bmp); LastAt = at; }
            if (Program.Hidden) { at = new Point(-32000, -32000); }
            Layered.Apply(this, bmp, at);
            if (PictureFile != null) { bmp.Save(PictureFile, ImageFormat.Png); PictureFile = null; }
        }
    }

    // the pictures' size: a slider being dragged stretches one size, so nothing is made again for every step
    int PictureSize() { return live.Count > 0 ? S(96) : (magnify > 0 ? Math.Max(icon, grown) : icon); }

    // a red number at the icon's corner: notices about this PC not seen yet
    // frosted glass: the wallpaper behind the Dock, blurred, under the Dock's tint (glass= sets how strong it is)
    void Frost(Graphics g, GraphicsPath shape, Point window)
    {
        var screen = Home;
        var soft = Wallpaper.Soft(screen);
        using (var t = new TextureBrush(soft, WrapMode.TileFlipXY))
        {
            t.TranslateTransform(screen.X - window.X, screen.Y - window.Y);
            t.ScaleTransform(screen.Width / (float)soft.Width, screen.Height / (float)soft.Height);
            g.FillPath(t, shape);
        }
        using (var b = new SolidBrush(Color.FromArgb(Theme.DockBack.A * 7 / 10, Theme.DockBack))) { g.FillPath(b, shape); }
    }

    // the app's name, above the icon (beside it on a Dock at the left or right)
    void DrawLabel(Graphics g, DockItem it, Rectangle r, Size canvas)
    {
        var size = g.MeasureString(it.Name, labelFont);
        float lw = size.Width + S(16), lh = size.Height + S(6);
        RectangleF box;
        if (edge == "left") { box = new RectangleF(r.Right + S(10), r.Y + (r.Height - lh) / 2, lw, lh); }
        else if (edge == "right") { box = new RectangleF(r.Left - S(10) - lw, r.Y + (r.Height - lh) / 2, lw, lh); }
        else { box = new RectangleF(r.X + (r.Width - lw) / 2, r.Top - lh - S(6), lw, lh); }
        box.X = Math.Max(1, Math.Min(canvas.Width - lw - 1, box.X));
        box.Y = Math.Max(1, Math.Min(canvas.Height - lh - 1, box.Y));
        using (var path = Theme.Round(box, S(6)))
        using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(235, 44, 44, 48) : Color.FromArgb(240, 250, 250, 252)))
        using (var p = new Pen(Theme.DockEdge))
        using (var tb = new SolidBrush(Theme.MenuText))
        {
            g.FillPath(b, path);
            g.DrawPath(p, path);
            g.DrawString(it.Name, labelFont, tb, box.X + S(8), box.Y + S(3));
        }
    }

    // where a window of this program minimizes into: its icon in the Dock, or the Dock's far end (on the screen)
    public Rectangle MinimizeTarget(string exe)   // exe: what the window belongs to (Apps.KeyOf)
    {
        if (!Visible || body.IsEmpty) { return Rectangle.Empty; }
        if (tucked)
        {
            var b = BodyBounds;
            return new Rectangle(b.X + (b.Width - icon) / 2, b.Y + (b.Height - icon) / 2, icon, icon);
        }
        var it = exe == null ? null : shown.FirstOrDefault(i => i.Exe != null && !i.Icon.IsEmpty && i.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
        var r = it != null ? it.Icon : (shown.Count > 0 ? shown[shown.Count - 1].Icon : body);
        Native.RECT w;      // where Windows has the Dock's window
        if (!Native.GetWindowRect(Handle, out w)) { return Rectangle.Empty; }
        return new Rectangle(w.Left + r.X, w.Top + r.Y, r.Width, r.Height);
    }

    int ItemAt(Point p)
    {
        for (int i = 0; i < shown.Count; i++) { if (shown[i].Bounds.Contains(p)) { return i; } }
        return -1;
    }

    // ---- the pointer
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        hideSoon.Stop();
        if (tucked || slide.Target > 0) { Reveal(); return; }
        if (pressed != null)
        {
            var c = Cursor.Position;
            if (!dragging && (Math.Abs(c.X - pressAt.X) > S(6) || Math.Abs(c.Y - pressAt.Y) > S(6))) { dragging = true; hover = -1; }
            if (dragging) { Drag(c); return; }
        }
        int i = ItemAt(e.Location);
        bool moved = i != hover;
        hover = i;
        if (magnify > 0 && mag.Go(1, 140)) { Motion.Run(() => { Render(); return mag.Moving; }); }
        else if (moved || magnify > 0) { Render(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (dragging) { return; }
        hover = -1;
        if (magnify > 0 && mag.Go(0, 180)) { Motion.Run(() => { Render(); return mag.Moving; }); }
        else { Render(); }
        if (autoHide) { hideSoon.Start(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) { return; }
        int i = ItemAt(e.Location);
        pressed = i >= 0 && shown[i].Pinned ? shown[i] : null;
        pressAt = Cursor.Position;
        dragging = false;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragging) { Drop(); return; }
        pressed = null;
        int i = ItemAt(e.Location);
        if (i < 0) { return; }
        var it = shown[i];
        if (e.Button == MouseButtons.Left) { Open(it); }
        else if (e.Button == MouseButtons.Right) { ItemMenu(it, PointToScreen(it.Bounds.Location)); }
    }

    // ---- auto-hide
    void Reveal()
    {
        if (!autoHide) { return; }
        tucked = false;
        if (slide.Go(0, 200)) { Motion.Run(() => { Render(); return slide.Moving; }); } else { slide.Set(0); Render(); }
    }

    void TuckIfAway()
    {
        if (!autoHide || tucked || menuOpen || dragging) { return; }
        var b = BodyBounds;
        b.Inflate(S(10), S(10));
        if (b.Contains(Cursor.Position)) { hideSoon.Start(); return; }
        if (slide.Go(1, 220))
        {
            Motion.Run(() =>
            {
                Render();
                if (slide.Moving) { return true; }
                tucked = true;
                Render();
                return false;
            });
        }
        else { slide.Set(1); tucked = true; Render(); }
    }

    // ---- dragging icons: along the Dock to move them, away from it to remove them
    void Drag(Point c)
    {
        int pinned = items.Count(i => i.Pinned);
        var b = BodyBounds;
        int away = edge == "left" ? c.X - b.Right : edge == "right" ? b.Left - c.X : b.Top - c.Y;
        dragOut = away > S(70);
        if (!dragOut)
        {
            // the place it would go: the kept app whose middle is nearest the pointer
            int at = Vertical ? c.Y - Top : c.X - Left;
            int best = items.IndexOf(pressed), bestD = int.MaxValue;
            for (int i = 0; i < pinned; i++)
            {
                var r = items[i].Icon;
                int mid = Vertical ? r.Y + r.Height / 2 : r.X + r.Width / 2;
                int d = Math.Abs(mid - at);
                if (d < bestD) { bestD = d; best = i; }
            }
            int now = items.IndexOf(pressed);
            if (best != now && best >= 0 && best < pinned) { items.RemoveAt(now); items.Insert(best, pressed); }
        }
        if (ghost == null) { ghost = new DockGhost(); }
        ghost.ShowAt(Tiles.Get(pressed.Path, PictureSize()), icon, c, dragOut, scale);
        Render();
    }

    void Drop()
    {
        dragging = false;
        if (ghost != null) { ghost.Hide(); }
        var it = pressed;
        pressed = null;
        if (it == null) { return; }
        if (dragOut) { SavePins(items.Where(x => x.Pinned && x != it).Select(x => x.Path).ToList()); }
        else { SavePins(items.Where(x => x.Pinned).Select(x => x.Path).ToList()); }
        dragOut = false;
        if (autoHide) { hideSoon.Start(); }
    }

    // ---- opening apps; it bounces until it is open
    void Open(DockItem it)
    {
        // System Settings in the Dock is JanOS Settings (unless Windows Settings is chosen in General); with a red
        // number on it, it opens at what the newest notice is about
        if (it.Path == DockList.SettingsApp && WinSettings.On)
        {
            SettingsWindow.Show(NoticeBoard.UnreadPage ?? "general", scale);
            return;
        }
        string kind = Tiles.Kind(it.Path);
        if (FilesWindow.On && kind == "files") { FilesWindow.Bring(scale); SoonRefresh(); return; }
        if (FilesWindow.On && kind == "downloads") { FilesWindow.Open(FilesWindow.Downloads, scale); SoonRefresh(); return; }
        if (FilesWindow.On && kind == "trash") { FilesWindow.Open("trash", scale); SoonRefresh(); return; }
        if (it.Path.StartsWith("janos:", StringComparison.OrdinalIgnoreCase)) { Apps.Open(it.Path); return; }
        if (it.Exe != null)
        {
            var w = Apps.Windows().FirstOrDefault(x => x.Key.Equals(it.Exe, StringComparison.OrdinalIgnoreCase));
            if (w.Value != IntPtr.Zero) { Apps.Bring(w.Value); return; }
        }
        Apps.Open(it.Path);
        SoonRefresh();
        if (bounce && !it.End && !Motion.Reduced)
        {
            bouncing = it;
            bounceStart = Environment.TickCount;
            Motion.Run(() =>
            {
                int ms = Environment.TickCount - bounceStart;
                bool more = bouncing == it && ms < 2560 && !(it.Running && ms > 640);
                if (!more && bouncing == it) { bouncing = null; }
                Render();
                return more;
            });
        }
    }

    void ItemMenu(DockItem it, Point at)
    {
        var m = Menus.New();
        Menus.Add(m, "Open", () => Open(it));
        var dir = edge == "left" ? ToolStripDropDownDirection.Right : edge == "right" ? ToolStripDropDownDirection.Left : ToolStripDropDownDirection.AboveRight;
        if (edge == "left") { at = PointToScreen(new Point(body.Right, it.Bounds.Top)); }
        else if (edge == "right") { at = PointToScreen(new Point(body.Left, it.Bounds.Top)); }
        else { at = PointToScreen(new Point(it.Bounds.Left, body.Top)); }
        if (it.End)
        {
            if (it.Path == Trash)
            {
                Menus.Add(m, "Empty Trash\u2026", () => { Native.SHEmptyRecycleBin(Handle, null, 0); trashCount = -1; TrashChanged(); Icons.Forget(Trash); Render(); });
            }
            Menus.Line(m);
            Menus.Add(m, "Hide Downloads and Trash", () => Prefs.Set("dock_ends", "0"));
        }
        else
        {
            if (FilesWindow.On && Tiles.Kind(it.Path) == "files")
            {
                Menus.Add(m, "New Files Window", () => { FilesWindow.Open("home", scale); SoonRefresh(); });
                Menus.Add(m, "File Explorer", () => Apps.Open(Apps.Explorer));
            }
            if (it.Running && it.Exe != null)
            {
                Menus.Add(m, "Quit", () =>
                {
                    foreach (var w in Apps.Windows().Where(x => x.Key.Equals(it.Exe, StringComparison.OrdinalIgnoreCase)))
                    {
                        Native.PostMessage(w.Value, 0x10, IntPtr.Zero, IntPtr.Zero);
                    }
                    SoonRefresh();
                });
            }
            Menus.Line(m);
            if (it.Pinned) { Menus.Add(m, "Remove from Dock", () => SavePins(items.Where(x => x.Pinned && x != it).Select(x => x.Path).ToList())); }
            else { Menus.Add(m, "Keep in Dock", () => SavePins(items.Where(x => x.Pinned).Select(x => x.Path).Concat(new[] { it.Path }).ToList())); }
            if (it.Recent) { Menus.Add(m, "Remove from Recent", () => { recent.RemoveAll(r => r.Equals(it.Exe, StringComparison.OrdinalIgnoreCase)); SaveRecent(); CheckApps(true); }); }
            Menus.Add(m, "Edit the Dock list\u2026", () => Apps.Open("notepad.exe", "\"" + DockList.FilePath + "\""));
        }
        Menus.Line(m);
        Menus.Add(m, autoHide ? "Turn Hiding Off" : "Turn Hiding On", () => Prefs.Set("dock_autohide", autoHide ? "0" : "1"));
        Menus.Add(m, magnify > 0 ? "Turn Magnification Off" : "Turn Magnification On", () => Prefs.Set("dock_magnify", magnify > 0 ? "0" : Math.Max(Choice("dock_size", 48, 28, 96) + 32, 80).ToString(CultureInfo.InvariantCulture)));
        Menus.Add(m, "Dock Settings\u2026", () => SettingsWindow.Show("dock", scale));
        menuOpen = true;
        hideSoon.Stop();
        m.Closed += (s, e) => { menuOpen = false; if (autoHide) { hideSoon.Start(); } BeginInvoke(new Action(m.Dispose)); };
        Native.SetForegroundWindow(Handle);
        m.Show(at, dir);
    }

    void SavePins(List<string> paths)
    {
        DockList.Save(paths);
        LoadPinned();
        CheckApps(true);
    }
}

// The icon under the pointer while it is dragged off the Dock, with "Remove" when letting go would remove it.
class DockGhost : Form
{
    public DockGhost()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
    }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8 | 0x20; return cp; } }   // layered, tool, no activation, topmost, click-through
    protected override bool ShowWithoutActivation { get { return true; } }

    public void ShowAt(Bitmap picture, int size, Point pointer, bool remove, float scale)
    {
        int tag = (int)Math.Round(26 * scale);
        using (var font = new Font("Segoe UI", 9f, FontStyle.Bold))
        using (var bmp = new Bitmap(size + (int)(80 * scale), size + tag + (int)(8 * scale), PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                int x = (bmp.Width - size) / 2;
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(new ColorMatrix { Matrix33 = remove ? 0.6f : 0.9f });
                    g.DrawImage(picture, new Rectangle(x, 0, size, size), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel, ia);
                }
                if (remove)
                {
                    var r = new RectangleF((bmp.Width - 70 * scale) / 2, size + 6 * scale, 70 * scale, tag - 4 * scale);
                    using (var path = Theme.Round(r, r.Height / 2))
                    using (var b = new SolidBrush(Color.FromArgb(230, 40, 40, 44))) { g.FillPath(b, path); }
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) { g.DrawString("Remove", font, Brushes.White, r, sf); }
                }
            }
            if (!Visible) { Show(); }
            Layered.Apply(this, bmp, new Point(pointer.X - bmp.Width / 2, pointer.Y - size / 2));
        }
    }
}

// ---------------------------------------------------------------- the Windows key
// Pressed and let go alone, the Windows key opens the Apps grid instead of Windows' Start. With another key it is
// Windows' own shortcut as always (Windows+L, Windows+V...), except Windows+Tab (Overview) and Windows+E (Files).
// It looks only at whether the Windows key is held and whether another key came with it: no key is kept, written down
// or sent anywhere. It runs on a thread of its own, so a busy window never slows the keyboard down.
// Limit: while an administrator's app is in front Windows shows its keys to no normal program; Start opens there.
static class WinKey
{
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct KEY { public uint Vk, Scan, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    static readonly UIntPtr Mine = new UIntPtr(0x4A4F5331);   // marks the keys JanOS sends itself
    static readonly HookProc proc = OnKey;
    static IntPtr hook;
    static Control ui;
    static bool down, used, took;
    static uint taken;       // Tab or E, until it goes up again: a held key repeats, and counts once
    static volatile bool apps, overview, files;
    public static Action Apps, Overview, Files;

    public static void Start(Control window)
    {
        ui = window;
        Choices();
        var t = new Thread(() =>
        {
            hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) { Log.Write("the Windows key stays Windows' own: error " + Marshal.GetLastWin32Error()); return; }
            Application.ApplicationExit += (s, e) => Stop();
            Application.Run();
        });
        t.IsBackground = true;
        t.Priority = ThreadPriority.AboveNormal;
        t.Name = "Windows key";
        t.Start();
    }

    public static void Stop() { var h = hook; hook = IntPtr.Zero; if (h != IntPtr.Zero) { UnhookWindowsHookEx(h); } }

    // read when the settings change, never while a key is pressed
    public static void Choices()
    {
        apps = !Prefs.Get("win_key", "apps").Equals("start", StringComparison.OrdinalIgnoreCase);
        overview = Prefs.Get("overview_key", "1") != "0";
        files = FilesWindow.On;
    }

    // Windows gives the keyboard only to a program that had the last input, and a pointer in a hot corner does not
    // count: a key that does nothing, sent by JanOS, does
    public static void Front(IntPtr window)
    {
        Native.SetForegroundWindow(window);
        if (Native.GetForegroundWindow() == window) { return; }
        Send(0xE8, 0);
        Send(0xE8, 2);
        Native.SetForegroundWindow(window);
    }

    static bool Held(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
    static void Send(byte vk, uint flags) { Native.keybd_event(vk, 0, flags, Mine); }
    static void Tell(Action a) { if (a != null) { try { ui.BeginInvoke(a); } catch (Exception) { } } }

    static IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code == 0)
        {
            var k = (KEY)Marshal.PtrToStructure(l, typeof(KEY));
            if (k.Extra != Mine && Handle(k, w.ToInt32())) { return new IntPtr(1); }
        }
        return CallNextHookEx(hook, code, w, l);
    }

    // true: the key goes no further
    static bool Handle(KEY k, int message)
    {
        bool press = message == 0x100 || message == 0x104, win = k.Vk == 0x5B || k.Vk == 0x5C;
        if (win && press)
        {
            // a new press (its release can be missed, as when Windows+L locks the screen), not the repeat of a held key
            if (!down || !Held((int)k.Vk)) { down = true; took = false; used = Held(0x10) || Held(0x11) || Held(0x12); }
            return false;
        }
        if (win)
        {
            bool alone = down && !used && apps, hide = alone || (down && took);
            down = false;
            if (!hide) { return false; }
            // Windows opens Start when the key goes up with nothing pressed in between: a key that does nothing comes first
            Send(0xE8, 0);
            Send(0xE8, 2);
            Send((byte)k.Vk, 1 | 2);
            if (alone) { Tell(Apps); }
            return true;
        }
        if (!press) { if (k.Vk == taken) { taken = 0; } return false; }
        if (!down) { return false; }
        used = true;
        if (k.Vk == taken) { return true; }
        bool plain = !Held(0x10) && !Held(0x11) && !Held(0x12);
        if (plain && k.Vk == 0x09 && overview) { took = true; taken = k.Vk; Tell(Overview); return true; }
        if (plain && k.Vk == 0x45 && files) { took = true; taken = k.Vk; Tell(Files); return true; }
        return false;
    }
}

// ---------------------------------------------------------------- the Apps grid
// All apps on the whole screen, over the blurred wallpaper: the Windows key, or Apps in the Dock. Type to find one,
// wheel, arrows or drag for the next page, Enter or a click opens. Windows' own tools are together in one folder.
class AppsGrid : Form
{
    public const int IconSize = 76;
    static AppsGrid current;
    public static bool IsOpen { get { return current != null && current.Visible; } }

    class Cell { public string Name, Id, Target; public List<Cell> Inside; }
    readonly float scale;
    readonly TextField find = new TextField();
    readonly Font nameFont, findFont, headFont;
    readonly Anim show = new Anim(0), slide = new Anim(0);
    readonly System.Windows.Forms.Timer blink = new System.Windows.Forms.Timer { Interval = 530 };
    List<Cell> all = new List<Cell>(), cells = new List<Cell>();
    readonly List<KeyValuePair<Rectangle, int>> spots = new List<KeyValuePair<Rectangle, int>>();
    Cell folder;
    Bitmap back;
    Rectangle findBox, panel;
    int page, selected = -1, cols = 7, rows = 5, cellW, cellH, lastWheel;
    Rectangle on;       // the screen it is open on: the one with the pointer
    Point area;
    bool caretOn = true, closing, menuOpen;
    Point pressAt;
    bool pressed, dragged;
    int dragX;

    int S(float v) { return (int)Math.Round(v * scale); }
    int PerPage { get { return Math.Max(1, cols * rows); } }
    int Pages { get { return Math.Max(1, (Cells.Count + PerPage - 1) / PerPage); } }
    List<Cell> Cells { get { return folder != null ? folder.Inside : cells; } }

    public static void Toggle(float scale)
    {
        if (IsOpen && !current.closing) { current.Dismiss(); return; }
        if (OverviewWindow.IsOpen) { OverviewWindow.CloseNow(); }
        if (current == null || current.IsDisposed) { current = new AppsGrid(scale); }
        current.Open("");
    }

    // the pictures of all apps are made in the background once, a little after sign-in, so the first opening shows them
    public static void Warm(float scale)
    {
        int size = (int)Math.Round(IconSize * scale);
        Action all = null;
        all = () =>
        {
            AppIndex.Loaded -= all;
            foreach (var a in AppIndex.All) { Tiles.Later(a.Id, size, null); }
        };
        AppIndex.Loaded += all;
    }

    // for pictures of a hidden preview
    public static void Test(string text, float scale) { current = new AppsGrid(scale); current.Open(text); }
    public static bool Picture(string file)
    {
        if (!IsOpen) { return false; }
        // every picture first, then the drawing
        foreach (var c in current.Cells.Take(current.PerPage)) { if (c.Inside == null) { Tiles.Get(c.Id, current.S(IconSize)); } else { foreach (var i in c.Inside.Take(9)) { Tiles.Get(i.Id, current.S(IconSize)); } } }
        using (var img = new Bitmap(current.Width, current.Height)) { current.DrawToBitmap(img, new Rectangle(Point.Empty, img.Size)); img.Save(file, ImageFormat.Png); }
        return true;
    }

    AppsGrid(float scale)
    {
        this.scale = scale;
        Text = "JanOS Apps";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        nameFont = new Font("Segoe UI", S(13.5f), GraphicsUnit.Pixel);
        findFont = new Font("Segoe UI", S(15), GraphicsUnit.Pixel);
        headFont = new Font("Segoe UI Semibold", S(24), GraphicsUnit.Pixel);
        find.Changed += () => { folder = null; Fill(); };
        blink.Tick += (s, e) => { caretOn = !caretOn; Invalidate(findBox); };
        AppIndex.Loaded += () => { try { BeginInvoke(new Action(() => { if (Visible) { ReadApps(); Fill(); } })); } catch (Exception) { } };
        Deactivate += (s, e) => { if (!menuOpen && !Program.Hidden) { Dismiss(); } };
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } }   // tool window: not in Alt+Tab
    protected override bool ShowWithoutActivation { get { return Program.Hidden; } }

    void Open(string text)
    {
        closing = false;
        folder = null;
        page = 0;
        slide.Set(0);
        var screen = on = Displays.Here;
        Bounds = Program.Hidden ? new Rectangle(-32000, -32000, screen.Width, screen.Height) : screen;
        if (back != null) { back.Dispose(); }
        back = Wallpaper.Backdrop(screen, Color.FromArgb(Theme.Dark ? 110 : 70, 0, 0, 0));
        AppIndex.Refresh();
        ReadApps();
        Measure();
        find.Set(text);
        Fill();
        show.Set(0);
        Opacity = Motion.Reduced ? 1 : 0.01;
        if (!Visible) { Show(); }
        if (Program.Hidden) { show.Set(1); return; }
        Activate();
        WinKey.Front(Handle);
        if (DockBar.Current != null) { DockBar.Current.Raise(); }
        blink.Start();
        show.Go(1, 190);
        Motion.Run(Step);
    }

    bool Step()
    {
        if (IsDisposed || !Visible) { return false; }
        double v = Motion.Clamp(show.Value);
        Opacity = Math.Max(0.01, v);
        Invalidate();
        if (closing && !show.Moving) { Hide(); LetGo(); return false; }
        return show.Moving || slide.Moving;
    }

    public static void CloseNow() { if (IsOpen) { current.blink.Stop(); current.Hide(); current.LetGo(); } }

    public void Dismiss()
    {
        if (!Visible || closing) { return; }
        blink.Stop();
        closing = true;
        if (show.Go(0, 150)) { Motion.Run(Step); } else { Hide(); LetGo(); }
    }

    // the full-screen picture is not kept while the grid is closed
    void LetGo() { closing = false; if (back != null) { back.Dispose(); back = null; } }

    void ReadApps()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string[] papers = { ".html", ".htm", ".url", ".txt", ".pdf", ".rtf", ".chm", ".cmd" };
        var list = new List<Cell> { new Cell { Name = "Files", Id = Apps.Explorer, Target = Apps.Explorer }, new Cell { Name = "JanOS Settings", Id = DockList.SettingsApp }, new Cell { Name = "Overview", Id = "janos:overview" } };
        var tools = new List<Cell>();
        foreach (var e in AppIndex.All.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            string bare = e.Id.Substring(e.Id.IndexOf('\\') + 1), target = e.Target ?? "";
            // manuals, web links and scripts in the Start menu are not apps
            if (bare.StartsWith("http", StringComparison.OrdinalIgnoreCase) || papers.Any(p => bare.EndsWith(p, StringComparison.OrdinalIgnoreCase) || target.EndsWith(p, StringComparison.OrdinalIgnoreCase))) { continue; }
            if (target.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { continue; }
            string kind = Tiles.Kind(e.Id);
            if (kind == "settings" || (kind == "files" && FilesWindow.On)) { continue; }
            var c = new Cell { Name = e.Name, Id = e.Id, Target = target };
            bool tool = target.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || bare.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase) && bare.IndexOf('!') < 0;
            (tool ? tools : list).Add(c);
        }
        if (tools.Count > 0) { list.Add(new Cell { Name = "Windows Tools", Inside = tools }); }
        all = list;
    }

    void Fill()
    {
        string q = find.Text.Trim();
        page = 0;
        slide.Set(0);
        if (q.Length == 0) { cells = all; selected = -1; }
        else
        {
            cells = all.SelectMany(c => c.Inside ?? new List<Cell> { c }).Select(c => new { c, s = SearchBox.Score(c.Name, q) }).Where(x => x.s > 0)
                .OrderByDescending(x => x.s).ThenBy(x => x.c.Name.Length).Select(x => x.c).ToList();
            selected = cells.Count > 0 ? 0 : -1;
        }
        Invalidate();
    }

    void Measure()
    {
        int w = Width, h = Height, top = S(120), bottom = h - (DockBar.Current != null ? DockBar.Current.RoomOn(on) : S(80)) - S(46);
        findBox = new Rectangle((w - S(260)) / 2, S(56), S(260), S(34));
        cols = Math.Max(4, Math.Min(7, (w - S(120)) / S(150)));
        rows = Math.Max(2, Math.Min(5, (bottom - top) / S(128)));
        cellW = Math.Min(S(190), (w - S(160)) / cols);
        cellH = Math.Min(S(166), (bottom - top) / rows);
        area = new Point((w - cellW * cols) / 2, top + (bottom - top - cellH * rows) / 2);
        panel = new Rectangle(area.X - S(20), area.Y - S(6), cellW * cols + S(40), cellH * rows + S(12));
    }

    // ---- drawing
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (back != null) { g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(back, 0, 0); g.CompositingMode = CompositingMode.SourceOver; } else { g.Clear(Color.Black); }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using (var p = Theme.Round(findBox, S(9))) using (var b = new SolidBrush(Color.FromArgb(46, 255, 255, 255))) using (var pen = new Pen(Color.FromArgb(60, 255, 255, 255))) { g.FillPath(b, p); g.DrawPath(pen, p); }
        Program.DrawMagnifier(g, new Rectangle(findBox.X + S(11), findBox.Y + S(10), S(14), S(14)), Color.FromArgb(200, 255, 255, 255), scale);
        find.Draw(g, findFont, Color.White, Color.FromArgb(170, 255, 255, 255), new RectangleF(findBox.X + S(33), findBox.Y, findBox.Width - S(44), findBox.Height), "Search", caretOn && find.Text.Length > 0);
        if (!e.ClipRectangle.IntersectsWith(new Rectangle(0, findBox.Bottom + 1, Width, Height))) { return; }   // only the caret blinks

        spots.Clear();
        double v = Motion.Clamp(show.Value);
        var state = g.Save();
        if (v < 1)
        {
            // the icons come from a little nearer, as the whole grid fades in
            float z = (float)(1.12 - 0.12 * v);
            g.TranslateTransform(Width / 2f, Height / 2f);
            g.ScaleTransform(z, z);
            g.TranslateTransform(-Width / 2f, -Height / 2f);
        }
        if (folder != null)
        {
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center }) { g.DrawString(folder.Name, headFont, Brushes.White, new RectangleF(0, panel.Y - S(2), Width, S(36)), fmt); }
        }
        if (Cells.Count == 0)
        {
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center })
            using (var b = new SolidBrush(Color.FromArgb(190, 255, 255, 255))) { g.DrawString(AppIndex.All.Count == 0 ? "Reading the apps\u2026" : "No apps with that name", findFont, b, new RectangleF(0, Height * 0.42f, Width, S(40)), fmt); }
        }
        float x = -slide.Value * Width + dragX;
        for (int p = 0; p < Pages; p++)
        {
            float px = p * Width + x;
            if (px > -Width + 2 && px < Width - 2) { DrawPage(g, p, (int)Math.Round(px)); }
        }
        g.Restore(state);
        // one dot for each page
        if (Pages > 1)
        {
            int gap = S(18), dx = (Width - (Pages - 1) * gap) / 2, y = area.Y + cellH * rows + S(20);
            for (int p = 0; p < Pages; p++) { using (var b = new SolidBrush(Color.FromArgb(p == page ? 235 : 90, 255, 255, 255))) { g.FillEllipse(b, dx + p * gap - S(4), y - S(4), S(8), S(8)); } }
        }
    }

    void DrawPage(Graphics g, int p, int dx)
    {
        int ic = S(IconSize);
        int push = folder != null ? S(22) : 0;
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
        using (var shadow = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
        {
            for (int i = p * PerPage; i < Math.Min(Cells.Count, (p + 1) * PerPage); i++)
            {
                int n = i - p * PerPage;
                var cell = new Rectangle(area.X + dx + (n % cols) * cellW, area.Y + push + (n / cols) * cellH, cellW, cellH);
                var c = Cells[i];
                var at = new Rectangle(cell.X + (cellW - ic) / 2, cell.Y + (cellH - ic - S(30)) / 2, ic, ic);
                if (i == selected) { using (var path = Theme.Round(Rectangle.Inflate(at, S(12), S(9)), S(18))) using (var b = new SolidBrush(Color.FromArgb(44, 255, 255, 255))) { g.FillPath(b, path); } }
                if (c.Inside != null) { DrawFolder(g, c, at); } else { DrawIcon(g, c.Id, ic, at); }
                var label = new RectangleF(cell.X + S(4), at.Bottom + S(9), cellW - S(8), S(22));
                g.DrawString(c.Name, nameFont, shadow, new RectangleF(label.X, label.Y + 1, label.Width, label.Height), fmt);
                g.DrawString(c.Name, nameFont, Brushes.White, label, fmt);
                if (p == page) { spots.Add(new KeyValuePair<Rectangle, int>(Rectangle.FromLTRB(cell.X + S(14), at.Y - S(8), cell.Right - S(14), (int)label.Bottom), i)); }
            }
        }
    }

    // the picture when it is ready; until then a plain tile, and it is made in the background
    void DrawIcon(Graphics g, string id, int size, Rectangle at)
    {
        var b = Tiles.Ready(id, size);
        if (b != null) { if (at.Width == b.Width) { g.DrawImage(b, at); } else { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(b, at); } return; }
        using (var path = Theme.Squircle(Rectangle.Inflate(at, -at.Width / 20, -at.Width / 20))) using (var w = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) { g.FillPath(w, path); }
        Tiles.Later(id, size, () => { try { BeginInvoke(new Action(() => { if (Visible) { Invalidate(); } })); } catch (Exception) { } });
    }

    void DrawFolder(Graphics g, Cell c, Rectangle at)
    {
        using (var path = Theme.Squircle(Rectangle.Inflate(at, -at.Width / 24, -at.Width / 24))) using (var b = new SolidBrush(Color.FromArgb(70, 255, 255, 255))) { g.FillPath(b, path); }
        int s = at.Width * 21 / 100, gap = at.Width * 5 / 100, x0 = at.X + (at.Width - s * 3 - gap * 2) / 2, y0 = at.Y + (at.Height - s * 3 - gap * 2) / 2;
        for (int i = 0; i < Math.Min(9, c.Inside.Count); i++) { DrawIcon(g, c.Inside[i].Id, S(IconSize), new Rectangle(x0 + (i % 3) * (s + gap), y0 + (i / 3) * (s + gap), s, s)); }
    }

    // ---- moving about
    void GoPage(int p)
    {
        p = Math.Max(0, Math.Min(Pages - 1, p));
        page = p;
        slide.Go(p, 260);
        Motion.Run(Step);
        Invalidate();
    }

    void Choose(int i)
    {
        if (Cells.Count == 0) { return; }
        selected = Math.Max(0, Math.Min(Cells.Count - 1, i));
        if (selected / PerPage != page) { GoPage(selected / PerPage); }
        Invalidate();
    }

    void Run(int i)
    {
        if (i < 0 || i >= Cells.Count) { return; }
        var c = Cells[i];
        if (c.Inside != null) { folder = c; page = 0; slide.Set(0); selected = -1; Invalidate(); return; }
        Dismiss();
        Start(c);
    }

    void Start(Cell c)
    {
        string kind = Tiles.Kind(c.Id);
        if (kind == "files" && FilesWindow.On) { FilesWindow.Bring(scale); }
        else if (kind == "settings") { SettingsWindow.Show("general", scale); }
        else { Apps.Open(c.Id); }
        if (DockBar.Current != null) { DockBar.Current.SoonRefresh(); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys code = keyData & Keys.KeyCode;
        if (code == Keys.Escape) { if (find.Text.Length > 0) { find.Set(""); } else if (folder != null) { folder = null; page = 0; slide.Set(0); Invalidate(); } else { Dismiss(); } return true; }
        if (code == Keys.Enter) { Run(selected < 0 && find.Text.Length > 0 ? 0 : selected); return true; }
        if (code == Keys.PageDown || (code == Keys.Right && (keyData & Keys.Control) != 0)) { GoPage(page + 1); return true; }
        if (code == Keys.PageUp || (code == Keys.Left && (keyData & Keys.Control) != 0)) { GoPage(page - 1); return true; }
        if (code == Keys.Down) { Choose(selected < 0 ? page * PerPage : selected + cols); return true; }
        if (code == Keys.Up) { Choose(selected < 0 ? page * PerPage : selected - cols); return true; }
        if (code == Keys.Tab) { Choose(selected < 0 ? page * PerPage : selected + ((keyData & Keys.Shift) != 0 ? -1 : 1)); return true; }
        if (code == Keys.Right && (find.Text.Length == 0 || find.Caret == find.Text.Length)) { Choose(selected < 0 ? page * PerPage : selected + 1); return true; }
        if (code == Keys.Left && (find.Text.Length == 0 || find.Caret == 0)) { Choose(selected < 0 ? page * PerPage : selected - 1); return true; }
        if (find.Key(keyData)) { caretOn = true; Invalidate(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (find.Char(e.KeyChar)) { caretOn = true; e.Handled = true; }
        base.OnKeyPress(e);
    }

    int At(Point p) { foreach (var s in spots) { if (s.Key.Contains(p)) { return s.Value; } } return -1; }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { pressed = true; dragged = false; pressAt = e.Location; } }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (pressed)
        {
            if (!dragged && Math.Abs(e.X - pressAt.X) > S(12) && Pages > 1) { dragged = true; }
            if (dragged) { dragX = e.X - pressAt.X; Invalidate(); }
            return;
        }
        int i = At(e.Location);
        if (i >= 0 && i != selected) { selected = i; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) { int r = At(e.Location); if (r >= 0 && Cells[r].Inside == null) { CellMenu(Cells[r], e.Location); } return; }
        if (e.Button != MouseButtons.Left || !pressed) { return; }
        pressed = false;
        if (dragged)
        {
            // let go: the nearest page, or the next one after a clear push
            float now = slide.Value - dragX / (float)Width;
            int to = dragX < -Width / 8 ? page + 1 : (dragX > Width / 8 ? page - 1 : page);
            dragX = 0;
            dragged = false;
            slide.Set(now);
            GoPage(to);
            return;
        }
        int i = At(e.Location);
        if (i >= 0) { Run(i); return; }
        if (findBox.Contains(e.Location)) { return; }
        if (folder != null) { folder = null; page = 0; slide.Set(0); selected = -1; Invalidate(); return; }
        Dismiss();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Environment.TickCount - lastWheel < 260) { return; }   // a touchpad sends many small turns for one swipe
        lastWheel = Environment.TickCount;
        GoPage(page - Math.Sign(e.Delta));
    }

    void CellMenu(Cell c, Point at)
    {
        var m = Menus.New();
        Menus.Add(m, "Open", () => { Dismiss(); Start(c); });
        bool exe = c.Target != null && c.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(c.Target);
        if (exe && c.Id != Apps.Explorer)
        {
            Menus.Add(m, "Open as Administrator\u2026", () =>
            {
                Dismiss();
                try { Process.Start(new ProcessStartInfo(c.Target) { UseShellExecute = true, Verb = "runas" }); }
                catch (System.ComponentModel.Win32Exception) { }   // the question was answered No
            });
            Menus.Add(m, "Show in Files", () => { Dismiss(); FilesWindow.Reveal(c.Target); });
        }
        Menus.Line(m);
        var dock = DockBar.Current;
        if (dock != null)
        {
            if (dock.Keeps(c.Id)) { Menus.Add(m, "Remove from Dock", () => dock.Keep(c.Id, false)); }
            else { Menus.Add(m, "Keep in Dock", () => dock.Keep(c.Id, true)); }
        }
        Menus.Add(m, "Uninstall Apps\u2026", () => { Dismiss(); SettingsWindow.Show("apps", scale); });
        menuOpen = true;
        m.Closed += (s, e) => { menuOpen = false; BeginInvoke(new Action(m.Dispose)); };
        m.Show(this, at);
    }
}

// ---------------------------------------------------------------- Overview
// Every open window side by side, as live pictures by Windows' compositor (DWM): click one to go to it. Windows+Tab,
// the app menu, the Apps grid or a hot corner. At the top: Windows' desktops, read from Windows' own list; going to
// one presses Windows+Ctrl+arrows, the only way Windows offers.
class OverviewWindow : Form
{
    static OverviewWindow current;
    public static bool IsOpen { get { return current != null && current.Visible; } }
    class Win { public IntPtr Handle, Thumb; public string Title, Key; public Rectangle From, To, Crop; }
    readonly float scale;
    readonly Font font, small;
    readonly List<Win> wins = new List<Win>();
    readonly List<KeyValuePair<Rectangle, Action>> hot = new List<KeyValuePair<Rectangle, Action>>();
    readonly Anim show = new Anim(0);
    Bitmap back;
    int hover = -1, desktops = 1, desktop;
    Action after;
    bool closing;

    int S(float v) { return (int)Math.Round(v * scale); }

    public static void Toggle(float scale)
    {
        if (IsOpen) { current.Dismiss(null); return; }
        if (current == null || current.IsDisposed) { current = new OverviewWindow(scale); }
        current.Open();
    }
    public static void CloseNow() { if (IsOpen) { current.Finish(); } }

    public static bool Picture(string file)
    {
        if (!IsOpen) { return false; }
        using (var img = new Bitmap(current.Width, current.Height)) { current.DrawToBitmap(img, new Rectangle(Point.Empty, img.Size)); img.Save(file, ImageFormat.Png); }
        return true;
    }

    OverviewWindow(float scale)
    {
        this.scale = scale;
        Text = "JanOS Overview";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        font = new Font("Segoe UI", S(14), GraphicsUnit.Pixel);
        small = new Font("Segoe UI Semibold", S(12.5f), GraphicsUnit.Pixel);
        Deactivate += (s, e) => { if (!closing && !Program.Hidden) { Finish(); } };
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } }
    protected override bool ShowWithoutActivation { get { return Program.Hidden; } }

    Rectangle on;       // the screen it is open on: the one with the pointer
    void Open()
    {
        closing = false;
        after = null;
        hover = -1;
        var screen = on = Displays.Here;
        Bounds = Program.Hidden ? new Rectangle(-32000, -32000, screen.Width, screen.Height) : screen;
        if (back != null) { back.Dispose(); }
        back = Wallpaper.Backdrop(screen, Color.FromArgb(70, 0, 0, 0));
        ReadDesktops();
        wins.Clear();
        foreach (var w in Apps.Windows())
        {
            if (Native.IsIconic(w.Value)) { continue; }
            Native.RECT r;
            if (!Native.GetWindowRect(w.Value, out r)) { continue; }
            var whole = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            Native.RECT f;
            // without the unseen border Windows 10 and 11 keep around a window
            var seen = Dwm.FrameBounds(w.Value, 9, out f, Marshal.SizeOf(typeof(Native.RECT))) == 0 ? Rectangle.FromLTRB(f.Left, f.Top, f.Right, f.Bottom) : whole;
            if (seen.Width < 40 || seen.Height < 40) { continue; }
            wins.Add(new Win { Handle = w.Value, Key = w.Key, Title = Apps.TitleOf(w.Value), From = new Rectangle(seen.X - screen.X, seen.Y - screen.Y, seen.Width, seen.Height),
                Crop = new Rectangle(seen.X - whole.X, seen.Y - whole.Y, seen.Width, seen.Height) });
        }
        Arrange();
        show.Set(0);
        if (!Visible) { Show(); }
        foreach (var w in Enumerable.Reverse(wins)) { IntPtr t; if (Genie.DwmRegisterThumbnail(Handle, w.Handle, out t) == 0) { w.Thumb = t; } }
        if (Program.Hidden) { show.Set(1); return; }
        Place();
        Activate();
        WinKey.Front(Handle);
        if (DockBar.Current != null) { DockBar.Current.Raise(); }
        show.Go(1, 260);
        Motion.Run(Step);
    }

    // rows of windows, all made smaller by the same amount: as many rows as let them be biggest
    void Arrange()
    {
        if (wins.Count == 0) { return; }
        int top = S(150), bottom = Height - (DockBar.Current != null ? DockBar.Current.RoomOn(on) : S(80)) - S(30), gapX = S(34), gapY = S(56);
        var room = new Rectangle(S(60), top, Width - S(120), Math.Max(S(100), bottom - top));
        var order = wins.OrderBy(w => w.From.X + w.From.Width / 2).ToList();
        double best = 0;
        List<List<Win>> layout = null;
        for (int n = 1; n <= Math.Min(6, order.Count); n++)
        {
            var lines = new List<List<Win>>();
            int per = (order.Count + n - 1) / n;
            for (int i = 0; i < order.Count; i += per) { lines.Add(order.Skip(i).Take(per).ToList()); }
            double k = 0.92;
            foreach (var line in lines) { k = Math.Min(k, (room.Width - (line.Count - 1) * gapX) / (double)line.Sum(w => w.From.Width)); }
            k = Math.Min(k, (room.Height - (lines.Count - 1) * gapY) / (double)lines.Sum(l => l.Max(w => w.From.Height)));
            if (k > best) { best = k; layout = lines; }
        }
        if (layout == null) { return; }
        int tall = (int)(layout.Sum(l => l.Max(w => w.From.Height)) * best) + (layout.Count - 1) * gapY;
        int y = room.Y + Math.Max(0, (room.Height - tall) / 2);
        foreach (var line in layout)
        {
            int lineH = (int)(line.Max(w => w.From.Height) * best), lineW = (int)(line.Sum(w => w.From.Width) * best) + (line.Count - 1) * gapX, x = room.X + (room.Width - lineW) / 2;
            foreach (var w in line)
            {
                int ww = (int)(w.From.Width * best), wh = (int)(w.From.Height * best);
                w.To = new Rectangle(x, y + (lineH - wh) / 2, ww, wh);
                x += ww + gapX;
            }
            y += lineH + gapY;
        }
    }

    Rectangle Now(Win w)
    {
        double v = Motion.Clamp(show.Value);
        return Rectangle.FromLTRB((int)Motion.Lerp(w.From.Left, w.To.Left, v), (int)Motion.Lerp(w.From.Top, w.To.Top, v), (int)Motion.Lerp(w.From.Right, w.To.Right, v), (int)Motion.Lerp(w.From.Bottom, w.To.Bottom, v));
    }

    void Place()
    {
        foreach (var w in wins)
        {
            if (w.Thumb == IntPtr.Zero) { continue; }
            var r = Now(w);
            var p = new Genie.THUMB
            {
                Flags = 1 | 2 | 4 | 8,
                Dest = new Native.RECT { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom },
                Source = new Native.RECT { Left = w.Crop.Left, Top = w.Crop.Top, Right = w.Crop.Right, Bottom = w.Crop.Bottom },
                Opacity = 255, Visible = 1
            };
            Genie.DwmUpdateThumbnailProperties(w.Thumb, ref p);
        }
    }

    bool Step()
    {
        if (!Visible) { return false; }
        Place();
        Invalidate();
        if (show.Moving) { return true; }
        if (closing) { Finish(); }
        return false;
    }

    // the windows go back to their places, then "then" runs
    void Dismiss(Action then)
    {
        if (closing) { return; }
        closing = true;
        after = then;
        if (show.Go(0, 200)) { Motion.Run(Step); } else { Finish(); }
    }

    void Finish()
    {
        closing = true;
        foreach (var w in wins) { if (w.Thumb != IntPtr.Zero) { Genie.DwmUnregisterThumbnail(w.Thumb); w.Thumb = IntPtr.Zero; } }
        var then = after;
        after = null;
        if (then != null) { then(); }     // while Overview is still in front: Windows then lets it choose the next window
        Hide();
        if (back != null) { back.Dispose(); back = null; }
        closing = false;
    }

    void ReadDesktops()
    {
        desktops = 1;
        desktop = 0;
        const string at = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
        var ids = Reg.Get(at, "VirtualDesktopIDs", null) as byte[];
        var now = Reg.Get(at, "CurrentVirtualDesktop", null) as byte[];
        if (ids == null || ids.Length < 16) { return; }
        desktops = Math.Min(12, ids.Length / 16);
        if (now == null || now.Length != 16) { return; }
        for (int i = 0; i < desktops; i++) { if (ids.Skip(i * 16).Take(16).SequenceEqual(now)) { desktop = i; } }
    }

    void GoDesktop(int n)
    {
        int steps = n - desktop;
        if (steps == 0) { Dismiss(null); return; }
        Finish();
        for (int i = 0; i < Math.Abs(steps); i++) { Apps.Keys(0x5B, 0x11, steps > 0 ? (byte)0x27 : (byte)0x25); }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (back != null) { g.DrawImageUnscaled(back, 0, 0); } else { g.Clear(Color.Black); }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        hot.Clear();
        double v = Motion.Clamp(show.Value);
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
        {
            // the desktops
            int tw = S(118), th = S(66), gap = S(18), x = (Width - desktops * tw - (desktops - 1) * gap) / 2, y = S(40) - (int)((1 - v) * S(130));
            var soft = Wallpaper.Soft(on);
            for (int i = 0; i < desktops; i++)
            {
                var r = new Rectangle(x + i * (tw + gap), y, tw, th);
                using (var p = Theme.Round(r, S(8)))
                using (var t = new TextureBrush(soft, WrapMode.TileFlipXY))
                using (var pen = new Pen(i == desktop ? Color.White : Color.FromArgb(70, 255, 255, 255), i == desktop ? S(2.4f) : 1))
                {
                    t.TranslateTransform(r.X, r.Y);
                    t.ScaleTransform(tw / (float)soft.Width, th / (float)soft.Height);
                    g.FillPath(t, p);
                    g.DrawPath(pen, p);
                }
                g.DrawString("Desktop " + (i + 1), small, Brushes.White, new RectangleF(r.X - S(10), r.Bottom + S(4), tw + S(20), S(20)), fmt);
                int n = i;
                hot.Add(new KeyValuePair<Rectangle, Action>(r, () => GoDesktop(n)));
            }
            var plus = new Rectangle(Width - S(78), y + th / 2 - S(17), S(34), S(34));
            using (var p = Theme.Round(plus, S(10))) using (var b = new SolidBrush(Color.FromArgb(56, 255, 255, 255))) { g.FillPath(b, p); }
            using (var pen = new Pen(Color.White, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                int cx = plus.X + plus.Width / 2, cy = plus.Y + plus.Height / 2;
                g.DrawLine(pen, cx - S(6), cy, cx + S(6), cy);
                g.DrawLine(pen, cx, cy - S(6), cx, cy + S(6));
            }
            hot.Add(new KeyValuePair<Rectangle, Action>(plus, () => { Finish(); Apps.Keys(0x5B, 0x11, 0x44); }));   // Windows+Ctrl+D: a new desktop

            if (wins.Count == 0) { g.DrawString("No open windows", font, Brushes.White, new RectangleF(0, Height * 0.42f, Width, S(40)), fmt); }
            for (int i = 0; i < wins.Count; i++)
            {
                var w = wins[i];
                var r = Now(w);
                if (w.Thumb == IntPtr.Zero || Program.Hidden) { using (var p = Theme.Round(r, S(8))) using (var b = new SolidBrush(Color.FromArgb(200, 60, 60, 66))) { g.FillPath(b, p); } }
                if (i == hover) { using (var p = Theme.Round(Rectangle.Inflate(r, S(5), S(5)), S(11))) using (var pen = new Pen(Theme.Accent, S(3.4f))) { g.DrawPath(pen, p); } }
                if (v < 0.6) { continue; }
                // the app's icon and the window's title, under it; a cross to close it while the pointer is there
                int ic = S(26);
                float most = Math.Max(S(90), Math.Min(S(300), r.Width - S(40)));
                float textW = Math.Min(most, g.MeasureString(w.Title, font, (int)most, fmt).Width + S(4));
                float left = r.X + (r.Width - textW - ic - S(6)) / 2f, ly = r.Bottom + S(8);
                g.DrawImage(Tiles.Get(w.Key, ic), new RectangleF(left, ly, ic, ic));
                g.DrawString(w.Title, font, Brushes.White, new RectangleF(left + ic + S(6), ly, textW, ic), fmt);
                if (i == hover)
                {
                    var x0 = new Rectangle((int)(left - S(28)), (int)ly + S(3), S(20), S(20));
                    using (var b = new SolidBrush(Color.FromArgb(255, 95, 87))) { g.FillEllipse(b, x0); }
                    using (var pen = new Pen(Color.FromArgb(150, 60, 0, 0), S(1.8f)))
                    {
                        g.DrawLine(pen, x0.X + S(6), x0.Y + S(6), x0.Right - S(6), x0.Bottom - S(6));
                        g.DrawLine(pen, x0.Right - S(6), x0.Y + S(6), x0.X + S(6), x0.Bottom - S(6));
                    }
                    var win = w;
                    hot.Add(new KeyValuePair<Rectangle, Action>(Rectangle.Inflate(x0, S(3), S(3)), () => CloseWindow(win)));
                }
            }
        }
    }

    void CloseWindow(Win w)
    {
        Native.PostMessage(w.Handle, 0x10, IntPtr.Zero, IntPtr.Zero);
        if (w.Thumb != IntPtr.Zero) { Genie.DwmUnregisterThumbnail(w.Thumb); }
        wins.Remove(w);
        hover = -1;
        Arrange();
        Place();
        Invalidate();
    }

    int At(Point p) { for (int i = 0; i < wins.Count; i++) { var r = Now(wins[i]); r.Height += S(40); r.Inflate(S(6), 0); if (r.Contains(p)) { return i; } } return -1; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = At(e.Location);
        if (i != hover) { hover = i; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (closing) { return; }
        int i = At(e.Location);
        if (e.Button == MouseButtons.Middle && i >= 0) { CloseWindow(wins[i]); return; }
        if (e.Button != MouseButtons.Left) { return; }
        foreach (var h in hot.ToList()) { if (h.Key.Contains(e.Location)) { h.Value(); return; } }
        if (i >= 0) { var to = wins[i].Handle; Dismiss(() => Apps.Bring(to)); } else { Dismiss(null); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys code = keyData & Keys.KeyCode;
        if (code == Keys.Escape) { Dismiss(null); return true; }
        if (code == Keys.Enter && hover >= 0) { var to = wins[hover].Handle; Dismiss(() => Apps.Bring(to)); return true; }
        if ((code == Keys.Right || code == Keys.Down || code == Keys.Tab) && wins.Count > 0) { hover = (hover + 1) % wins.Count; Invalidate(); return true; }
        if ((code == Keys.Left || code == Keys.Up) && wins.Count > 0) { hover = (hover + wins.Count * 2 - 1) % wins.Count; Invalidate(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

static class Dwm
{
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] public static extern int FrameBounds(IntPtr h, int attr, out Native.RECT value, int size);
}

// ---------------------------------------------------------------- hot corners
// The pointer pushed into a corner of a screen (where no other screen goes on) does what is chosen for it. Each corner that is on is a tiny
// see-through window Windows tells about the pointer, so nothing is checked on a timer. All are off at first.
class HotCorner : Form
{
    static readonly List<HotCorner> corners = new List<HotCorner>();
    public static readonly string[] Keys = { "corner_tl", "corner_tr", "corner_bl", "corner_br" };
    public static readonly string[] Names = { "Top left", "Top right", "Bottom left", "Bottom right" };
    public static readonly string[] Acts = { "", "apps", "overview", "desktop", "notices", "search", "lock", "display" };
    public static readonly string[] ActNames = { "Off", "Apps", "Overview", "Show the desktop", "Notification Center", "Search or Ask", "Lock Screen", "Turn the display off" };
    readonly string act;
    Rectangle screen;
    bool inside;

    public static void Set()
    {
        foreach (var c in corners) { c.Dispose(); }
        corners.Clear();
        var all = Displays.All;
        foreach (var s in all) for (int i = 0; i < 4; i++)
        {
            string a = Prefs.Get(Keys[i], "").ToLowerInvariant();
            if (a.Length == 0 || !Acts.Contains(a) || !Displays.Corner(all, s, i)) { continue; }
            var c = new HotCorner(a) { screen = s };
            corners.Add(c);
            c.Show();
            using (var b = new Bitmap(3, 3, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(b)) { g.Clear(Color.FromArgb(1, 0, 0, 0)); }
                Layered.Apply(c, b, new Point(i % 2 == 0 ? s.Left : s.Right - 3, i < 2 ? s.Top : s.Bottom - 3));
            }
        }
    }

    public static void FullScreen(bool full) { foreach (var c in corners) { c.Visible = !full; } }
    public static void HideCovered() { foreach (var c in corners) { c.Visible = !Displays.Covered(c.screen); } }

    HotCorner(string act)
    {
        this.act = act;
        Text = "JanOS Hot Corner";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8; return cp; } }
    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (inside || Control.MouseButtons != MouseButtons.None) { return; }   // once for each visit, and not while something is dragged there
        inside = true;
        Program.Part(act);
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); inside = false; }
}

// ---------------------------------------------------------------- file work, done by Windows' own shell
// Copy, move, rename and delete the way File Explorer does them: with Windows' progress window, its questions when a
// name is taken, and the Trash (Recycle Bin). Each runs on its own thread, so the window stays free.
static class FileWork
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OP64 { public IntPtr Owner; public uint Func; public IntPtr From, To; public ushort Flags; public int Aborted; public IntPtr Names, Title; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct OP32 { public IntPtr Owner; public uint Func; public IntPtr From, To; public ushort Flags; public int Aborted; public IntPtr Names, Title; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] static extern int Do64(ref OP64 op);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] static extern int Do32(ref OP32 op);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool SHObjectProperties(IntPtr owner, uint kind, string path, string page);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] public static extern int StrCmpLogicalW(string a, string b);

    const uint Move = 1, Copy = 2, Delete = 3, Rename = 4;
    const ushort Undo = 0x40, NewName = 0x8, NoConfirm = 0x10, WarnIfGone = 0x4000, NoNewFolderQuestion = 0x200;

    static void Run(IntPtr owner, uint what, IEnumerable<string> from, string to, ushort flags, Action done)
    {
        var t = new Thread(() =>
        {
            IntPtr f = IntPtr.Zero, d = IntPtr.Zero;
            try
            {
                f = Marshal.StringToHGlobalUni(string.Join("\0", from.ToArray()) + "\0");      // the list ends with two zeros
                if (to != null) { d = Marshal.StringToHGlobalUni(to + "\0"); }
                int r;
                if (IntPtr.Size == 8) { var op = new OP64 { Owner = owner, Func = what, From = f, To = d, Flags = flags }; r = Do64(ref op); }
                else { var op = new OP32 { Owner = owner, Func = what, From = f, To = d, Flags = flags }; r = Do32(ref op); }
                if (r != 0 && r != 0x4C7 && r != 0x75) { Log.Write("files: Windows answered " + r.ToString("X") + " to " + what); }
            }
            catch (Exception ex) { Log.Write("files: " + ex.Message); }
            finally { if (f != IntPtr.Zero) { Marshal.FreeHGlobal(f); } if (d != IntPtr.Zero) { Marshal.FreeHGlobal(d); } }
            if (done != null) { done(); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();                       // not a background thread: a copy is finished even when JanOS Desktop quits
    }

    // To the Trash without a question, as on a Mac; Windows still asks when something would be deleted for good instead
    public static void ToTrash(IntPtr owner, IEnumerable<string> what, Action done) { Run(owner, Delete, what, null, (ushort)(Undo | NoConfirm | WarnIfGone), done); }
    public static void CopyTo(IntPtr owner, IEnumerable<string> what, string folder, Action done)
    {
        var list = what.ToList();
        bool same = list.Any(p => string.Equals(Path.GetDirectoryName(p), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        Run(owner, Copy, list, folder, (ushort)(Undo | NoNewFolderQuestion | (same ? NewName : 0)), done);
    }
    public static void MoveTo(IntPtr owner, IEnumerable<string> what, string folder, Action done)
    {
        var l = what.ToList();
        Run(owner, Move, l, folder, (ushort)(Undo | NoNewFolderQuestion), () => { foreach (string p in l) { Follow(p, Path.Combine(folder, Path.GetFileName(p.TrimEnd('\\')))); } if (done != null) { done(); } });
    }
    public static void NameIt(IntPtr owner, string path, string name, Action done)
    {
        string to = Path.Combine(Path.GetDirectoryName(path), name);
        Run(owner, Rename, new[] { path }, to, Undo, () => { Follow(path, to); if (done != null) { done(); } });
    }
    static void Follow(string from, string to) { if (Tags.Any && !File.Exists(from) && !Directory.Exists(from) && (File.Exists(to) || Directory.Exists(to))) { Tags.Moved(from, to); } }
    // not to the Trash: only after a question
    public static void Gone(IntPtr owner, IEnumerable<string> what, Action done) { Run(owner, Delete, what, null, NoConfirm, done); }
    public static void Info(IntPtr owner, string path) { SHObjectProperties(owner, 2, path, null); }
}

// ---------------------------------------------------------------- tags
// Colors a person gives to files and folders, as on a Mac. Kept in JanOS's own list (tags.txt: colors, a tab, the
// path), so no file is changed. A file moved or renamed by JanOS keeps its tags; one moved by another app loses them.
static class Tags
{
    public static readonly string[] Names = { "Red", "Orange", "Yellow", "Green", "Blue", "Purple", "Gray" };
    public static readonly Color[] Colors = { Color.FromArgb(255, 69, 58), Color.FromArgb(255, 159, 10), Color.FromArgb(255, 204, 0), Color.FromArgb(48, 209, 88),
        Color.FromArgb(10, 132, 255), Color.FromArgb(175, 82, 222), Color.FromArgb(142, 142, 147) };
    static readonly string file = Path.Combine(Path.GetDirectoryName(Prefs.FilePath), "tags.txt");
    static Dictionary<string, string> all;           // path: its colors, as "03"
    static readonly object gate = new object();
    public static event Action Changed;

    static Dictionary<string, string> Read()
    {
        if (all != null) { return all; }
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(file))
            {
                foreach (string l in File.ReadAllLines(file))
                {
                    int i = l.IndexOf('\t');
                    if (i > 0 && l.Substring(0, i).All(c => c >= '0' && c <= '6')) { d[l.Substring(i + 1)] = l.Substring(0, i); }
                }
            }
        }
        catch (Exception ex) { Log.Write("tags: " + ex.Message); }
        return all = d;
    }

    static void Save()
    {
        try { File.WriteAllLines(file, all.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(x => x.Value + "\t" + x.Key).ToArray(), new UTF8Encoding(false)); }
        catch (Exception ex) { Log.Write("tags not saved: " + ex.Message); }
    }
    static void Tell() { var c = Changed; if (c != null) { c(); } }

    public static string Of(string path) { lock (gate) { string t; return path != null && Read().TryGetValue(path, out t) ? t : ""; } }
    public static bool Any { get { lock (gate) { return Read().Count > 0; } } }
    public static List<string> With(int color) { lock (gate) { return Read().Where(x => color < 0 || x.Value.IndexOf((char)('0' + color)) >= 0).Select(x => x.Key).ToList(); } }
    public static bool Used(int color) { return With(color).Count > 0; }

    // on for all of them, or off when all have it already
    public static void Flip(List<string> paths, int color)
    {
        lock (gate)
        {
            Read();
            string c = ((char)('0' + color)).ToString();
            bool on = !paths.All(p => Of(p).Contains(c));
            foreach (string p in paths)
            {
                string t = Of(p).Replace(c, "");
                if (on) { t = new string((t + c).OrderBy(x => x).ToArray()); }
                if (t.Length > 0) { all[p] = t; } else { all.Remove(p); }
            }
            Save();
        }
        Tell();
    }

    // a file or a folder with all that is in it has a new place
    public static void Moved(string from, string to)
    {
        lock (gate)
        {
            var hit = Read().Where(x => x.Key.Equals(from, StringComparison.OrdinalIgnoreCase) || x.Key.StartsWith(from.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)).ToList();
            if (hit.Count == 0) { return; }
            foreach (var x in hit) { all.Remove(x.Key); all[to.TrimEnd('\\') + x.Key.Substring(from.TrimEnd('\\').Length)] = x.Value; }
            Save();
        }
        Tell();
    }

    public static void Dots(Graphics g, string tags, float right, float middle, float d, Color ring)
    {
        for (int i = tags.Length - 1, n = 0; i >= 0 && n < 3; i--, n++)
        {
            var r = new RectangleF(right - d - n * d * 0.6f, middle - d / 2, d, d);
            using (var b = new SolidBrush(Colors[tags[i] - '0'])) { g.FillEllipse(b, r); }
            using (var p = new Pen(ring, Math.Max(1, d / 9))) { g.DrawEllipse(p, r); }
        }
    }
}

// the row of colors in a menu
class TagRow : ToolStripLabel
{
    readonly List<string> paths;
    readonly float scale;
    int hot = -1;
    public TagRow(List<string> paths, float scale) { this.paths = paths; this.scale = scale; AutoSize = false; Size = new Size((int)(218 * scale), (int)(30 * scale)); Margin = new Padding(0); AccessibleName = "Tags"; }
    float Step { get { return 26 * scale; } }
    int At(int x) { int i = (int)Math.Floor((x - 9 * scale) / Step); return i >= 0 && i < 7 ? i : -1; }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int n = At(e.X); if (n != hot) { hot = n; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int n = At(e.X);
        if (n < 0) { return; }
        var top = Owner as ToolStripDropDown;
        if (top != null) { top.Close(ToolStripDropDownCloseReason.ItemClicked); }
        Tags.Flip(paths, n);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < 7; i++)
        {
            float d = (i == hot ? 19 : 16) * scale, cx = 9 * scale + Step * (i + 0.5f), cy = Height / 2f;
            using (var b = new SolidBrush(Tags.Colors[i])) { g.FillEllipse(b, cx - d / 2, cy - d / 2, d, d); }
            string c = ((char)('0' + i)).ToString();
            bool on = paths.All(p => Tags.Of(p).Contains(c));
            if (!on) { continue; }
            using (var p = new Pen(Color.White, 1.8f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLines(p, new[] { new PointF(cx - 3.6f * scale, cy + 0.2f * scale), new PointF(cx - 1 * scale, cy + 3 * scale), new PointF(cx + 4 * scale, cy - 3.4f * scale) });
            }
        }
    }
}

// ---------------------------------------------------------------- the right-click menu of files
// The same menu on the desktop and in Files, in the order of a Mac's: Open, Move to Trash, Get Info, Rename, Compress,
// Duplicate, Make Alias, Quick Look, Copy, Share, tags, Quick Actions, Copy To, Move To, Common, Launch With.
// JanOS Settings > Right-Click Menus chooses the parts (menu_off=share,tags,copyto,common,launch,capture,rotate,markup,pdf,convert).
static class FileMenu
{
    public class Of
    {
        public List<string> Paths;
        public Control Owner;               // whose thread does the drawing
        public float Scale;
        public Action Open, Rename, Look, Done;
    }

    public static bool Shows(string part) { return Array.IndexOf(Prefs.Get("menu_off", "").ToLowerInvariant().Split(','), part) < 0; }
    public static void Show(string part, bool on)
    {
        var l = Prefs.Get("menu_off", "").ToLowerInvariant().Split(',').Where(x => x.Length > 0 && x != part).ToList();
        if (!on) { l.Add(part); }
        Prefs.Set("menu_off", string.Join(",", l.ToArray()));
    }

    static readonly string[] Turnable = { ".jpg", ".jpeg", ".png", ".bmp" };
    static readonly string[] Drawable = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };
    static bool Is(string p, string[] kinds) { return Array.IndexOf(kinds, Path.GetExtension(p).ToLowerInvariant()) >= 0; }
    static string Quoted(string p) { string n = p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(p) : Path.GetFileName(p.TrimEnd((char)92)); if (n.Length > 28) { n = n.Substring(0, 25) + "\u2026"; } return "\u201C" + n.Replace("&", "&&") + "\u201D"; }

    static void Say(Of o, string head, string text) { AskBox.Run(o.Owner.Visible ? o.Owner : null, o.Scale, Color.FromArgb(255, 149, 0), "\uE7BA", head, text, "OK", null, 0); }

    // work that takes a moment, on a thread of its own; it is finished even when JanOS Desktop quits
    static void Work(Of o, string what, Action act)
    {
        var t = new Thread(() =>
        {
            string err = null;
            try { act(); } catch (Exception ex) { err = ex.Message; Log.Write(what + ": " + ex.Message); }
            try { o.Owner.BeginInvoke(new Action(() => { if (o.Done != null) { o.Done(); } if (err != null) { Say(o, what + " did not work", err); } })); } catch (Exception) { }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    public static string Unused(string folder, string name, string ending)
    {
        string p = Path.Combine(folder, name + ending);
        for (int n = 2; File.Exists(p) || Directory.Exists(p); n++) { p = Path.Combine(folder, name + " " + n + ending); }
        return p;
    }

    public static void Fill(ContextMenuStrip m, Of o)
    {
        var l = o.Paths;
        bool one = l.Count == 1, folder = one && Directory.Exists(l[0]);
        string first = l[0], where = Path.GetDirectoryName(first.TrimEnd('\\')) ?? first;
        bool drive = l.Any(p => Path.GetDirectoryName(p.TrimEnd('\\')) == null);
        Menus.Add(m, "Open", o.Open);
        if (one && !folder)
        {
            var with = Menus.Sub(m, "Open With");
            Menus.Fill(with, () => OpenWith.Fill(with, first));
        }
        if (!drive)
        {
            Menus.Line(m);
            Menus.Add(m, "Move to Trash", () => { FileWork.ToTrash(o.Owner.Handle, l, () => Back(o)); });
        }
        Menus.Line(m);
        Menus.Add(m, "Get Info", () => { foreach (string p in l.Take(6)) { FileWork.Info(o.Owner.Handle, p); } });
        if (one && !drive) { Menus.Add(m, "Rename", o.Rename); }
        if (!drive)
        {
            Menus.Add(m, "Compress " + (one ? Quoted(first) : l.Count + " Items"), () => Work(o, "Compressing", () => Zip.Make(l, Unused(where, one ? (folder ? Path.GetFileName(first) : Path.GetFileNameWithoutExtension(first)) : "Archive", ".zip"))));
            if (one && Path.GetExtension(first).Equals(".zip", StringComparison.OrdinalIgnoreCase)) { Menus.Add(m, "Uncompress", () => Work(o, "Uncompressing", () => Zip.Open(first, Unused(where, Path.GetFileNameWithoutExtension(first), "")))); }
            Menus.Add(m, "Duplicate", () => FileWork.CopyTo(o.Owner.Handle, l, where, () => Back(o)));
            Menus.Add(m, "Make Alias", () => Work(o, "Making an alias", () => { foreach (string p in l) { Alias.Make(p, Unused(where, (Directory.Exists(p) ? Path.GetFileName(p) : Path.GetFileNameWithoutExtension(p)) + " alias", ".lnk")); } }));
        }
        if (one && o.Look != null) { Menus.Add(m, "Quick Look", o.Look); }
        Menus.Line(m);
        Menus.Add(m, "Copy", () => FilesWindow.ToClipboard(l, false));
#if !NOMEDIA
        if (Shows("share") && l.All(File.Exists)) { Menus.Add(m, "Share\u2026", () => ShareSheet.Open(o.Owner, l)); }
#endif
        if (Shows("tags") && !drive)
        {
            Menus.Line(m);
            m.Items.Add(new TagRow(l, o.Scale));
            Menus.Add(m, "Tags\u2026", () => FilesWindow.Open("tags", o.Scale));
        }
        Menus.Line(m);
        var quick = Menus.Sub(m, "Quick Actions");
        if (l.All(p => Is(p, Turnable)) && Shows("rotate"))
        {
            Menus.Add(quick, "Rotate Left", () => Work(o, "Rotating", () => { foreach (string p in l) { Pictures.Turn(p, RotateFlipType.Rotate270FlipNone); } }));
            Menus.Add(quick, "Rotate Right", () => Work(o, "Rotating", () => { foreach (string p in l) { Pictures.Turn(p, RotateFlipType.Rotate90FlipNone); } }));
        }
        if (one && Is(first, Drawable) && Shows("markup")) { Menus.Add(quick, "Markup", () => Apps.Open("mspaint.exe", "\"" + first + "\"")); }
        if (l.All(p => Is(p, Drawable)))
        {
            if (Shows("pdf")) { Menus.Add(quick, "Create PDF", () => Work(o, "Making the PDF", () => Pictures.Pdf(l, Unused(where, Path.GetFileNameWithoutExtension(first), ".pdf")))); }
            if (Shows("convert"))
            {
                var c = Menus.Sub(quick, "Convert Image");
                foreach (string k in new[] { "JPEG|.jpg", "PNG|.png", "TIFF|.tif" })
                {
                    var q = k.Split('|');
                    Menus.Add(c, q[0], () => Work(o, "Converting", () => { foreach (string p in l) { Pictures.Convert(p, Unused(where, Path.GetFileNameWithoutExtension(p), q[1])); } }));
                }
            }
        }
        if (quick.Items.Count > 0) { Menus.Line(quick); }
        Menus.Add(quick, "Customize\u2026", () => SettingsWindow.Show("menus", o.Scale));
        if (Shows("copyto") && !drive)
        {
            var c = Menus.Sub(m, "Copy To");
            Menus.Fill(c, () => Places(c, o, where, false));
            var v = Menus.Sub(m, "Move To");
            Menus.Fill(v, () => Places(v, o, where, true));
        }
        if (Shows("common"))
        {
            var c = Menus.Sub(m, "Common");
            if (one && !folder && Shield.CanCheck) { Menus.Add(c, "Check with JanOS Protect", () => Checked(o, first)); Menus.Line(c); }
            Menus.Add(c, one ? "Copy Path" : "Copy Paths", () => Clipboard.SetText(string.Join(Environment.NewLine, l.ToArray())));
            Menus.Add(c, one ? "Copy Name" : "Copy Names", () => Clipboard.SetText(string.Join(Environment.NewLine, l.Select(p => Path.GetFileName(p)).ToArray())));
            if (!drive)
            {
                Menus.Add(c, "Cut", () => FilesWindow.ToClipboard(l, true));
                Menus.Line(c);
                bool hid = l.All(p => (File.GetAttributes(p) & FileAttributes.Hidden) != 0);
                Menus.Add(c, hid ? "Unhide" : "Hide", () => { foreach (string p in l) { var a = File.GetAttributes(p); File.SetAttributes(p, hid ? a & ~FileAttributes.Hidden : a | FileAttributes.Hidden); } Back(o); });
                Menus.Line(c);
                Menus.Add(c, "Delete Immediately\u2026", () =>
                {
                    string what = one ? Quoted(first).Replace("&&", "&") : l.Count + " items";
                    if (AskBox.Run(o.Owner.Visible ? o.Owner : null, o.Scale, Color.FromArgb(255, 69, 58), "\uE74D", "Delete " + what + " for good?", "It does not go to the Trash. This cannot be undone.", "Delete", "Cancel", 0) == null) { return; }
                    FileWork.Gone(o.Owner.Handle, l, () => Back(o));
                });
            }
        }
        if (Shows("launch") && one)
        {
            var c = Menus.Sub(m, "Launch With");
            string dir = folder ? first : where;
            Menus.Add(c, "Terminal", () => Terminal(dir));
            if (!folder) { Menus.Add(c, "Notepad", () => Apps.Open("notepad.exe", "\"" + first + "\"")); }
            foreach (var x in Editors) { string exe = x.Value; Menus.Add(c, x.Key, () => Apps.Open(exe, "\"" + first + "\"")); }
        }
    }

    static void Checked(Of o, string file)
    {
        Program.RunHidden("protect check \"" + file + "\"", (code, text) => o.Owner.BeginInvoke(new Action(() =>
        {
            text = (text ?? "").Trim();
            var tile = code == 0 ? Color.FromArgb(52, 199, 89) : code == 3 ? Color.FromArgb(255, 69, 58) : Color.FromArgb(255, 149, 0);
            AskBox.Run(o.Owner.Visible ? o.Owner : null, o.Scale, tile, "\uEA18", Quoted(file).Replace("&&", "&"), text.Length > 0 && text.Length < 400 ? text : "The file could not be checked.", "OK", null, 0);
        })));
    }

    static void Back(Of o) { try { o.Owner.BeginInvoke(new Action(() => { if (o.Done != null) { o.Done(); } if (DockBar.Current != null) { DockBar.Current.SoonRefresh(); } })); } catch (Exception) { } }

    public static void Terminal(string folder)
    {
        try { Process.Start(new ProcessStartInfo("powershell.exe") { WorkingDirectory = folder, UseShellExecute = true }); } catch (Exception ex) { Log.Write("terminal: " + ex.Message); }
    }

    // code editors this PC has
    static List<KeyValuePair<string, string>> editors;
    static List<KeyValuePair<string, string>> Editors
    {
        get
        {
            if (editors != null) { return editors; }
            string mine = Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Programs"), here = Environment.ExpandEnvironmentVariables("%ProgramFiles%");
            return editors = new[] { @"Visual Studio Code|Microsoft VS Code\Code.exe", @"Cursor|cursor\Cursor.exe", @"Sublime Text|Sublime Text\sublime_text.exe", @"Notepad++|Notepad++\notepad++.exe" }
                .Select(x => x.Split('|')).Select(x => new KeyValuePair<string, string>(x[0], new[] { Path.Combine(mine, x[1]), Path.Combine(here, x[1]) }.FirstOrDefault(File.Exists))).Where(x => x.Value != null).ToList();
        }
    }

    static void Places(ContextMenuStrip m, Of o, string where, bool move)
    {
        Func<Environment.SpecialFolder, string> F = f => Environment.GetFolderPath(f);
        var l = new List<string[]> { new[] { "Desktop", F(Environment.SpecialFolder.DesktopDirectory) }, new[] { "Documents", F(Environment.SpecialFolder.MyDocuments) }, new[] { "Downloads", FilesWindow.Downloads },
            new[] { "Pictures", F(Environment.SpecialFolder.MyPictures) }, new[] { "Movies", F(Environment.SpecialFolder.MyVideos) }, new[] { "Music", F(Environment.SpecialFolder.MyMusic) }, new[] { "Home", F(Environment.SpecialFolder.UserProfile) } };
        Action<string> go = to => { if (move) { FileWork.MoveTo(o.Owner.Handle, o.Paths, to, () => Back(o)); } else { FileWork.CopyTo(o.Owner.Handle, o.Paths, to, () => Back(o)); } };
        foreach (var x in l) { string to = x[1]; if (to.Length > 0) { Menus.Add(m, x[0], () => go(to)).Enabled = !(move && to.TrimEnd('\\').Equals(where.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)); } }
        var usb = new List<DriveInfo>();
        try { usb = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).ToList(); } catch (Exception) { }
        if (usb.Count > 0) { Menus.Line(m); }
        foreach (var d in usb) { string to = d.Name; Menus.Add(m, "USB drive (" + to.TrimEnd('\\') + ")", () => go(to)); }
        Menus.Line(m);
        Menus.Add(m, "Choose Folder\u2026", () =>
        {
            using (var f = new FolderBrowserDialog { Description = move ? "Move to" : "Copy to", SelectedPath = where }) { if (f.ShowDialog(o.Owner) == DialogResult.OK) { go(f.SelectedPath); } }
        });
    }
}

// the apps Windows suggests for a file, by its ending
static class OpenWith
{
    [ComImport, Guid("973810ae-9599-4b88-9e4d-6ee98c9552da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumHandlers { [PreserveSig] int Next(int n, [MarshalAs(UnmanagedType.Interface)] out IHandler h, out int got); }
    [ComImport, Guid("F04061AC-1659-4a3f-A954-775AA57FC083"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IHandler
    {
        void GetName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetUIName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetIconLocation([MarshalAs(UnmanagedType.LPWStr)] out string path, out int index);
        [PreserveSig] int IsRecommended();
        void MakeDefault([MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int Invoke(IntPtr data);
    }
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IItem { void BindToHandler(IntPtr ctx, [MarshalAs(UnmanagedType.LPStruct)] Guid handler, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IntPtr made); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHAssocEnumHandlers(string ending, int filter, [MarshalAs(UnmanagedType.Interface)] out IEnumHandlers list);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.Interface)] out IItem item);

    public static void Fill(ContextMenuStrip m, string path)
    {
        try
        {
            IEnumHandlers list;
            if (SHAssocEnumHandlers(Path.GetExtension(path), 1, out list) == 0)
            {
                IHandler h;
                int got;
                var seen = new HashSet<string>();
                while (seen.Count < 12 && list.Next(1, out h, out got) == 0 && got == 1)
                {
                    string name;
                    h.GetUIName(out name);
                    if (string.IsNullOrEmpty(name) || !seen.Add(name)) { continue; }
                    var mine = h;
                    Menus.Add(m, name.Replace("&", "&&"), () => Run(mine, path));
                }
            }
        }
        catch (Exception ex) { Log.Write("open with: " + ex.Message); }
        if (m.Items.Count > 0) { Menus.Line(m); }
        Menus.Add(m, "Other\u2026", () => Apps.Open("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + path));
    }

    static void Run(IHandler h, string path)
    {
        IItem item;
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IItem).GUID, out item));
        IntPtr data;
        item.BindToHandler(IntPtr.Zero, new Guid("B8C0BD9F-ED24-455c-83E6-D5390C4FE8C4"), new Guid("0000010e-0000-0000-C000-000000000046"), out data);
        try { Marshal.ThrowExceptionForHR(h.Invoke(data)); } finally { Marshal.Release(data); }
    }
}

// a shortcut, with Windows' own maker of them
static class Alias
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class Maker { }
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ILink
    {
        void GetPath(IntPtr a, int b, IntPtr c, uint d); void GetIDList(out IntPtr a); void SetIDList(IntPtr a); void GetDescription(IntPtr a, int b); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string a);
        void GetWorkingDirectory(IntPtr a, int b); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string a); void GetArguments(IntPtr a, int b); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string a);
        void GetHotkey(out short a); void SetHotkey(short a); void GetShowCmd(out int a); void SetShowCmd(int a); void GetIconLocation(IntPtr a, int b, out int c); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string a, int b);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string a, uint b); void Resolve(IntPtr a, uint b); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string a);
    }
    public static void Make(string target, string lnk)
    {
        var l = (ILink)new Maker();
        try
        {
            l.SetPath(target);
            if (File.Exists(target)) { l.SetWorkingDirectory(Path.GetDirectoryName(target)); }
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)l).Save(lnk, true);
        }
        finally { Marshal.ReleaseComObject(l); }
    }
}

static class Zip
{
    static object Call(string method, params object[] args)
    {
        var a = Assembly.Load("System.IO.Compression.FileSystem, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
        try { return a.GetType("System.IO.Compression.ZipFile", true).InvokeMember(method, BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Static, null, null, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; }
    }

    public static void Make(List<string> what, string zip)
    {
        var modes = Assembly.Load("System.IO.Compression, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089").GetType("System.IO.Compression.ZipArchiveMode", true);
        string part = zip + ".part";
        try
        {
            dynamic z = Call("Open", part, Enum.ToObject(modes, 1));
            try { foreach (string p in what) { Put(z, p, Path.GetFileName(p.TrimEnd('\\'))); } } finally { z.Dispose(); }
            File.Move(part, zip);
        }
        catch (Exception) { try { File.Delete(part); } catch (Exception) { } throw; }
    }

    static void Put(dynamic z, string path, string name)
    {
        if (Directory.Exists(path))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 && !Cloud(path)) { return; }        // a link to another place, which could lead back here
            var inside = Directory.GetFileSystemEntries(path);
            if (inside.Length == 0) { z.CreateEntry(name + "/"); }
            foreach (string p in inside) { Put(z, p, name + "/" + Path.GetFileName(p)); }
            return;
        }
        dynamic e = z.CreateEntry(name);
        var t = File.GetLastWriteTime(path);
        if (t.Year >= 1980 && t.Year < 2107) { e.LastWriteTime = new DateTimeOffset(t); }
        using (Stream to = e.Open()) using (var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { from.CopyTo(to, 81920); }
    }
    static bool Cloud(string path) { string c = Environment.GetEnvironmentVariable("OneDrive"); return !string.IsNullOrEmpty(c) && path.StartsWith(c, StringComparison.OrdinalIgnoreCase); }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr template);

    // Windows marks files from the internet: what comes out of a marked archive gets the same mark, so SmartScreen and
    // Office still warn about it
    public static void Open(string zip, string folder)
    {
        Call("ExtractToDirectory", zip, folder);
        byte[] mark = null;
        using (var h = CreateFile(zip + ":Zone.Identifier", 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (!h.IsInvalid) { using (var f = new FileStream(h, FileAccess.Read)) { mark = new byte[Math.Min(f.Length, 4096)]; f.Read(mark, 0, mark.Length); } }
        }
        if (mark == null) { return; }
        foreach (string p in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            using (var h = CreateFile(p + ":Zone.Identifier", 0x40000000, 0, IntPtr.Zero, 2, 0, IntPtr.Zero))
            {
                if (!h.IsInvalid) { using (var f = new FileStream(h, FileAccess.Write)) { f.Write(mark, 0, mark.Length); } }
            }
        }
    }
}

static class Pictures
{
    static Image Read(string p) { return Image.FromStream(new MemoryStream(File.ReadAllBytes(p))); }
    static void Upright(Image i)
    {
        if (!i.PropertyIdList.Contains(0x112)) { return; }
        int o = i.GetPropertyItem(0x112).Value[0];
        var turns = new[] { RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX,
            RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };
        if (o > 1 && o < turns.Length) { i.RotateFlip(turns[o]); }
        i.RemovePropertyItem(0x112);
    }
    static void Jpeg(Image i, Stream to, long quality)
    {
        using (var q = new EncoderParameters(1))
        {
            q.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
            i.Save(to, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), q);
        }
    }
    static void Write(string file, byte[] what)
    {
        string part = file + ".part";
        try { File.WriteAllBytes(part, what); if (File.Exists(file)) { File.Replace(part, file, null); } else { File.Move(part, file); } }
        catch (Exception) { try { File.Delete(part); } catch (Exception) { } throw; }
    }

    public static void Turn(string file, RotateFlipType how)
    {
        using (var i = Read(file))
        using (var to = new MemoryStream())
        {
            var kind = i.RawFormat;
            Upright(i);
            i.RotateFlip(how);
            if (kind.Guid == ImageFormat.Jpeg.Guid) { Jpeg(i, to, 95); } else { i.Save(to, kind.Guid == ImageFormat.Bmp.Guid ? ImageFormat.Bmp : ImageFormat.Png); }
            Write(file, to.ToArray());
        }
    }

    static Bitmap OnWhite(Image i)
    {
        var b = new Bitmap(i.Width, i.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(b)) { g.Clear(Color.White); g.DrawImage(i, new Rectangle(0, 0, b.Width, b.Height), 0, 0, i.Width, i.Height, GraphicsUnit.Pixel); }
        if (i.HorizontalResolution > 1 && i.VerticalResolution > 1) { b.SetResolution(i.HorizontalResolution, i.VerticalResolution); }
        return b;
    }

    public static void Convert(string from, string to)
    {
        using (var i = Read(from))
        using (var s = new MemoryStream())
        {
            Upright(i);
            string ext = Path.GetExtension(to);
            if (ext == ".jpg") { using (var b = OnWhite(i)) { Jpeg(b, s, 92); } }
            else { i.Save(s, ext == ".tif" ? ImageFormat.Tiff : ImageFormat.Png); }
            Write(to, s.ToArray());
        }
    }

    // one page a picture, as big as the picture is
    public static void Pdf(List<string> from, string to)
    {
        var s = new MemoryStream();
        var at = new List<long>();
        Action<string> put = t => { var b = Encoding.ASCII.GetBytes(t); s.Write(b, 0, b.Length); };
        Action<string> start = t => { at.Add(s.Position); put(at.Count + " 0 obj\n" + t); };
        put("%PDF-1.4\n");
        start("<</Type/Catalog/Pages 2 0 R>>\nendobj\n");
        start("<</Type/Pages/Count " + from.Count + "/Kids[" + string.Join(" ", from.Select((f, n) => (3 + n * 3) + " 0 R").ToArray()) + "]>>\nendobj\n");
        foreach (string f in from)
        {
            using (var i = Read(f))
            {
                Upright(i);
                using (var b = OnWhite(i))
                using (var j = new MemoryStream())
                {
                    Jpeg(b, j, 92);
                    double k = Math.Min(72.0 / Math.Max(1, b.HorizontalResolution), 14000.0 / Math.Max(b.Width, b.Height));
                    string w = (b.Width * k).ToString("0.##", CultureInfo.InvariantCulture), h = (b.Height * k).ToString("0.##", CultureInfo.InvariantCulture), draw = "q " + w + " 0 0 " + h + " 0 0 cm /I Do Q";
                    int n = at.Count + 1;
                    start("<</Type/Page/Parent 2 0 R/MediaBox[0 0 " + w + " " + h + "]/Contents " + (n + 1) + " 0 R/Resources<</XObject<</I " + (n + 2) + " 0 R>>>>>>\nendobj\n");
                    start("<</Length " + draw.Length + ">>\nstream\n" + draw + "\nendstream\nendobj\n");
                    start("<</Type/XObject/Subtype/Image/Width " + b.Width + "/Height " + b.Height + "/ColorSpace/DeviceRGB/BitsPerComponent 8/Filter/DCTDecode/Length " + j.Length + ">>\nstream\n");
                    j.WriteTo(s);
                    put("\nendstream\nendobj\n");
                }
            }
        }
        long table = s.Position;
        put("xref\n0 " + (at.Count + 1) + "\n0000000000 65535 f \n");
        foreach (long p in at) { put(p.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n"); }
        put("trailer\n<</Size " + (at.Count + 1) + "/Root 1 0 R>>\nstartxref\n" + table + "\n%%EOF\n");
        Write(to, s.ToArray());
    }
}

#if !NOMEDIA
// Windows' own share sheet (mail, nearby PCs, apps) for files
static class ShareSheet
{
    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInterop { IntPtr GetForWindow(IntPtr window, [MarshalAs(UnmanagedType.LPStruct)] Guid iid); void ShowShareUIForWindow(IntPtr window); }
    static readonly HashSet<IntPtr> known = new HashSet<IntPtr>();
    static List<Windows.Storage.IStorageItem> items;
    static string title;
    static object keep;

    public static void Open(Control owner, List<string> files)
    {
        IntPtr w = owner.Handle;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var l = new List<Windows.Storage.IStorageItem>();
                foreach (string f in files) { l.Add(WinRT.Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(f))); }
                owner.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        items = l;
                        title = files.Count == 1 ? Path.GetFileName(files[0]) : files.Count + " files";
                        var f = (IInterop)System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeMarshal.GetActivationFactory(typeof(Windows.ApplicationModel.DataTransfer.DataTransferManager));
                        if (known.Add(w))
                        {
                            IntPtr p = f.GetForWindow(w, new Guid("a5caee9b-8708-49d1-8d36-67d25a8da00c"));
                            var m = (Windows.ApplicationModel.DataTransfer.DataTransferManager)Marshal.GetObjectForIUnknown(p);
                            Marshal.Release(p);
                            m.DataRequested += (s, e) => { e.Request.Data.Properties.Title = title; e.Request.Data.SetStorageItems(items); };
                            keep = m;
                            owner.HandleDestroyed += (s, e) => known.Remove(w);
                        }
                        f.ShowShareUIForWindow(w);
                    }
                    catch (Exception ex) { Log.Write("share: " + ex.Message + (keep == null ? " (no window)" : "")); }
                }));
            }
            catch (Exception ex) { Log.Write("share: " + ex.Message); }
        });
    }
}
#endif

// ---------------------------------------------------------------- right-click on the desktop
// The desktop is Windows' own (File Explorer draws it). JanOS takes only the right click on it and shows its own menu,
// for the desktop or for the chosen files; Shift with the click, or Show More Options, gives Windows' menu.
// The mouse hook looks at button presses only, on a thread of its own, and lets every movement pass at once.
// desk_menu=0 turns it off. ctrl_click=1: Control and a click is a right click everywhere, as on a Mac.
static class Desk
{
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct MOUSE { public Native.POINT At; public uint Data, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint kind);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref Native.POINT p);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    static readonly UIntPtr Mine = new UIntPtr(0x4A4F5332);
    static readonly HookProc proc = OnMouse;
    static IntPtr hook;
    static Thread thread;
    static Control pump;
    static Control ui;
    static float scale;
    static volatile bool menu, ctrl;
    static int taken;            // 1: a right click on the desktop, 2: Control and a click there, 3: elsewhere

    public static bool On { get { return Prefs.Get("desk_menu", "1") != "0"; } }
    public static bool CtrlClick { get { return Prefs.Get("ctrl_click", "0") == "1"; } }

    public static void Start(Control window, float factor) { ui = window; scale = factor; Choices(); }

    public static void Choices()
    {
        if (ui == null) { return; }
        menu = On;
        ctrl = CtrlClick;
        if (menu || ctrl)
        {
            if (thread != null) { return; }
            thread = new Thread(() =>
            {
                pump = new Control();
                var made = pump.Handle;
                hook = SetWindowsHookEx(14, proc, GetModuleHandle(null), 0);
                if (hook == IntPtr.Zero) { Log.Write("right-click on the desktop stays Windows' own: error " + Marshal.GetLastWin32Error()); return; }
                Application.Run();
                UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            });
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Name = "Right click";
            thread.Start();
        }
        else if (thread != null)
        {
            var p = pump;
            thread = null;
            if (p != null) { try { p.BeginInvoke(new Action(Application.ExitThread)); } catch (Exception) { } }
        }
    }

    static bool Held(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

    static bool OnDesktop(Native.POINT p)
    {
        IntPtr h = WindowFromPoint(p);
        string c = Apps.ClassOf(h);
        if (c != "SysListView32" && c != "SHELLDLL_DefView" && c != "WorkerW" && c != "Progman") { return false; }
        string top = Apps.ClassOf(GetAncestor(h, 2));
        return top == "Progman" || top == "WorkerW";
    }

    static IntPtr OnMouse(int code, IntPtr w, IntPtr l)
    {
        int m = w.ToInt32();
        if (code == 0 && m != 0x200 && (m == 0x204 || m == 0x205 || m == 0x201 || m == 0x202))
        {
            var e = (MOUSE)Marshal.PtrToStructure(l, typeof(MOUSE));
            if (e.Extra != Mine && Handle(m, e.At)) { return new IntPtr(1); }
        }
        return CallNextHookEx(hook, code, w, l);
    }

    // true: the click goes no further
    static bool Handle(int m, Native.POINT p)
    {
        if (m == 0x204)
        {
            taken = menu && !Held(0x10) && OnDesktop(p) ? 1 : 0;
            // the open menu does not see this click, so it is told
            if (taken == 1) { try { ui.BeginInvoke(new Action(Close)); } catch (Exception) { } }
            return taken == 1;
        }
        if (m == 0x201)
        {
            taken = !ctrl || !Held(0x11) || Held(0x10) || Held(0x12) ? 0 : menu && OnDesktop(p) ? 2 : 3;
            return taken != 0;
        }
        bool mine = m == 0x205 ? taken == 1 : taken >= 2;
        if (!mine) { return false; }
        int how = taken;
        taken = 0;
        if (how == 3) { pump.BeginInvoke(new Action(() => { mouse_event(8, 0, 0, 0, Mine); mouse_event(16, 0, 0, 0, Mine); })); }
        else { try { ui.BeginInvoke(new Action(() => Open(new Point(p.X, p.Y)))); } catch (Exception) { } }
        return true;
    }

    // Windows' own menu at a place
    static void Windows0(Point at)
    {
        var was = Cursor.Position;
        SetCursorPos(at.X, at.Y);
        mouse_event(8, 0, 0, 0, Mine);
        mouse_event(16, 0, 0, 0, Mine);
        var t = new System.Windows.Forms.Timer { Interval = 120 };
        t.Tick += (s, e) => { t.Dispose(); if (Cursor.Position == at) { SetCursorPos(was.X, was.Y); } };
        t.Start();
    }

    // ---- File Explorer's desktop, asked over COM
    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServices { [return: MarshalAs(UnmanagedType.IUnknown)] object QueryService([MarshalAs(UnmanagedType.LPStruct)] Guid service, [MarshalAs(UnmanagedType.LPStruct)] Guid iid); }
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IBrowser
    {
        void GetWindow(out IntPtr h); void Help(bool on); void InsertMenus(IntPtr a, IntPtr b); void SetMenu(IntPtr a, IntPtr b, IntPtr c); void RemoveMenus(IntPtr a); void SetStatus(IntPtr a); void EnableModeless(bool a);
        void Translate(IntPtr a, short b); void Browse(IntPtr a, uint b); void GetStream(uint a, out IntPtr b); void GetControl(uint a, out IntPtr b); void SendControl(uint a, uint b, IntPtr c, IntPtr d, out IntPtr e);
        void QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object view);
    }
    [ComImport, Guid("cde725b0-ccc9-4519-917e-325d72fab4ce"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IView
    {
        void GetMode(out uint m); void SetMode(uint m); void GetFolder([MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IntPtr f); void Item(int i, out IntPtr pidl); void Count(uint which, out int n);
        void Items(uint which, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IntPtr l); void Marked(out int i); void Focused(out int i); void Position(IntPtr pidl, out Native.POINT p); void Spacing(ref Native.POINT p);
        void DefaultSpacing(out Native.POINT p); [PreserveSig] int AutoArrange(); void Select(int i, uint flags);
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetNameFromIDList(IntPtr pidl, uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);

    static dynamic Window()
    {
        dynamic all = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
        object where = 0, root = null;
        int h = 0;
        return all.FindWindowSW(ref where, ref root, 8, ref h, 1);
    }
    static IView ViewOf(object window)
    {
        object view;
        ((IBrowser)((IServices)window).QueryService(new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"), typeof(IBrowser).GUID)).QueryActiveShellView(out view);
        return (IView)view;
    }

    class State { public List<string> Chosen = new List<string>(); public int IconSize = 48; public string Sort = ""; }

    // what is under the pointer is chosen, as with a click; null: File Explorer does not answer
    static State Look(Point at)
    {
        dynamic w = Window();
        IView v = ViewOf((object)w);
        dynamic doc = w.Document;
        var s = new State();
        try { s.IconSize = (int)doc.IconSize; } catch (Exception) { }
        try { s.Sort = (string)doc.SortColumns; } catch (Exception) { }
        IntPtr list = Program.DesktopList();
        if (list == IntPtr.Zero || !Native.IsWindowVisible(list)) { return s; }
        var p = new Native.POINT { X = at.X, Y = at.Y };
        ScreenToClient(list, ref p);
        var gap = new Native.POINT();
        v.Spacing(ref gap);
        int icon = (int)(s.IconSize * scale), n, hit = -1;
        string name = null;
        v.Count(2, out n);
        for (int i = 0; i < n && hit < 0; i++)
        {
            IntPtr id;
            v.Item(i, out id);
            try
            {
                Native.POINT q;
                v.Position(id, out q);
                int side = Math.Max(0, (gap.X - icon) / 2 - 2), label = q.Y + icon;
                bool onIcon = p.X >= q.X - 6 && p.X < q.X + icon + 6 && p.Y >= q.Y - 4 && p.Y <= label;
                bool onName = p.X >= q.X - side && p.X < q.X + icon + side && p.Y > label && p.Y < q.Y + Math.Min(gap.Y - 4, icon + (int)(42 * scale));
                if (onIcon || onName) { hit = i; SHGetNameFromIDList(id, 0x80028000, out name); }
            }
            finally { Marshal.FreeCoTaskMem(id); }
        }
        if (hit < 0) { try { v.Select(-1, 4); } catch (Exception) { try { v.Select(0, 4); v.Select(0, 0); } catch (Exception) { } } return s; }
        foreach (dynamic x in doc.SelectedItems()) { s.Chosen.Add((string)x.Path); }
        if (name != null && !s.Chosen.Contains(name, StringComparer.OrdinalIgnoreCase)) { v.Select(hit, 1 | 4 | 16); s.Chosen = new List<string> { name }; }
        return s;
    }

    // on a thread that may wait for File Explorer
    static void Ask(Action act)
    {
        var t = new Thread(() => { try { act(); } catch (Exception ex) { Log.Write("desktop: " + ex.Message); } }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    static Holder holder;
    class Holder : Form
    {
        public ContextMenuStrip Menu0;
        public Holder() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Size = new Size(1, 1); Opacity = 0.01; Text = "JanOS Desktop Menu"; }
        // the pointer goes through it: it is where the click was, and the next click there is for the desktop
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x20 | 0x80000; return cp; } }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Menu0 != null && !Menu0.IsDisposed && Menu0.Visible) { Menu0.Close(); } }
    }

    static void Close()
    {
        var m = holder == null ? null : holder.Menu0;
        if (m == null || m.IsDisposed) { return; }
        foreach (var i in m.Items.OfType<ToolStripMenuItem>()) { if (i.HasDropDownItems && i.DropDown.Visible) { i.DropDown.Close(); } }
        m.Close();
    }

    public static void Open(Point at)
    {
        Close();
        Ask(() =>
        {
            State s = null;
            try { s = Look(at); } catch (Exception ex) { Log.Write("desktop menu: " + ex.Message); }
            ui.BeginInvoke(new Action(() => { if (s == null) { Windows0(at); } else { Show(at, s); } }));
        });
    }

    static string Folder { get { return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } }

    static void Show(Point at, State s)
    {
        if (holder == null) { holder = new Holder(); }
        holder.Bounds = new Rectangle(at, new Size(1, 1));
        if (!holder.Visible) { holder.Show(); }
        WinKey.Front(holder.Handle);
        var m = Menus.New();
        holder.Menu0 = m;
        if (s.Chosen.Count > 0) { ItemMenu(m, at, s); } else { BlankMenu(m, at, s); }
        m.Closed += (a, b) => { if (holder.Menu0 == m) { holder.Menu0 = null; } if (Program.DeskTest) { Log.Write("desktop menu closed: " + b.CloseReason); } };
        Menus.Once(m);
        m.Show(at);
        if (Program.DeskTest) { Log.Write("desktop menu: " + m.Items.Count + " items, visible " + m.Visible + ", at " + m.Bounds + ", front " + (Native.GetForegroundWindow() == holder.Handle)); }
    }

    static void ItemMenu(ContextMenuStrip m, Point at, State s)
    {
        var l = s.Chosen;
        if (l.Any(p => p.StartsWith("::")))
        {
            // This PC, the Trash and others that are not files
            bool trash = l.Count == 1 && l[0].StartsWith("::{645FF040", StringComparison.OrdinalIgnoreCase);
            Menus.Add(m, "Open", () => { foreach (string p in l) { if (trash && FilesWindow.On) { FilesWindow.Open("trash", scale); } else { Apps.Open("explorer.exe", File.Exists(p) || Directory.Exists(p) ? "\"" + p + "\"" : "shell:" + p); } } });
            if (trash) { Menus.Line(m); Menus.Add(m, "Empty Trash\u2026", () => { Native.SHEmptyRecycleBin(holder.Handle, null, 0); if (DockBar.Current != null) { DockBar.Current.SoonRefresh(); } }); }
        }
        else
        {
            FileMenu.Fill(m, new FileMenu.Of
            {
                Paths = l, Owner = holder, Scale = scale,
                Open = () => { foreach (string p in l) { if (Directory.Exists(p) && FilesWindow.On) { FilesWindow.Open(p, scale); } else { Apps.Open(p); } } },
                Rename = () => Edit(l[0]),
                Look = () => QuickLook.Toggle(null, l[0], scale)
            });
        }
        Menus.Line(m);
        Menus.Add(m, "Show More Options", () => Windows0(at));
    }

    static void BlankMenu(ContextMenuStrip m, Point at, State s)
    {
        Menus.Add(m, "New Folder", () => { string p = FileMenu.Unused(Folder, "untitled folder", ""); Directory.CreateDirectory(p); Edit(p); });
        var n = Menus.Sub(m, "New File");
        foreach (string k in new[] { "Text Document|.txt", "Rich Text Document|.rtf", "Markdown File|.md", "Web Page|.html" })
        {
            var q = k.Split('|');
            Menus.Add(n, q[0], () => { string p = FileMenu.Unused(Folder, "untitled", q[1]); File.WriteAllText(p, q[1] == ".rtf" ? "{\\rtf1\\ansi }" : "", Encoding.ASCII); Edit(p); });
        }
        Menus.Add(m, "Paste", () => FilesWindow.FromClipboard(holder.Handle, Folder, null), null).Enabled = Clipboard.ContainsFileDropList();
        Menus.Line(m);
        Menus.Add(m, "Get Info", () => FileWork.Info(holder.Handle, Folder));
        Menus.Add(m, "Change Wallpaper\u2026", () => SettingsWindow.Show("wallpaper", scale));
        Menus.Add(m, "Desktop && Dock Settings\u2026", () => SettingsWindow.Show("dock", scale));
        Menus.Add(m, "Display Settings\u2026", () => SettingsWindow.Show("displays", scale));
        Menus.Line(m);
        var v = Menus.Sub(m, "View");
        foreach (string k in new[] { "Large Icons|96", "Medium Icons|48", "Small Icons|32" })
        {
            var q = k.Split('|');
            int size = int.Parse(q[1]);
            Menus.Add(v, (s.IconSize == size ? "\u2713 " : "") + q[0], () => Ask(() => { dynamic w = Window(); dynamic d = w.Document; d.IconSize = size; }));
        }
        Menus.Line(v);
        IntPtr list = Program.DesktopList();
        bool shown = list != IntPtr.Zero && Native.IsWindowVisible(list);
        Menus.Add(v, (shown ? "\u2713 " : "") + "Show Desktop Icons", () => Program.DesktopIcons(!shown));
        var by = Menus.Sub(m, "Sort By");
        foreach (string k in new[] { "Name|System.ItemNameDisplay|", "Kind|System.ItemTypeText|", "Date Modified|System.DateModified|-", "Size|System.Size|-" })
        {
            var q = k.Split('|');
            Menus.Add(by, ((s.Sort ?? "").Contains(q[1]) ? "\u2713 " : "") + q[0], () => Ask(() => { dynamic w = Window(); dynamic d = w.Document; d.SortColumns = "prop:" + q[2] + q[1] + ";"; }));
        }
        Menus.Add(m, "Refresh", () => Ask(() => { dynamic w = Window(); w.Refresh(); }));
        Menus.Line(m);
        Menus.Add(m, "Undo", () => { Focus(); Apps.Keys(0x11, 0x5A); });
        if (FileMenu.Shows("capture"))
        {
            var c = Menus.Sub(m, "Screen Capture");
            Menus.Add(c, "Capture Selected Portion\u2026", () => Apps.Open("ms-screenclip:"));
            Menus.Add(c, "Capture Entire Screen", () => { var t = new System.Windows.Forms.Timer { Interval = 350 }; t.Tick += (a, b) => { t.Dispose(); Capture(); }; t.Start(); });
        }
        if (FileMenu.Shows("launch")) { Menus.Add(m, "Open in Terminal", () => FileMenu.Terminal(Folder)); }
        Menus.Line(m);
        Menus.Add(m, "Show More Options", () => Windows0(at));
    }

    static void Capture()
    {
        try
        {
            var r = SystemInformation.VirtualScreen;
            string p = FileMenu.Unused(Folder, "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd 'at' HH.mm.ss", CultureInfo.InvariantCulture), ".png");
            using (var b = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb)) { using (var g = Graphics.FromImage(b)) { g.CopyFromScreen(r.Location, Point.Empty, r.Size); } b.Save(p, ImageFormat.Png); }
            NoticeBoard.Add("Screenshot", "Saved to the desktop", Path.GetFileName(p), p);
        }
        catch (Exception ex) { Log.Write("screenshot: " + ex.Message); }
    }

    static void Focus()
    {
        IntPtr list = Program.DesktopList();
        if (list != IntPtr.Zero) { WinKey.Front(GetAncestor(list, 2)); }
    }

    // the name of a file on the desktop can be typed, as after F2; a new one takes File Explorer a moment to show
    static void Edit(string path)
    {
        Focus();
        Ask(() =>
        {
            for (int k = 0; k < 20; k++)
            {
                dynamic w = Window();
                dynamic d = w.Document;
                foreach (dynamic i in d.Folder.Items())
                {
                    if (!path.Equals((string)i.Path, StringComparison.OrdinalIgnoreCase)) { continue; }
                    try { d.SelectItem(i, 3 | 4 | 8 | 16); return; } catch (Exception) { }
                }
                Thread.Sleep(100);
            }
            Log.Write("desktop: the new item is not shown yet");
        });
    }
}

// what JanOS Protect wrote in its log, for its page in Settings
static class Shield
{
    public static readonly string LogFile = Path.Combine(Path.GetDirectoryName(Prefs.FilePath), @"protect\protect.log");
    public static bool Running;
    public static int Blocked;
    public static List<string[]> Last = new List<string[]>();       // kind (B blocked, S suspicious), day, file, why
    static DateTime read, seen;

    public static void Forget() { seen = DateTime.MinValue; }
    // the shield runs as a small program or, where Windows does not let that run, as a script; both hold this name
    public static bool On()
    {
        try { Mutex m; if (Mutex.TryOpenExisting("Local\\JanOSProtect", out m)) { m.Dispose(); return true; } }
        catch (UnauthorizedAccessException) { return true; }
        var p = Process.GetProcessesByName("JanOSProtect");
        foreach (var x in p) { x.Dispose(); }
        return p.Length > 0;
    }
    // an older JanOS Protect beside this desktop has no "protect check"
    static bool? can;
    public static bool CanCheck
    {
        get
        {
            if (!can.HasValue)
            {
                try { can = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Prefs.FilePath), @"app\src\protect.ps1")).Contains("Invoke-ProtectCheck"); } catch (Exception) { can = false; }
            }
            return can.Value;
        }
    }
    public static void Read()
    {
        if ((DateTime.UtcNow - seen).TotalSeconds < 3) { return; }
        seen = DateTime.UtcNow;
        Running = On();
        try
        {
            var t = File.GetLastWriteTimeUtc(LogFile);
            if (t == read) { return; }
            read = t;
            var l = new List<string[]>();
            int n = 0;
            if (File.Exists(LogFile))
            {
                foreach (string line in File.ReadAllLines(LogFile))
                {
                    var m = Regex.Match(line, @"^(\d{4}-\d\d-\d\d) \S+ (BLOCKED|FOUND|SUSPICIOUS) (.*) : (.*?)( \((moved|could not).*)?$");
                    if (!m.Success) { continue; }
                    bool bad = m.Groups[2].Value != "SUSPICIOUS";
                    if (bad) { n++; }
                    string what = m.Groups[4].Value, why = m.Groups[3].Value, name = what;
                    try { if (what.IndexOf(":\\", StringComparison.Ordinal) == 1 && !why.StartsWith("new sign-in")) { name = Path.GetFileName(what); } } catch (Exception) { }
                    l.Add(new[] { bad ? "B" : "S", m.Groups[1].Value, name, char.ToUpper(why[0]) + why.Substring(1) });
                }
            }
            l.Reverse();
            Last = l.Take(5).ToList();
            Blocked = n;
        }
        catch (Exception ex) { Log.Write("protect page: " + ex.Message); }
    }
}

// ---------------------------------------------------------------- the touchpad
// Windows 11 24H2 and newer let a program read and change the touchpad's settings (TOUCHPAD_PARAMETERS, 11 numbers).
static class Touchpad
{
    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint size, int[] value, uint winIni);
    static int[] Read() { var v = new int[11]; v[0] = 1; return SystemParametersInfo(0xAE, 44, v, 0) ? v : null; }
    static void Write(Action<int[]> change)
    {
        var v = Read();
        if (v == null) { return; }
        change(v);
        if (!SystemParametersInfo(0xAF, 44, v, 3)) { Log.Write("touchpad: Windows did not take the change, error " + Marshal.GetLastWin32Error()); }
    }
    public static bool There { get { var v = Read(); return v != null && (v[3] & 1) != 0; } }
    public const int WithMouse = 0, Taps = 2, TapDrag = 3, TwoFingerTap = 4, Corner = 5, Scroll = 7, Zoom = 8, Reversed = 9;
    public static bool Get(int bit) { var v = Read(); return v != null && (v[4] & (1 << bit)) != 0; }
    public static void Set(int bit, bool on) { Write(v => v[4] = on ? v[4] | (1 << bit) : v[4] & ~(1 << bit)); }
    public static int Speed { get { var v = Read(); return v == null ? 10 : v[6]; } set { Write(v => v[6] = Math.Max(1, Math.Min(20, value))); } }
    public static int Touch { get { var v = Read(); return v == null ? 2 : Math.Max(0, Math.Min(3, v[5])); } set { Write(v => v[5] = value); } }     // 0 the lightest touch - 3 the firmest
}

// ---------------------------------------------------------------- Files
// JanOS's own file window: a sidebar of places, icons or a list, search, and the usual work with files (open, rename,
// copy, move, drag, Trash, Put Back). Space shows a quick look at a file. It replaces File Explorer in the Dock, on
// Windows+E and for Downloads and the Trash (files=0 gives those back to File Explorer).
class FilesWindow : Form
{
    public const int IconSize = 64;
    class Entry { public string Name, Path, Kind, From; public bool Folder, Cloud, App; public long Size = -1; public DateTime When; }
    class Place { public string Name, Glyph, Where; public int Group; }
    static readonly List<FilesWindow> all = new List<FilesWindow>();
    public static float UiScale = 1;
    public static bool On { get { return Prefs.Get("files", "1") != "0"; } }

    public static string Downloads
    {
        get
        {
            string d = Reg.Get(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders", "{374DE290-123F-4565-9164-39C4925E467B}", null) as string;
            d = d == null ? null : Environment.ExpandEnvironmentVariables(d);
            return d != null && Directory.Exists(d) ? d : Path.Combine(Home, "Downloads");
        }
    }
    static string Home { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }

    public static void Open(string where, float scale) { Open(where, scale, null); }
    static void Open(string where, float scale, string select)
    {
        UiScale = scale;
        // a window that shows this place already comes to the front
        string real = where == "home" ? Home : where;
        var w = all.FirstOrDefault(f => !f.IsDisposed && f.here.Equals(real, StringComparison.OrdinalIgnoreCase));
        if (w == null) { w = new FilesWindow(scale); w.Go(real, false); }
        if (select != null) { w.toSelect = select; w.Load(); }
        w.Front();
    }

    // from the Dock and Windows+E: the window used last, or a new one
    public static void Bring(float scale)
    {
        if (!On) { Apps.Open(Apps.Explorer); return; }
        var w = all.LastOrDefault(f => !f.IsDisposed);
        if (w != null) { w.Front(); } else { Open("home", scale); }
    }

    public static void Reveal(string path)
    {
        if (On && (File.Exists(path) || Directory.Exists(path))) { Open(Path.GetDirectoryName(path) ?? path, UiScale, path); }
        else { Apps.Open("explorer.exe", "/select,\"" + path + "\""); }
    }

    public static bool Picture(string file)
    {
        var w = all.LastOrDefault(f => !f.IsDisposed && f.Visible);
        if (w == null) { return false; }
        using (var img = new Bitmap(w.ClientSize.Width, w.ClientSize.Height)) { w.DrawToBitmap(img, new Rectangle(Point.Empty, img.Size)); img.Save(file, ImageFormat.Png); }
        return true;
    }
    public static void PaintHidden() { foreach (var w in all.ToList()) { using (var img = new Bitmap(w.ClientSize.Width, w.ClientSize.Height)) { w.DrawToBitmap(img, new Rectangle(Point.Empty, img.Size)); } } }
    public static void TestLook(string file) { var w = all.LastOrDefault(); if (w != null) { w.Select(file); w.Look(); } }

    readonly float scale;
    readonly Font font, side, small, title, semibold;
    readonly TextField find = new TextField();
    readonly List<KeyValuePair<Rectangle, Action>> clicks = new List<KeyValuePair<Rectangle, Action>>();
    readonly List<KeyValuePair<Rectangle, string>> drops = new List<KeyValuePair<Rectangle, string>>();   // folders in the sidebar
    readonly Stack<string> back = new Stack<string>(), ahead = new Stack<string>();
    readonly System.Windows.Forms.Timer again = new System.Windows.Forms.Timer { Interval = 300 }, findSoon = new System.Windows.Forms.Timer { Interval = 220 };
    List<Entry> entries = new List<Entry>();
    List<Place> places = new List<Place>();
    readonly HashSet<string> chosen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Bitmap> pictures = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static HashSet<string> cut = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    FileSystemWatcher watcher;
    string here = "", message = "", free = "", toSelect, typed = "", dropOver;
    int seq, focus = -1, anchor = -1, typedAt, contentH;
    bool list, finding, loading, hidden, band, mayDrag;
    string sort = "name";
    bool sortDown;
    float scroll, goal;
    Point mouse = new Point(-1, -1), pressAt, bandTo;
    TextBox editor;
    Entry editing;

    int S(float v) { return (int)Math.Round(v * scale); }
    int SideW { get { return S(222); } }
    Rectangle View { get { return new Rectangle(SideW + S(10), S(64), ClientSize.Width - SideW - S(18), ClientSize.Height - S(64) - S(30)); } }
    int HeadH { get { return list ? S(28) : 0; } }
    int RowH { get { return S(30); } }
    int Cols { get { return Math.Max(1, (View.Width - S(12)) / S(136)); } }
    int CellW { get { return (View.Width - S(12)) / Cols; } }
    int CellH { get { return S(128); } }
    bool Real { get { return here.Length > 2 && (here[1] == ':' || here.StartsWith(@"\\")); } }    // a folder on a disk, not Recents, Trash...
    bool Finding { get { return finding && find.Text.Trim().Length > 0; } }

    static Color Pick(int dark, int light) { int c = Theme.Dark ? dark : light; return Color.FromArgb(255, (c >> 16) & 255, (c >> 8) & 255, c & 255); }
    static Color Bg { get { return Pick(0x1E1E20, 0xFFFFFF); } }
    static Color Ink { get { return Pick(0xF0F0F2, 0x1C1C1E); } }
    static Color Dim { get { return Pick(0x98989E, 0x7C7C82); } }
    static Color Soft(int a) { return Theme.Dark ? Color.FromArgb(a, 255, 255, 255) : Color.FromArgb(a * 2 / 3, 0, 0, 0); }

    FilesWindow(float scale)
    {
        this.scale = scale;
        Text = "Files";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        KeyPreview = true;
        AllowDrop = !Program.Hidden;
        font = new Font("Segoe UI", S(13.5f), GraphicsUnit.Pixel);
        side = new Font("Segoe UI", S(14), GraphicsUnit.Pixel);
        small = new Font("Segoe UI Semibold", S(12), GraphicsUnit.Pixel);
        semibold = new Font("Segoe UI Semibold", S(13), GraphicsUnit.Pixel);
        title = new Font("Segoe UI Semibold", S(16.5f), GraphicsUnit.Pixel);
        var area = Displays.Free(Displays.Here);
        MinimumSize = new Size(S(560), S(360));
        // as big as the screen it is on when it is made large
        Move += (s, e) =>
        {
            if (WindowState != FormWindowState.Normal || Program.Hidden) { return; }
            var on = Displays.At(new Point(Left + Width / 2, Top + Height / 2));
            var free = Displays.Free(on);
            var full = new Rectangle(free.X - on.X, free.Y - on.Y, free.Width, free.Height);
            if (MaximizedBounds != full) { MaximizedBounds = full; }
        };
        Size = new Size(Math.Min(S(950), area.Width - S(40)), Math.Min(S(620), area.Height - S(40)));
        int step = all.Count % 6 * S(26);
        Location = Program.Hidden ? new Point(-32000, -32000) : new Point(area.Left + (area.Width - Width) / 2 + step, area.Top + (area.Height - Height) / 2 + step);
        ShowInTaskbar = !Program.Hidden;
        try { using (var b = new Bitmap(Tiles.Get("janos:files", 32))) { Icon = Icon.FromHandle(b.GetHicon()); } } catch (Exception) { }
        list = Prefs.Get("files_view", "icons") == "list";
        hidden = Prefs.Get("files_hidden", "0") == "1";
        string s0 = Prefs.Get("files_sort", "name");
        sortDown = s0.EndsWith("-");
        sort = s0.TrimEnd('-');
        again.Tick += (s, e) => { again.Stop(); Load(); };
        findSoon.Tick += (s, e) => { findSoon.Stop(); Load(); };
        find.Changed += () => { findSoon.Stop(); findSoon.Start(); Invalidate(); };
        all.Add(this);
        Action tagged = () => Ui(() => { ReadPlaces(); if (here.StartsWith("tag")) { Load(); } });
        Tags.Changed += tagged;
        FormClosed += (s, e) => { Tags.Changed -= tagged; all.Remove(this); again.Stop(); findSoon.Stop(); if (watcher != null) { watcher.Dispose(); } QuickLook.CloseFor(this); };
        Activated += (s, e) => { all.Remove(this); all.Add(this); Invalidate(); };
        Deactivate += (s, e) => Invalidate();
        Resize += (s, e) => { ScrollTo(goal, true); Invalidate(); };
        ReadPlaces();
    }

    protected override bool ShowWithoutActivation { get { return Program.Hidden; } }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; cp.Style |= 0x00020000 | 0x00010000; return cp; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ReadPlaces();   // again: the drives come from another thread, which needs the window
        int round = 2;
        Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
    }

    void Front()
    {
        if (!Visible) { Show(); }
        if (Program.Hidden) { return; }
        if (WindowState == FormWindowState.Minimized) { Native.ShowWindow(Handle, 9); }
        Activate();
        Native.SetForegroundWindow(Handle);
    }

    // the top strip moves the window, its edges change its size
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x219) { again.Stop(); again.Start(); ReadPlaces(); }      // a drive came or went
        base.WndProc(ref m);
        if (m.Msg != 0x84 || m.Result.ToInt32() != 1) { return; }
        var p = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
        int e = S(5);
        if (WindowState == FormWindowState.Normal)
        {
            bool l = p.X < e, r = p.X >= ClientSize.Width - e, t = p.Y < e, b = p.Y >= ClientSize.Height - e;
            int at = t ? (l ? 13 : r ? 14 : 12) : b ? (l ? 16 : r ? 17 : 15) : l ? 10 : r ? 11 : 0;
            if (at != 0) { m.Result = new IntPtr(at); return; }
        }
        if (p.Y < S(60) && !clicks.Any(c => c.Key.Contains(p))) { m.Result = new IntPtr(2); }
    }

    void Ui(Action a) { try { if (IsHandleCreated && !IsDisposed) { BeginInvoke(a); } } catch (Exception) { } }

    // ---- places
    void ReadPlaces()
    {
        Func<Environment.SpecialFolder, string> F = f => Environment.GetFolderPath(f);
        var p = new List<Place> {
            new Place { Name = "Recents", Glyph = "\uE823", Where = "recents", Group = 0 },
            new Place { Name = "Applications", Glyph = "\uE71D", Where = "applications", Group = 1 },
            new Place { Name = "Downloads", Glyph = "\uE896", Where = Downloads, Group = 1 },
            new Place { Name = "Movies", Glyph = "\uE8B2", Where = F(Environment.SpecialFolder.MyVideos), Group = 1 },
            new Place { Name = "Music", Glyph = "\uE8D6", Where = F(Environment.SpecialFolder.MyMusic), Group = 1 },
            new Place { Name = "Pictures", Glyph = "\uE8B9", Where = F(Environment.SpecialFolder.MyPictures), Group = 1 },
            new Place { Name = "Desktop", Glyph = "\uE7F4", Where = F(Environment.SpecialFolder.DesktopDirectory), Group = 1 },
            new Place { Name = "Documents", Glyph = "\uE8A5", Where = F(Environment.SpecialFolder.MyDocuments), Group = 1 },
            new Place { Name = Path.GetFileName(Home), Glyph = "\uE80F", Where = Home, Group = 1 } };
        p.RemoveAll(x => string.IsNullOrEmpty(x.Where));
        string cloud = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrEmpty(cloud) && Directory.Exists(cloud)) { p.Add(new Place { Name = "OneDrive", Glyph = "\uE753", Where = cloud, Group = 2 }); }
        places = p;
        Invalidate();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var d = new List<Place>();
            foreach (var x in DriveInfo.GetDrives())
            {
                try
                {
                    if (!x.IsReady) { continue; }
                    string label = x.VolumeLabel.Length > 0 ? x.VolumeLabel : (x.DriveType == DriveType.Removable ? "USB drive" : x.DriveType == DriveType.Network ? "Network drive" : "Local Disk");
                    d.Add(new Place { Name = label + " (" + x.Name.TrimEnd('\\') + ")", Glyph = x.DriveType == DriveType.Removable ? "\uE88E" : "\uEDA2", Where = x.Name, Group = 2 });
                }
                catch (Exception) { }
            }
            d.Add(new Place { Name = "Trash", Glyph = "\uE74D", Where = "trash", Group = 2 });
            for (int i = 0; i < Tags.Names.Length; i++) { if (Tags.Used(i)) { d.Add(new Place { Name = Tags.Names[i], Glyph = "", Where = "tag:" + i, Group = 3 }); } }
            Ui(() => { places = p.Concat(d).ToList(); Invalidate(); });
        });
    }

    string PlaceName(string where)
    {
        if (where == "recents") { return "Recents"; }
        if (where == "applications") { return "Applications"; }
        if (where == "trash") { return "Trash"; }
        if (where == "tags") { return "Tags"; }
        if (where.StartsWith("tag:")) { return Tags.Names[where[4] - '0']; }
        var p = places.FirstOrDefault(x => x.Where.TrimEnd('\\').Equals(where.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        if (p != null) { return p.Name; }
        string n = Path.GetFileName(where.TrimEnd('\\'));
        return n.Length > 0 ? n : where;
    }

    void Go(string to, bool keep = true)
    {
        if (to.Length == 2 && to[1] == ':') { to += "\\"; }
        if (keep && here.Length > 0 && !to.Equals(here, StringComparison.OrdinalIgnoreCase)) { back.Push(here); ahead.Clear(); }
        Arrive(to);
    }

    void Arrive(string to)
    {
        EndEdit(false);
        here = to;
        finding = false;
        find.Set("");
        findSoon.Stop();
        chosen.Clear();
        focus = anchor = -1;
        scroll = goal = 0;
        entries = new List<Entry>();
        Text = PlaceName(to);
        Watch();
        Load();
    }

    void Watch()
    {
        if (watcher != null) { watcher.Dispose(); watcher = null; }
        if (!Real) { return; }
        try
        {
            watcher = new FileSystemWatcher(here) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
            Action soon = () => Ui(() => { if (!again.Enabled) { again.Start(); } });
            watcher.Changed += (s, e) => soon();
            watcher.Created += (s, e) => soon();
            watcher.Deleted += (s, e) => soon();
            watcher.Renamed += (s, e) => soon();
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Write("files watch: " + ex.Message); }
    }

    // ---- reading a place, in the background
    new void Load()
    {
        int my = ++seq;
        string where = here, q = finding ? find.Text.Trim() : "";
        bool all0 = hidden;
        loading = true;
        ThreadStart read = () =>
        {
            string err = "", room = "";
            List<Entry> found;
            try { found = q.Length > 0 ? Find(where, q, all0) : List(where, all0); }
            catch (UnauthorizedAccessException) { found = new List<Entry>(); err = "This folder cannot be opened: this account has no permission."; }
            catch (DirectoryNotFoundException) { found = new List<Entry>(); err = "This folder is not there any more."; }
            catch (Exception ex) { found = new List<Entry>(); err = ex.Message; }
            try { if (where.Length > 1 && where[1] == ':') { room = ThisPC.Size(new DriveInfo(where.Substring(0, 2)).AvailableFreeSpace) + " available"; } } catch (Exception) { }
            Ui(() =>
            {
                if (my != seq) { return; }
                loading = false;
                message = err;
                free = room;
                entries = Sorted(found);
                chosen.RemoveWhere(c => !entries.Any(x => x.Path.Equals(c, StringComparison.OrdinalIgnoreCase)));
                if (toSelect != null) { Select(toSelect); toSelect = null; }
                ScrollTo(goal, true);
                Invalidate();
            });
        };
        // Recents and the Trash are read through the shell, which wants such a thread
        var t = new Thread(read) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Invalidate();
    }

    static List<Entry> List(string where, bool hidden)
    {
        if (where == "applications") { return AppList(); }
        if (where == "recents") { return ShellList("shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}", false); }
        if (where == "trash") { return ShellList("shell:RecycleBinFolder", true); }
        if (where.StartsWith("tag")) { return Tags.With(where == "tags" ? -1 : where[4] - '0').Where(p => File.Exists(p) || Directory.Exists(p)).Select(p => Make(Directory.Exists(p) ? (FileSystemInfo)new DirectoryInfo(p) : new FileInfo(p))).ToList(); }
        var l = new List<Entry>();
        foreach (var i in new DirectoryInfo(where).EnumerateFileSystemInfos())
        {
            var a = i.Attributes;
            if ((a & FileAttributes.System) != 0 && (a & FileAttributes.Hidden) != 0) { continue; }
            if (!hidden && ((a & FileAttributes.Hidden) != 0 || i.Name.StartsWith("."))) { continue; }
            l.Add(Make(i));
        }
        return l;
    }

    static Entry Make(FileSystemInfo i)
    {
        bool dir = (i.Attributes & FileAttributes.Directory) != 0;
        var e = new Entry { Name = i.Name, Path = i.FullName, Folder = dir, When = i.LastWriteTime, Kind = dir ? "Folder" : SearchBox.TypeName(i.FullName),
            Cloud = ((int)i.Attributes & (0x400000 | 0x1000)) != 0 };       // kept online: nothing is downloaded for a picture of it
        if (!dir) { try { e.Size = ((FileInfo)i).Length; } catch (Exception) { } }
        string ext = Path.GetExtension(i.Name);
        if (!dir && (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase))) { e.Name = Path.GetFileNameWithoutExtension(i.Name); e.Kind = "Shortcut"; }
        return e;
    }

    static List<Entry> AppList()
    {
        if (AppIndex.All.Count == 0)
        {
            var ready = new ManualResetEvent(false);
            Action ok = () => ready.Set();
            AppIndex.Loaded += ok;
            AppIndex.Refresh();
            ready.WaitOne(15000);
            AppIndex.Loaded -= ok;
        }
        return AppIndex.All.Where(a => !Regex.IsMatch((a.Target ?? "") + "|" + a.Id, @"\.(html?|url|txt|pdf|rtf|chm|cmd)(\||$)|https?:", RegexOptions.IgnoreCase))
            .Select(a => new Entry { Name = a.Name, Path = a.Id, Kind = "Application", App = true }).ToList();
    }

    static List<Entry> ShellList(string where, bool trash)
    {
        var l = new List<Entry>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
        try
        {
            dynamic folder = shell.NameSpace(where);
            foreach (dynamic i in folder.Items())
            {
                string path = i.Path;
                bool dir = i.IsFolder && Directory.Exists(path);
                if (!trash && (dir || !File.Exists(path))) { continue; }
                Entry e;
                if (trash)
                {
                    e = new Entry { Name = i.Name, Path = path, Folder = dir, Kind = dir ? "Folder" : SearchBox.TypeName(path) };
                    e.From = i.ExtendedProperty("System.Recycle.DeletedFrom") as string;
                    object when = i.ExtendedProperty("System.Recycle.DateDeleted");
                    if (when is DateTime) { e.When = ((DateTime)when).ToLocalTime(); }
                    if (!dir) { try { e.Size = new FileInfo(path).Length; } catch (Exception) { } }
                }
                else { e = Make(new FileInfo(path)); }
                l.Add(e);
            }
        }
        finally { Marshal.ReleaseComObject(shell); }
        return l;
    }

    // names in this place that match, then the rest of the account's files from Windows' search index
    static List<Entry> Find(string where, string q, bool hidden)
    {
        var l = List(where, hidden).Where(e => e.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
        if (where == "applications" || where == "trash") { return l; }
        var seen = new HashSet<string>(l.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        foreach (var f in FileSearch.Find(q, 80))
        {
            if (!seen.Add(f[0])) { continue; }
            if (Directory.Exists(f[0])) { l.Add(Make(new DirectoryInfo(f[0]))); } else if (File.Exists(f[0])) { l.Add(Make(new FileInfo(f[0]))); }
        }
        return l;
    }

    List<Entry> Sorted(List<Entry> l)
    {
        if (here == "recents" && !Finding && sort == "name") { return l; }           // newest first, as Windows gives them
        Comparison<Entry> by = (a, b) => FileWork.StrCmpLogicalW(a.Name, b.Name);
        Comparison<Entry> first = by;
        if (sort == "date") { first = (a, b) => b.When.CompareTo(a.When); }
        else if (sort == "size") { first = (a, b) => b.Size.CompareTo(a.Size); }
        else if (sort == "kind") { first = (a, b) => string.Compare(a.Kind, b.Kind, StringComparison.CurrentCultureIgnoreCase); }
        int turn = sortDown ? -1 : 1;
        l.Sort((a, b) =>
        {
            if (a.Folder != b.Folder) { return a.Folder ? -1 : 1; }
            int c = first(a, b) * turn;
            return c != 0 ? c : by(a, b);
        });
        return l;
    }

    void SortBy(string how)
    {
        if (sort == how) { sortDown = !sortDown; } else { sort = how; sortDown = false; }
        Prefs.Set("files_sort", sort + (sortDown ? "-" : ""));
        entries = Sorted(entries);
        Invalidate();
    }

    // ---- pictures of files: thumbnails and icons, made in the background and kept (at most 500)
    Bitmap PictureOf(Entry e, int size)
    {
        if (e.App) { var a = Tiles.Ready(e.Path, size); if (a == null) { Tiles.Later(e.Path, size, () => Ui(Invalidate)); } return a; }
        string ext = Path.GetExtension(e.Path).ToLowerInvariant();
        bool own = e.Folder || ext.Length == 0 || Array.IndexOf(new[] { ".exe", ".lnk", ".url", ".ico" }, ext) >= 0;
        bool thumb = !e.Folder && !e.Cloud && size > S(24) && Array.IndexOf(new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".avif", ".heic", ".tif", ".tiff", ".svg", ".mp4", ".mov", ".mkv", ".avi", ".webm", ".pdf", ".psd" }, ext) >= 0;
        string key = (own || thumb ? e.Path + "|" + e.When.Ticks : ext) + "|" + size;
        Bitmap b;
        lock (pictures)
        {
            if (pictures.TryGetValue(key, out b)) { return b; }
            if (!asked.Add(key)) { return null; }
        }
        string path = e.Path;
        string place = here;
        Tiles.Work(() =>
        {
            Bitmap made = null;
            // a folder left behind: its pictures are not needed any more
            if (place == here) { made = (e.Folder ? Tiles.FolderPicture(path, size) : null) ?? (thumb ? Icons.Thumbnail(path, size) : Icons.Raw(path, size)); }
            lock (pictures)
            {
                asked.Remove(key);
                if (made != null) { if (pictures.Count > 500) { pictures.Clear(); } pictures[key] = made; }
            }
            Ui(Invalidate);
        });
        return null;
    }

    // ---- drawing
    void Hot(Rectangle r, Action a) { clicks.Add(new KeyValuePair<Rectangle, Action>(r, a)); }
    void Fill(Graphics g, RectangleF r, float round, Color c) { using (var p = Theme.Round(r, round)) using (var b = new SolidBrush(c)) { g.FillPath(b, p); } }
    void Write(Graphics g, string t, Font f, Color c, Rectangle r, TextFormatFlags more = 0)
    {
        TextRenderer.DrawText(g, t, f, r, c, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | ((more & TextFormatFlags.WordBreak) != 0 ? 0 : TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter) | more);
    }
    void Symbol(Graphics g, string s, Rectangle r, float px, Color c)
    {
        using (var f = new Font(Glyphs.IconFont, S(px), GraphicsUnit.Pixel))
        using (var b = new SolidBrush(c))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) { var h = g.TextRenderingHint; g.TextRenderingHint = TextRenderingHint.AntiAlias; g.DrawString(s, f, b, r, fmt); g.TextRenderingHint = h; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        clicks.Clear();
        drops.Clear();
        DrawEntries(g);
        DrawSidebar(g);
        DrawToolbar(g);
        DrawStatus(g);
        using (var p = new Pen(Soft(56))) { g.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1); }
    }

    void DrawSidebar(Graphics g)
    {
        var r = new Rectangle(S(8), S(8), SideW - S(8), ClientSize.Height - S(16));
        using (var path = Theme.Round(r, S(16)))
        using (var b = new SolidBrush(Pick(0x29292C, 0xF3F4F7)))
        using (var p = new Pen(Soft(34))) { g.FillPath(b, path); g.DrawPath(p, path); }
        Color[] dots = { Color.FromArgb(255, 95, 87), Color.FromArgb(254, 188, 46), Color.FromArgb(40, 200, 64) };
        Action[] acts = { Close, () => Apps.Minimize(Handle), () => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized };
        string[] marks = { "\u00D7", "\u2212", "+" };
        bool near = new Rectangle(S(18), S(16), S(72), S(28)).Contains(mouse), active = ContainsFocus || Program.Hidden;
        for (int i = 0; i < 3; i++)
        {
            var d = new Rectangle(S(24) + i * S(21), S(24), S(13), S(13));
            using (var b = new SolidBrush(active || near ? dots[i] : Soft(60))) { g.FillEllipse(b, d); }
            if (near) { using (var f = new Font("Segoe UI Semibold", S(11), GraphicsUnit.Pixel)) using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) { g.DrawString(marks[i], f, b, new RectangleF(d.X, d.Y - S(1), d.Width, d.Height), fmt); } }
            Hot(Rectangle.Inflate(d, S(4), S(5)), acts[i]);
        }
        int y = S(54), group = 0;
        string[] heads = { null, "Favorites", "Locations", "Tags" };
        var old = g.Clip;
        g.SetClip(new Rectangle(r.X, S(50), r.Width, r.Height - S(50)));
        foreach (var p in places)
        {
            if (p.Group != group) { group = p.Group; Write(g, heads[group], small, Dim, new Rectangle(S(22), y + S(8), SideW - S(40), S(20))); y += S(32); }
            var row = new Rectangle(S(15), y, SideW - S(22), S(30));
            bool on = p.Where.TrimEnd('\\').Equals(here.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            if (dropOver == p.Where) { Fill(g, row, S(8), Color.FromArgb(150, Theme.Accent)); }
            else if (on) { Fill(g, row, S(8), Soft(36)); }
            else if (row.Contains(mouse)) { Fill(g, row, S(8), Soft(15)); }
            if (p.Group == 3) { using (var b = new SolidBrush(Tags.Colors[p.Where[4] - '0'])) { g.FillEllipse(b, row.X + S(12), row.Y + (row.Height - S(12)) / 2, S(12), S(12)); } }
            else { Symbol(g, p.Glyph, new Rectangle(row.X + S(7), row.Y, S(22), row.Height), 16, on ? Theme.Accent : Ink); }
            Write(g, p.Name, side, Ink, new Rectangle(row.X + S(38), row.Y, row.Width - S(44), row.Height));
            var to = p.Where;
            Hot(row, () => Go(to));
            if (to.Length > 1 && to != "recents" && to != "applications" && p.Group != 3) { drops.Add(new KeyValuePair<Rectangle, string>(row, to)); }
            y += S(31);
        }
        g.Clip = old;
    }

    void Pill(Graphics g, Rectangle r) { using (var path = Theme.Round(r, r.Height / 2f)) using (var b = new SolidBrush(Pick(0x2C2C30, 0xFFFFFF))) using (var p = new Pen(Soft(40))) { g.FillPath(b, path); g.DrawPath(p, path); } }

    // one round button, or a part of a pill
    void Tool(Graphics g, Rectangle r, string glyph, bool can, Action act)
    {
        if (can && r.Contains(mouse)) { Fill(g, Rectangle.Inflate(r, -S(3), -S(3)), r.Height / 2f - S(3), Soft(26)); }
        Symbol(g, glyph, r, 15, can ? Ink : Color.FromArgb(90, Dim));
        Hot(r, () => { if (can) { act(); } });
    }

    void DrawToolbar(Graphics g)
    {
        int h = S(36), y = S(14), x = SideW + S(14);
        var nav = new Rectangle(x, y, S(80), h);
        Pill(g, nav);
        var l = new Rectangle(nav.X, y, nav.Width / 2, h);
        var r = new Rectangle(l.Right, y, nav.Width / 2, h);
        Glyphs.Chevron(g, new Rectangle(l.X + S(10), y + S(9), l.Width - S(16), h - S(18)), back.Count > 0 ? Ink : Color.FromArgb(90, Dim), scale, true);
        Glyphs.Chevron(g, new Rectangle(r.X + S(6), y + S(9), r.Width - S(16), h - S(18)), ahead.Count > 0 ? Ink : Color.FromArgb(90, Dim), scale, false);
        using (var p = new Pen(Soft(40))) { g.DrawLine(p, r.X, y + S(9), r.X, y + h - S(9)); }
        Hot(l, Back);
        Hot(r, Forward);

        // from the right: search, actions, sort, view
        int right = ClientSize.Width - S(14);
        if (finding)
        {
            var box = new Rectangle(right - S(210), y, S(210), h);
            Pill(g, box);
            Program.DrawMagnifier(g, new Rectangle(box.X + S(12), box.Y + S(11), S(14), S(14)), Dim, scale);
            find.Draw(g, side, Ink, Dim, new RectangleF(box.X + S(34), box.Y, box.Width - S(62), box.Height), "Search", true);
            var x0 = new Rectangle(box.Right - S(28), y, S(24), h);
            Symbol(g, "\uE711", x0, 10, Dim);
            Hot(box, () => { });
            clicks.Insert(0, new KeyValuePair<Rectangle, Action>(x0, () => { finding = false; find.Set(""); Load(); }));
            right = box.X - S(10);
        }
        else
        {
            var box = new Rectangle(right - h, y, h, h);
            Pill(g, box);
            if (box.Contains(mouse)) { Fill(g, Rectangle.Inflate(box, -S(3), -S(3)), h / 2f - S(3), Soft(26)); }
            Program.DrawMagnifier(g, new Rectangle(box.X + S(11), box.Y + S(11), S(14), S(14)), Ink, scale);
            Hot(box, StartFind);
            right = box.X - S(10);
        }
        bool wide = ClientSize.Width > S(700);
        int one = S(38);
        var act = new Rectangle(right - one * (wide ? 4 : 1), y, one * (wide ? 4 : 1), h);
        Pill(g, act);
        bool any = chosen.Count > 0;
        if (wide)
        {
            Tool(g, new Rectangle(act.X, y, one, h), "\uE8F4", Real && !Finding, NewFolder);
            Tool(g, new Rectangle(act.X + one, y, one, h), "\uE7B3", chosen.Count == 1 && here != "applications", Look);
            if (here == "trash") { Tool(g, new Rectangle(act.X + one * 2, y, one, h), "\uE7A7", any, PutBack); }
            else { Tool(g, new Rectangle(act.X + one * 2, y, one, h), "\uE74D", any && here != "applications", TrashThem); }
        }
        var dots = new Rectangle(act.Right - one, y, one, h);
        Tool(g, dots, "\uE712", true, () => ShowMenu(new Point(dots.X, dots.Bottom + S(4))));
        right = act.X - S(10);
        var view = new Rectangle(right - S(54), y, S(54), h);
        Pill(g, view);
        Tool(g, view, list ? "\uE8FD" : "\uF0E2", true, () =>
        {
            var m = Menus.New();
            Menus.Add(m, (list ? "" : "\u2713 ") + "as Icons", () => SetView(false), "Ctrl+1");
            Menus.Add(m, (list ? "\u2713 " : "") + "as List", () => SetView(true), "Ctrl+2");
            Menus.Line(m);
            foreach (var k in new[] { "name|Name", "date|Date Modified", "size|Size", "kind|Kind" })
            {
                var q = k.Split('|');
                Menus.Add(m, (sort == q[0] ? "\u2713 " : "") + "Sort by " + q[1], () => SortBy(q[0]));
            }
            Menus.Line(m);
            Menus.Add(m, (hidden ? "\u2713 " : "") + "Show Hidden Files", ToggleHidden, "Ctrl+H");
            m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
            m.Show(this, new Point(view.X, view.Bottom + S(4)));
        });
        string head = Finding ? "Searching \u201C" + find.Text.Trim() + "\u201D" : PlaceName(here);
        Write(g, head, title, Ink, new Rectangle(nav.Right + S(14), y, Math.Max(0, view.X - nav.Right - S(24)), h));
    }

    void DrawStatus(Graphics g)
    {
        string t = chosen.Count > 0 ? chosen.Count + " of " + entries.Count + " selected" : entries.Count + (entries.Count == 1 ? " item" : " items");
        if (chosen.Count > 0) { long n = entries.Where(x => chosen.Contains(x.Path) && x.Size > 0).Sum(x => x.Size); if (n > 0) { t += ", " + ThisPC.Size(n); } }
        if (free.Length > 0) { t += ", " + free; }
        Write(g, t, font, Dim, new Rectangle(View.X, ClientSize.Height - S(30), View.Width, S(24)), TextFormatFlags.HorizontalCenter);
    }

    Rectangle CellAt(int i)
    {
        var v = View;
        int y0 = v.Y + HeadH + S(6) - (int)Math.Round(scroll);
        return list ? new Rectangle(v.X, y0 + i * RowH, v.Width - S(8), RowH) : new Rectangle(v.X + i % Cols * CellW, y0 + i / Cols * CellH, CellW, CellH);
    }

    void DrawEntries(Graphics g)
    {
        var v = View;
        contentH = list ? entries.Count * RowH + HeadH + S(12) : (entries.Count + Cols - 1) / Cols * CellH + S(12);
        var old = g.Clip;
        g.SetClip(new Rectangle(v.X, v.Y + HeadH, v.Width, v.Height - HeadH));
        if (entries.Count == 0 && !(loading && message.Length == 0))
        {
            string t = message.Length > 0 ? message : Finding ? "Nothing with that name" : here == "trash" ? "The Trash is empty" : "This folder is empty";
            Write(g, t, side, Dim, new Rectangle(v.X + S(20), v.Y + v.Height / 2 - S(40), v.Width - S(40), S(40)), TextFormatFlags.HorizontalCenter);
        }
        bool active = ContainsFocus || Program.Hidden;
        Color sel = active ? Theme.Accent : Pick(0x55555A, 0xC8C8CE);
        for (int i = 0; i < entries.Count; i++)
        {
            var c = CellAt(i);
            if (c.Bottom < v.Y || c.Y > v.Bottom) { continue; }
            var e = entries[i];
            bool on = chosen.Contains(e.Path) || dropOver == e.Path;
            if (list) { DrawRow(g, e, c, i, on, sel, active); } else { DrawCell(g, e, c, on, sel, active); }
        }
        if (band)
        {
            var b = Band();
            using (var f = new SolidBrush(Color.FromArgb(40, Theme.Accent))) { g.FillRectangle(f, b); }
            using (var p = new Pen(Color.FromArgb(150, Theme.Accent))) { g.DrawRectangle(p, b); }
        }
        g.Clip = old;
        if (list)
        {
            var c = Columns();
            string[] keys = { "name", "date", "size", "kind" }, names = { "Name", here == "trash" ? "Date Deleted" : "Date Modified", "Size", "Kind" };
            for (int k = 0; k < 4; k++)
            {
                var r = new Rectangle(c[k], v.Y, c[k + 1] - c[k] - S(8), HeadH);
                Write(g, names[k] + (sort == keys[k] ? (sortDown ? "  \u25BE" : "  \u25B4") : ""), sort == keys[k] ? small : font, sort == keys[k] ? Ink : Dim, r);
                string key = keys[k];
                Hot(r, () => SortBy(key));
            }
            using (var p = new Pen(Soft(30))) { g.DrawLine(p, v.X + S(6), v.Y + HeadH, v.Right - S(8), v.Y + HeadH); }
        }
        // the scroll bar: a thin line, only when there is more
        if (contentH > v.Height)
        {
            float h = Math.Max(S(30), v.Height * (float)v.Height / contentH), y = v.Y + (v.Height - h) * scroll / (contentH - v.Height);
            Fill(g, new RectangleF(v.Right - S(4), y, S(6), h), S(3), Soft(70));
        }
    }

    int[] Columns() { var v = View; int w = v.Width - S(16); return new[] { v.X + S(40), v.X + w * 52 / 100, v.X + w * 74 / 100, v.X + w * 85 / 100, v.X + w }; }

    static string When(DateTime t)
    {
        if (t.Year < 1980) { return "--"; }
        string h = t.ToString("t", CultureInfo.CurrentCulture);
        return t.Date == DateTime.Today ? "Today at " + h : t.Date == DateTime.Today.AddDays(-1) ? "Yesterday at " + h : t.ToString("d MMM yyyy", CultureInfo.CurrentCulture) + " at " + h;
    }

    void DrawPicture(Graphics g, Entry e, Rectangle at)
    {
        var b = PictureOf(e, at.Width);
        if (b == null) { Fill(g, Rectangle.Inflate(at, -at.Width / 8, -at.Width / 8), at.Width / 8f, Soft(18)); return; }
        float k = Math.Min(at.Width / (float)b.Width, at.Height / (float)b.Height);
        var r = new RectangleF(at.X + (at.Width - b.Width * k) / 2, at.Y + (at.Height - b.Height * k) / 2, b.Width * k, b.Height * k);
        if (cut.Contains(e.Path)) { using (var ia = new ImageAttributes()) { ia.SetColorMatrix(new ColorMatrix { Matrix33 = 0.45f }); g.DrawImage(b, Rectangle.Round(r), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia); } }
        else { g.DrawImage(b, r); }
    }

    void DrawCell(Graphics g, Entry e, Rectangle c, bool on, Color sel, bool active)
    {
        int ic = S(IconSize);
        var at = new Rectangle(c.X + (c.Width - ic) / 2, c.Y + S(10), ic, ic);
        if (on) { Fill(g, Rectangle.Inflate(at, S(7), S(6)), S(10), Soft(34)); }
        DrawPicture(g, e, at);
        string tags = Tags.Of(e.Path);
        if (tags.Length > 0) { Tags.Dots(g, tags, at.Right + S(3), at.Bottom - S(5), S(12), Bg); }
        if (e == editing) { return; }
        var room = new Rectangle(c.X + S(5), at.Bottom + S(9), c.Width - S(10), S(38));
        const TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.HorizontalCenter;
        if (on)
        {
            var size = TextRenderer.MeasureText(g, e.Name, font, room.Size, wrap | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            int w = Math.Min(room.Width, size.Width + S(10)), h = Math.Min(room.Height, size.Height + S(2));
            Fill(g, new RectangleF(room.X + (room.Width - w) / 2f, room.Y - S(1), w, h), S(5), sel);
        }
        Write(g, e.Name, font, on && active ? Color.White : Ink, room, wrap);
    }

    void DrawRow(Graphics g, Entry e, Rectangle c, int i, bool on, Color sel, bool active)
    {
        if (on) { Fill(g, new RectangleF(c.X + S(4), c.Y, c.Width - S(4), c.Height - S(1)), S(6), sel); }
        else if (i % 2 == 1) { Fill(g, new RectangleF(c.X + S(4), c.Y, c.Width - S(4), c.Height - S(1)), S(6), Soft(8)); }
        DrawPicture(g, e, new Rectangle(c.X + S(12), c.Y + (c.Height - S(20)) / 2, S(20), S(20)));
        var x = Columns();
        Color ink = on && active ? Color.White : Ink, dim = on && active ? Color.FromArgb(225, 255, 255, 255) : Dim;
        string tags = Tags.Of(e.Path);
        if (tags.Length > 0) { Tags.Dots(g, tags, x[1] - S(12), c.Y + c.Height / 2f, S(11), on ? sel : Bg); }
        if (e != editing) { Write(g, e.Name, font, ink, new Rectangle(x[0], c.Y, x[1] - x[0] - S(tags.Length > 0 ? 40 : 10), c.Height)); }
        if (!e.App) { Write(g, When(e.When), font, dim, new Rectangle(x[1], c.Y, x[2] - x[1] - S(8), c.Height)); }
        Write(g, e.Size < 0 ? "--" : ThisPC.Size(e.Size), font, dim, new Rectangle(x[2], c.Y, x[3] - x[2] - S(8), c.Height));
        Write(g, here == "trash" && e.From != null ? "from " + e.From : e.Kind, font, dim, new Rectangle(x[3], c.Y, x[4] - x[3], c.Height));
    }

    // ---- moving about
    void Back() { if (back.Count > 0) { ahead.Push(here); Arrive(back.Pop()); } }
    void Forward() { if (ahead.Count > 0) { back.Push(here); Arrive(ahead.Pop()); } }
    void Up() { if (!Real) { return; } string up = Path.GetDirectoryName(here.TrimEnd('\\')); if (up != null) { string was = here; Go(up); toSelect = was; } }
    void SetView(bool asList) { EndEdit(false); list = asList; Prefs.Set("files_view", asList ? "list" : "icons"); scroll = goal = 0; if (focus >= 0) { ShowEntry(focus); } Invalidate(); }
    void ToggleHidden() { hidden = !hidden; Prefs.Set("files_hidden", hidden ? "1" : "0"); Load(); }
    void StartFind() { finding = true; find.Set(""); Invalidate(); }

    void ScrollTo(float to, bool now)
    {
        contentH = list ? entries.Count * RowH + HeadH + S(12) : (entries.Count + Cols - 1) / Cols * CellH + S(12);
        goal = Math.Max(0, Math.Min(Math.Max(0, contentH - View.Height), to));
        if (now || Motion.Reduced) { scroll = goal; Invalidate(); return; }
        Motion.Run(Glide);
    }

    bool Glide()
    {
        if (IsDisposed) { return false; }
        scroll = Math.Abs(goal - scroll) < 1.5f ? goal : scroll + (goal - scroll) * 0.32f;
        Invalidate();
        return scroll != goal;
    }

    void ShowEntry(int i)
    {
        var c = CellAt(i);
        var v = View;
        if (c.Y < v.Y + HeadH) { ScrollTo(scroll - (v.Y + HeadH - c.Y) - S(6), false); }
        else if (c.Bottom > v.Bottom) { ScrollTo(scroll + c.Bottom - v.Bottom + S(6), false); }
    }

    void Select(string path)
    {
        int i = entries.FindIndex(e => e.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) { Choose(i, false, false); }
    }

    void Choose(int i, bool add, bool range)
    {
        if (entries.Count == 0) { return; }
        i = Math.Max(0, Math.Min(entries.Count - 1, i));
        if (range && anchor >= 0)
        {
            chosen.Clear();
            for (int k = Math.Min(anchor, i); k <= Math.Min(entries.Count - 1, Math.Max(anchor, i)); k++) { chosen.Add(entries[k].Path); }
        }
        else if (add) { if (!chosen.Remove(entries[i].Path)) { chosen.Add(entries[i].Path); } anchor = i; }
        else { chosen.Clear(); chosen.Add(entries[i].Path); anchor = i; }
        focus = i;
        ShowEntry(i);
        QuickLook.Follow(this, chosen.Count == 1 ? entries[i].Path : null);
        Invalidate();
    }

    List<Entry> Chosen() { return entries.Where(e => chosen.Contains(e.Path)).ToList(); }
    List<string> ChosenFiles() { return Chosen().Where(e => !e.App).Select(e => e.Path).ToList(); }

    // ---- the work
    void OpenThem()
    {
        var l = Chosen();
        if (l.Count == 0 || here == "trash") { return; }
        if (l.Count > 12 && AskBox.Run(this, scale, Color.FromArgb(255, 149, 0), "\uE7BA", "Open " + l.Count + " items?", "Each one opens in its own window.", "Open", "Cancel", 0) == null) { return; }
        if (l.Count == 1 && l[0].Folder) { Go(l[0].Path); return; }
        foreach (var e in l)
        {
            if (e.Folder) { var w = new FilesWindow(scale); w.Go(e.Path, false); w.Front(); }
            else if (e.App && Tiles.Kind(e.Path) == "settings") { SettingsWindow.Show("general", scale); }
            else { Apps.Open(e.Path); }
        }
    }

    void Look() { var l = Chosen(); if (l.Count == 1 && !l[0].App) { QuickLook.Toggle(this, l[0].Path, scale); } }
    public void Step(int by) { Choose(focus + by, false, false); }

    void NewFolder()
    {
        if (!Real || Finding) { return; }
        try
        {
            string p = Path.Combine(here, "untitled folder");
            for (int n = 2; Directory.Exists(p) || File.Exists(p); n++) { p = Path.Combine(here, "untitled folder " + n); }
            Directory.CreateDirectory(p);
            var e = Make(new DirectoryInfo(p));
            entries = Sorted(entries.Concat(new[] { e }).ToList());
            Select(p);
            scroll = goal;
            Rename();
        }
        catch (Exception ex) { Say("The folder was not made", ex.Message); }
    }

    void Say(string head, string text) { AskBox.Run(this, scale, Color.FromArgb(255, 149, 0), "\uE7BA", head, text, "OK", null, 0); }

    void Rename()
    {
        var l = Chosen();
        if (l.Count != 1 || l[0].App || here == "trash") { return; }
        EndEdit(false);
        editing = l[0];
        var c = CellAt(entries.IndexOf(editing));
        var x = Columns();
        string full = Path.GetFileName(editing.Path);
        editor = new TextBox { Font = font, Text = full, BorderStyle = BorderStyle.FixedSingle, BackColor = Bg, ForeColor = Ink, TextAlign = list ? HorizontalAlignment.Left : HorizontalAlignment.Center };
        editor.Bounds = list ? new Rectangle(x[0] - S(4), c.Y + S(3), x[1] - x[0], S(24)) : new Rectangle(c.X + S(3), c.Y + S(18) + S(IconSize), c.Width - S(6), S(24));
        editor.LostFocus += (s, e) => EndEdit(true);
        Controls.Add(editor);
        editor.Focus();
        // the name without its ending is selected, as the ending seldom changes
        int dot = editing.Folder ? -1 : full.LastIndexOf('.');
        editor.Select(0, dot > 0 ? dot : full.Length);
        Invalidate();
    }

    void EndEdit(bool keep)
    {
        if (editor == null) { return; }
        var box = editor;
        var e = editing;
        editor = null;
        editing = null;
        string name = box.Text.Trim();
        Controls.Remove(box);
        box.Dispose();
        Invalidate();
        if (!keep || e == null || name.Length == 0 || name == Path.GetFileName(e.Path)) { return; }
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith(".")) { Say("This name cannot be used", "A name cannot have \\ / : * ? \" < > | in it, or end with a dot."); return; }
        toSelect = Path.Combine(Path.GetDirectoryName(e.Path), name);
        FileWork.NameIt(Handle, e.Path, name, () => Ui(Load));
    }

    void TrashThem()
    {
        var l = ChosenFiles();
        if (l.Count == 0 || here == "trash" || here == "applications") { return; }
        QuickLook.CloseFor(this);
        FileWork.ToTrash(Handle, l, () => Ui(() => { Load(); if (DockBar.Current != null) { DockBar.Current.SoonRefresh(); } }));
    }

    void PutBack()
    {
        var l = new HashSet<string>(ChosenFiles(), StringComparer.OrdinalIgnoreCase);
        if (l.Count == 0) { return; }
        var t = new Thread(() =>
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                var hits = new List<object>();
                foreach (dynamic i in shell.NameSpace("shell:RecycleBinFolder").Items()) { if (l.Contains((string)i.Path)) { hits.Add(i); } }
                foreach (dynamic i in hits) { i.InvokeVerb("undelete"); }
            }
            catch (Exception ex) { Log.Write("put back: " + ex.Message); }
            Ui(() => { Load(); if (DockBar.Current != null) { DockBar.Current.SoonRefresh(); } });
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    void EmptyTrash()
    {
        Native.SHEmptyRecycleBin(Handle, null, 0);       // Windows asks first
        Load();
        if (DockBar.Current != null) { DockBar.Current.SoonRefresh(); }
    }

    static DataObject Bundle(List<string> files, bool move)
    {
        var d = new DataObject();
        var c = new System.Collections.Specialized.StringCollection();
        c.AddRange(files.ToArray());
        d.SetFileDropList(c);
        d.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(move ? 2 : 5)));     // what File Explorer reads: move, or copy
        return d;
    }

    void CopyThem(bool move)
    {
        var l = ChosenFiles();
        if (l.Count == 0 || here == "trash") { return; }
        ToClipboard(l, move);
    }

    public static void ToClipboard(List<string> l, bool move)
    {
        try { Clipboard.SetDataObject(Bundle(l, move), true); } catch (Exception ex) { Log.Write("clipboard: " + ex.Message); return; }
        cut = new HashSet<string>(move ? l : new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var w in all) { w.Invalidate(); }
    }

    void Paste()
    {
        if (Real && !Finding) { FromClipboard(Handle, here, () => Ui(Load)); }
        Invalidate();
    }

    public static void FromClipboard(IntPtr owner, string to, Action done)
    {
        if (!Clipboard.ContainsFileDropList()) { return; }
        var l = Clipboard.GetFileDropList().Cast<string>().ToList();
        var how = Clipboard.GetDataObject().GetData("Preferred DropEffect") as MemoryStream;
        bool move = how != null && (how.ReadByte() & 2) != 0;
        if (move)
        {
            Clipboard.Clear();
            cut.Clear();
            if (l.Any(p => string.Equals(Path.GetDirectoryName(p), to.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) { return; }
            FileWork.MoveTo(owner, l, to, done);
        }
        else { FileWork.CopyTo(owner, l, to, done); }
    }

    void Duplicate() { var l = ChosenFiles(); if (l.Count > 0 && Real) { FileWork.CopyTo(Handle, l, Path.GetDirectoryName(l[0]), () => Ui(Load)); } }

    void Info() { var l = ChosenFiles(); string p = l.Count > 0 ? l[0] : (Real ? here : null); if (p != null) { FileWork.Info(Handle, p); } }

    void ShowMenu(Point at)
    {
        var m = Menus.New();
        var l = Chosen();
        bool one = l.Count == 1;
        if (here == "trash")
        {
            if (l.Count > 0) { Menus.Add(m, "Put Back", PutBack); Menus.Line(m); }
            Menus.Add(m, "Empty Trash\u2026", EmptyTrash);
        }
        else if (l.Count > 0)
        {
            Menus.Add(m, "Open", OpenThem);
            if (one && l[0].App)
            {
                var dock = DockBar.Current;
                string id = l[0].Path;
                if (dock != null) { bool has = dock.Keeps(id); Menus.Add(m, has ? "Remove from Dock" : "Keep in Dock", () => dock.Keep(id, !has)); }
            }
            else if (l.All(x => !x.App))
            {
                m.Items.Clear();
                FileMenu.Fill(m, new FileMenu.Of { Paths = l.Select(x => x.Path).ToList(), Owner = this, Scale = scale, Open = OpenThem, Rename = Rename, Look = Look, Done = Load });
                Menus.Line(m);
                if (one && l[0].Folder) { Menus.Add(m, "Open in New Window", () => { var w = new FilesWindow(scale); w.Go(l[0].Path, false); w.Front(); }); }
                if (one && (Finding || !Real)) { Menus.Add(m, "Show in Its Folder", () => Reveal(l[0].Path)); }
                Menus.Add(m, "Show in File Explorer", () => Apps.Open("explorer.exe", "/select,\"" + l[0].Path + "\""));
            }
        }
        else
        {
            if (Real)
            {
                Menus.Add(m, "New Folder", NewFolder, "Ctrl+Shift+N");
                Menus.Add(m, "Paste", Paste, "Ctrl+V").Enabled = Clipboard.ContainsFileDropList();
                Menus.Line(m);
            }
            Menus.Add(m, list ? "View as Icons" : "View as List", () => SetView(!list));
            Menus.Add(m, hidden ? "Hide Hidden Files" : "Show Hidden Files", ToggleHidden, "Ctrl+H");
            if (Real)
            {
                Menus.Line(m);
                Menus.Add(m, "Get Info", Info, "Ctrl+I");
                Menus.Add(m, "Open in Terminal", () => FileMenu.Terminal(here));
                Menus.Add(m, "Open in File Explorer", () => Apps.Open("explorer.exe", "\"" + here + "\""));
            }
        }
        Menus.Once(m);
        m.Show(this, at);
    }

    // ---- keys
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys code = keyData & Keys.KeyCode;
        bool ctrl = (keyData & Keys.Control) != 0, shift = (keyData & Keys.Shift) != 0, alt = (keyData & Keys.Alt) != 0;
        if (editor != null)
        {
            if (code == Keys.Enter) { EndEdit(true); return true; }
            if (code == Keys.Escape) { EndEdit(false); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        if (alt && code == Keys.Left) { Back(); return true; }
        if (alt && code == Keys.Right) { Forward(); return true; }
        if (alt && code == Keys.Up) { Up(); return true; }
        if (alt) { return base.ProcessCmdKey(ref msg, keyData); }
        if (ctrl)
        {
            bool text = finding && find.Text.Length > 0;
            if (code == Keys.F) { StartFind(); return true; }
            if (code == Keys.N && shift) { NewFolder(); return true; }
            if (code == Keys.N) { var w = new FilesWindow(scale); w.Go(Home, false); w.Front(); return true; }
            if (code == Keys.W) { Close(); return true; }
            if (code == Keys.H) { ToggleHidden(); return true; }
            if (code == Keys.D1) { SetView(false); return true; }
            if (code == Keys.D2) { SetView(true); return true; }
            if (code == Keys.I) { Info(); return true; }
            if (code == Keys.D) { Duplicate(); return true; }
            if (code == Keys.A && !text) { foreach (var x in entries) { chosen.Add(x.Path); } Invalidate(); return true; }
            if (code == Keys.C && chosen.Count > 0) { CopyThem(false); return true; }
            if (code == Keys.X && chosen.Count > 0) { CopyThem(true); return true; }
            if (code == Keys.V && !(finding && Clipboard.ContainsText())) { Paste(); return true; }
        }
        if (code == Keys.F5) { Load(); return true; }
        if (code == Keys.F2) { Rename(); return true; }
        if (code == Keys.Enter) { OpenThem(); return true; }
        if (code == Keys.Escape) { if (finding) { finding = false; find.Set(""); Load(); } else { chosen.Clear(); QuickLook.CloseFor(this); Invalidate(); } return true; }
        if (code == Keys.Space && !ctrl && !finding && Environment.TickCount - typedAt > 1000) { Look(); return true; }
        int row = list ? 1 : Cols;
        if (code == Keys.Down) { Choose(focus < 0 ? 0 : focus + row, false, shift); return true; }
        if (code == Keys.Up) { Choose(focus < 0 ? 0 : focus - row, false, shift); return true; }
        if (!finding || find.Text.Length == 0)
        {
            if (!list && code == Keys.Right) { Choose(focus + 1, false, shift); return true; }
            if (!list && code == Keys.Left) { Choose(focus < 0 ? 0 : focus - 1, false, shift); return true; }
            if (code == Keys.Home) { Choose(0, false, shift); return true; }
            if (code == Keys.End) { Choose(entries.Count - 1, false, shift); return true; }
        }
        if (code == Keys.PageDown) { ScrollTo(goal + View.Height * 0.9f, false); return true; }
        if (code == Keys.PageUp) { ScrollTo(goal - View.Height * 0.9f, false); return true; }
        if (code == Keys.Delete && (!finding || chosen.Count > 0)) { TrashThem(); return true; }
        if (code == Keys.Back && !finding) { Back(); return true; }
        if (finding && find.Key(keyData)) { Invalidate(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // typing goes to the first name that starts like that, or into Search when it is open
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (editor != null || char.IsControl(e.KeyChar)) { return; }
        if (finding) { find.Char(e.KeyChar); Invalidate(); return; }
        typed = Environment.TickCount - typedAt > 1000 ? e.KeyChar.ToString() : typed + e.KeyChar;
        typedAt = Environment.TickCount;
        int i = entries.FindIndex(x => x.Name.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase));
        if (i >= 0) { Choose(i, false, false); }
    }

    // ---- the pointer
    int At(Point p)
    {
        if (!View.Contains(p) || p.Y < View.Y + HeadH) { return -1; }
        for (int i = 0; i < entries.Count; i++)
        {
            var c = CellAt(i);
            if (!list) { c.Inflate(-Math.Max(0, (c.Width - S(112)) / 2), -S(4)); }
            if (c.Contains(p)) { return i; }
        }
        return -1;
    }

    Rectangle Band() { return Rectangle.FromLTRB(Math.Min(pressAt.X, bandTo.X), Math.Min(pressAt.Y, bandTo.Y), Math.Max(pressAt.X, bandTo.X), Math.Max(pressAt.Y, bandTo.Y)); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        EndEdit(true);
        if (e.Button == MouseButtons.XButton1) { Back(); return; }
        if (e.Button == MouseButtons.XButton2) { Forward(); return; }
        pressAt = e.Location;
        mayDrag = band = false;
        if (clicks.Any(c => c.Key.Contains(e.Location)) || !View.Contains(e.Location)) { return; }
        int i = At(e.Location);
        bool ctrl = (ModifierKeys & Keys.Control) != 0, shift = (ModifierKeys & Keys.Shift) != 0;
        if (i < 0)
        {
            if (!ctrl && !shift) { chosen.Clear(); }
            if (e.Button == MouseButtons.Left) { band = true; bandTo = e.Location; Capture = true; }
            Invalidate();
            return;
        }
        if (e.Button == MouseButtons.Right) { if (!chosen.Contains(entries[i].Path)) { Choose(i, false, false); } return; }
        if (e.Button != MouseButtons.Left) { return; }
        if (!chosen.Contains(entries[i].Path) || ctrl || shift) { Choose(i, ctrl, shift); }
        mayDrag = !entries[i].App && here != "trash";
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse = e.Location;
        if (band)
        {
            bandTo = e.Location;
            var b = Band();
            chosen.Clear();
            for (int i = 0; i < entries.Count; i++) { var c = CellAt(i); if (!list) { c.Inflate(-(c.Width - S(90)) / 2, -S(10)); } if (c.IntersectsWith(b)) { chosen.Add(entries[i].Path); } }
            Invalidate();
            return;
        }
        if (mayDrag && e.Button == MouseButtons.Left && (Math.Abs(e.X - pressAt.X) > S(6) || Math.Abs(e.Y - pressAt.Y) > S(6)))
        {
            mayDrag = false;
            var l = ChosenFiles();
            if (l.Count > 0) { DoDragDrop(Bundle(l, false), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); Load(); }
            return;
        }
        if (e.X < SideW || e.Y < S(60)) { Invalidate(new Rectangle(0, 0, ClientSize.Width, S(60))); Invalidate(new Rectangle(0, 0, SideW, ClientSize.Height)); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = new Point(-1, -1); Invalidate(); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        bool wasBand = band && (Math.Abs(e.X - pressAt.X) > S(3) || Math.Abs(e.Y - pressAt.Y) > S(3));
        band = false;
        Capture = false;
        if (e.Button == MouseButtons.Right && View.Contains(e.Location)) { ShowMenu(e.Location); return; }
        if (e.Button != MouseButtons.Left || wasBand) { Invalidate(); return; }
        foreach (var c in clicks.ToList())
        {
            if (c.Key.Contains(e.Location) && c.Key.Contains(pressAt)) { try { c.Value(); } catch (Exception ex) { Log.Write("files: " + ex.Message); } Invalidate(); return; }
        }
        // a click on one of several chosen files leaves only that one
        int i = At(e.Location);
        if (mayDrag && i >= 0 && chosen.Count > 1 && ModifierKeys == Keys.None) { Choose(i, false, false); }
        mayDrag = false;
        Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && At(e.Location) >= 0) { mayDrag = false; OpenThem(); }
    }

    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (editor == null) { ScrollTo(goal - e.Delta * S(100) / 120f, false); } }

    // ---- files dropped here, from this window, another one or another app
    string DropPlace(Point screen)
    {
        var p = PointToClient(screen);
        foreach (var d in drops) { if (d.Key.Contains(p)) { return d.Value; } }
        int i = At(p);
        if (i >= 0 && entries[i].Folder && here != "trash") { return entries[i].Path; }
        return Real && !Finding ? here : (here == "trash" ? "trash" : null);
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effect = DragDropEffects.None;
        string was = dropOver;
        dropOver = null;
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var from = e.Data.GetData(DataFormats.FileDrop) as string[];
            string to = DropPlace(new Point(e.X, e.Y));
            if (to != null && from != null && from.Length > 0 && !from.Contains(to, StringComparer.OrdinalIgnoreCase))
            {
                bool copyKey = (e.KeyState & 8) != 0, moveKey = (e.KeyState & 4) != 0;
                bool inIt = from.All(f => string.Equals(Path.GetDirectoryName(f), to.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
                bool sameDisk = to == "trash" || string.Equals(Path.GetPathRoot(from[0]), Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase);
                var want = copyKey ? DragDropEffects.Copy : (moveKey || sameDisk ? DragDropEffects.Move : DragDropEffects.Copy);
                if (to == "trash") { want = DragDropEffects.Move; }
                if (!(inIt && want == DragDropEffects.Move) && (e.AllowedEffect & want) != 0) { e.Effect = want; if (to != here) { dropOver = to; } }
            }
        }
        if (was != dropOver) { Invalidate(); }
    }

    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dropOver = null; Invalidate(); }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        dropOver = null;
        var from = e.Data.GetData(DataFormats.FileDrop) as string[];
        string to = DropPlace(new Point(e.X, e.Y));
        if (from == null || to == null || e.Effect == DragDropEffects.None) { return; }
        bool move = e.Effect == DragDropEffects.Move;
        // JanOS does the move itself: the app the files came from must not delete them as well
        if (move) { e.Effect = DragDropEffects.None; }
        Action done = () => Ui(Load);
        if (to == "trash") { FileWork.ToTrash(Handle, from, done); }
        else if (move) { FileWork.MoveTo(Handle, from, to, done); }
        else { FileWork.CopyTo(Handle, from, to, done); }
    }
}

// Quick Look (Space in Files): a picture, the start of a text, or a file's icon with its size and date. Arrows go on to
// the next file, Space or Esc closes it, Enter opens the file.
class QuickLook : Form
{
    static QuickLook current;
    static readonly string[] Texts = { ".txt", ".md", ".log", ".json", ".xml", ".csv", ".ini", ".cfg", ".yml", ".yaml", ".toml", ".cs", ".js", ".ts", ".tsx", ".jsx", ".py", ".ps1", ".cmd", ".bat", ".sh", ".html", ".css", ".c", ".h", ".cpp", ".java", ".sql", ".php", ".rb", ".go", ".rs", ".reg", ".inf", ".srt" };
    static readonly string[] Pictures = { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".avif", ".heic", ".tif", ".tiff", ".ico", ".svg", ".pdf", ".mp4", ".mov", ".mkv", ".avi", ".webm", ".psd" };
    readonly float scale;
    readonly FilesWindow owner;
    readonly Font head, body, small;
    string path = "", text, sub = "";
    Bitmap picture;
    int seq, top;

    int S(float v) { return (int)Math.Round(v * scale); }

    public static void Toggle(FilesWindow owner, string path, float scale)
    {
        if (current != null && !current.IsDisposed) { bool same = current.owner == owner && current.path == path; current.Close(); if (same) { return; } }
        current = new QuickLook(owner, scale);
        current.Load(path);
        if (Program.Hidden) { current.Show(); } else if (owner == null) { current.Show(); current.Activate(); } else { current.Show(owner); }
    }
    public static void Follow(FilesWindow owner, string path) { if (path != null && current != null && !current.IsDisposed && current.owner == owner && path != current.path) { current.Load(path); } }
    public static void CloseFor(FilesWindow owner) { if (current != null && !current.IsDisposed && current.owner == owner) { current.Close(); } }
    public static bool Picture(string file)
    {
        if (current == null || current.IsDisposed || !current.Visible) { return false; }
        using (var img = new Bitmap(current.Width, current.Height)) { current.DrawToBitmap(img, new Rectangle(Point.Empty, img.Size)); img.Save(file, ImageFormat.Png); }
        return true;
    }

    QuickLook(FilesWindow owner, float scale)
    {
        this.owner = owner;
        this.scale = scale;
        Text = "Quick Look";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        head = new Font("Segoe UI Semibold", S(14), GraphicsUnit.Pixel);
        body = new Font("Consolas", S(13), GraphicsUnit.Pixel);
        small = new Font("Segoe UI", S(13), GraphicsUnit.Pixel);
        FormClosed += (s, e) => { if (picture != null) { picture.Dispose(); picture = null; } };
        Place(S(620), S(440));
    }

    protected override bool ShowWithoutActivation { get { return Program.Hidden; } }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; cp.ExStyle |= 0x80; return cp; } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int round = 2; Native.DwmSetWindowAttribute(Handle, 33, ref round, 4); }

    void Place(int w, int h)
    {
        var a = Displays.Free(Displays.Here);
        w = Math.Min(w, a.Width * 9 / 10);
        h = Math.Min(h, a.Height * 9 / 10);
        Bounds = Program.Hidden ? new Rectangle(-32000, -32000, w, h) : new Rectangle(a.X + (a.Width - w) / 2, a.Y + (a.Height - h) / 2, w, h);
    }

    new void Load(string p)
    {
        path = p;
        text = null;
        top = 0;
        sub = "Reading\u2026";
        int my = ++seq;
        var a = Displays.Free(Displays.Here);
        int most = Math.Min(a.Width, a.Height) * 8 / 10;
        Tiles.Work(() =>
        {
            Bitmap b = null;
            string t = null, s = "";
            bool big = false;
            try
            {
                string ext = Path.GetExtension(p).ToLowerInvariant();
                if (Directory.Exists(p))
                {
                    int n = Directory.EnumerateFileSystemEntries(p).Take(10000).Count();
                    s = "Folder, " + n + (n == 1 ? " item" : " items");
                }
                else
                {
                    var f = new FileInfo(p);
                    s = SearchBox.TypeName(p) + ", " + ThisPC.Size(f.Length) + ", " + f.LastWriteTime.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
                    bool online = ((int)f.Attributes & (0x400000 | 0x1000)) != 0;
                    if (online) { s += ", kept online"; }
                    else if (Texts.Contains(ext) || f.Name.StartsWith("."))
                    {
                        using (var r = new StreamReader(new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), true)) { var c = new char[60000]; int n = r.ReadBlock(c, 0, c.Length); t = new string(c, 0, n).Replace("\t", "    ") + (r.Peek() >= 0 ? "\n\u2026" : ""); }
                    }
                    else if (Pictures.Contains(ext))
                    {
                        try { if (f.Length < 80 << 20) { using (var i = Image.FromStream(new MemoryStream(File.ReadAllBytes(p)), false, true)) { b = Fit(i, most); s += ", " + i.Width + " \u00D7 " + i.Height; big = true; } } } catch (ArgumentException) { }
                        if (b == null) { b = Icons.Thumbnail(p, Math.Min(most, 1024)); big = b.Width > S(200); }
                    }
                }
                if (b == null && t == null) { b = Icons.Raw(p, S(128)); }
            }
            catch (Exception ex) { s = ex.Message; }
            try
            {
                Action show = () =>
                {
                    if (my != seq || IsDisposed) { if (b != null) { b.Dispose(); } return; }
                    if (picture != null) { picture.Dispose(); }
                    picture = b;
                    text = t;
                    sub = s;
                    if (big) { Place(Math.Max(S(360), b.Width + S(24)), b.Height + S(84)); } else { Place(t != null ? S(760) : S(480), t != null ? S(600) : S(320)); }
                    Invalidate();
                };
                BeginInvoke(show);
            }
            catch (Exception) { }
        });
    }

    // turned the way the camera noted, and no bigger than the screen
    static Bitmap Fit(Image i, int most)
    {
        if (i.PropertyIdList.Contains(0x112))
        {
            int o = i.GetPropertyItem(0x112).Value[0];
            if (o == 3) { i.RotateFlip(RotateFlipType.Rotate180FlipNone); } else if (o == 6) { i.RotateFlip(RotateFlipType.Rotate90FlipNone); } else if (o == 8) { i.RotateFlip(RotateFlipType.Rotate270FlipNone); }
        }
        double k = Math.Min(1, Math.Min(most * 1.5 / i.Width, most / (double)i.Height));
        var b = new Bitmap(Math.Max(1, (int)(i.Width * k)), Math.Max(1, (int)(i.Height * k)), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(i, 0, 0, b.Width, b.Height); }
        return b;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Color bg = Theme.Dark ? Color.FromArgb(40, 40, 44) : Color.FromArgb(246, 246, 248), ink = Theme.MenuText, dim = Theme.MenuDim;
        g.Clear(bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        const TextFormatFlags one = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter;
        TextRenderer.DrawText(g, Path.GetFileName(path.TrimEnd('\\')), head, new Rectangle(S(50), S(6), Width - S(100), S(26)), ink, one);
        TextRenderer.DrawText(g, sub, small, new Rectangle(S(20), Height - S(34), Width - S(40), S(24)), dim, one);
        using (var b = new SolidBrush(Color.FromArgb(255, 95, 87))) { g.FillEllipse(b, S(16), S(13), S(13), S(13)); }
        var room = new Rectangle(S(12), S(38), Width - S(24), Height - S(78));
        if (text != null)
        {
            using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(28, 28, 31) : Color.White)) { g.FillRectangle(b, room); }
            var old = g.Clip;
            g.SetClip(room);
            TextRenderer.DrawText(g, text, body, new Rectangle(room.X + S(12), room.Y + S(10) - top, room.Width - S(24), 200000), ink, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.PreserveGraphicsClipping);
            g.Clip = old;
        }
        else if (picture != null) { g.DrawImage(picture, room.X + (room.Width - picture.Width) / 2, room.Y + (room.Height - picture.Height) / 2, picture.Width, picture.Height); }
        using (var p = new Pen(Theme.Line)) { g.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }
    }

    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (text != null) { top = Math.Max(0, top - e.Delta * S(60) / 120); Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (new Rectangle(S(10), S(7), S(26), S(26)).Contains(e.Location)) { Close(); } }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x84 && m.Result.ToInt32() == 1)
        {
            var p = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            if (p.Y < S(36) && p.X > S(40)) { m.Result = new IntPtr(2); }
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys code = keyData & Keys.KeyCode;
        if (code == Keys.Space || code == Keys.Escape) { Close(); return true; }
        if (code == Keys.Enter) { string p = path; Close(); if (Directory.Exists(p)) { FilesWindow.Open(p, scale); } else { Apps.Open(p); } return true; }
        if (code == Keys.Down || code == Keys.Right) { if (owner != null) { owner.Step(1); } return true; }
        if (code == Keys.Up || code == Keys.Left) { if (owner != null) { owner.Step(-1); } return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

// JanOS Settings: one window for JanOS's own choices, laid out like a modern settings app (a sidebar of colored tiles,
// pages of rounded cards). Items for Windows' own settings open the right page of Windows Settings.
// It runs janos commands hidden (no console window) for the choices the janos command owns (appearance, accent color).
// ---------------------------------------------------------------- the PC's own settings
// For JanOS Settings and Control Center: each class reads and changes one kind of Windows setting with Windows' own
// functions, as a normal user, and says when it could not. None of them opens Windows Settings.

static class WinRT
{
#if !NOMEDIA
    public static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op, int ms = 8000)
    {
        var done = new ManualResetEvent(false);
        op.Completed = (o, s) => done.Set();
        if (!done.WaitOne(ms)) { throw new TimeoutException("Windows did not answer"); }
        return op.GetResults();
    }
#endif
}

static class Reg
{
    public static object Get(string key, string name, object fallback)
    {
        try { using (var k = Registry.CurrentUser.OpenSubKey(key)) { return k == null ? fallback : k.GetValue(name, fallback); } }
        catch (Exception) { return fallback; }
    }
    public static int GetInt(string key, string name, int fallback)
    {
        try { return Convert.ToInt32(Get(key, name, fallback), CultureInfo.InvariantCulture); } catch (Exception) { return fallback; }
    }
    public static void Set(string key, string name, object value, RegistryValueKind kind)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(key)) { k.SetValue(name, value, kind); }
    }
    public static object Machine(string key, string name, object fallback)
    {
        try { using (var k = Registry.LocalMachine.OpenSubKey(key)) { return k == null ? fallback : k.GetValue(name, fallback); } }
        catch (Exception) { return fallback; }
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
    // tells every window that a setting changed (what Windows Settings does after it writes one)
    public static void Announce(string area)
    {
        IntPtr r;
        SendMessageTimeout(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, area, 2, 1000, out r);
    }
}

// Wi-Fi through Windows' Native Wifi functions (wlanapi.dll): the radio, the networks around, joining and forgetting.
static class Wifi
{
    [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(uint ver, IntPtr res, out uint negotiated, out IntPtr h);
    [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr h, IntPtr res);
    [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr h, IntPtr res, out IntPtr list);
    [DllImport("wlanapi.dll")] static extern int WlanGetAvailableNetworkList(IntPtr h, ref Guid iface, uint flags, IntPtr res, out IntPtr list);
    [DllImport("wlanapi.dll")] static extern int WlanGetProfileList(IntPtr h, ref Guid iface, IntPtr res, out IntPtr list);
    [DllImport("wlanapi.dll")] static extern int WlanScan(IntPtr h, ref Guid iface, IntPtr ssid, IntPtr ie, IntPtr res);
    [DllImport("wlanapi.dll")] static extern int WlanDisconnect(IntPtr h, ref Guid iface, IntPtr res);
    [DllImport("wlanapi.dll")] static extern int WlanConnect(IntPtr h, ref Guid iface, ref ConnParams p, IntPtr res);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] static extern int WlanSetProfile(IntPtr h, ref Guid iface, uint flags, string xml, string security, bool overwrite, IntPtr res, out uint reason);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] static extern int WlanDeleteProfile(IntPtr h, ref Guid iface, string name, IntPtr res);
    [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr h, ref Guid iface, int opcode, IntPtr res, out int size, out IntPtr data, IntPtr type);
    [DllImport("wlanapi.dll")] static extern int WlanSetInterface(IntPtr h, ref Guid iface, int opcode, int size, IntPtr data, IntPtr res);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

    [StructLayout(LayoutKind.Sequential)]
    struct ConnParams { public int Mode; [MarshalAs(UnmanagedType.LPWStr)] public string Profile; public IntPtr Ssid; public IntPtr Bssids; public int BssType; public int Flags; }

    public class Network
    {
        public string Ssid, Profile;
        public byte[] Raw;
        public int Signal, Auth, Cipher;
        public bool Secure, Connected, Saved;
        public bool Enterprise { get { return Auth == 3 || Auth == 6 || Auth == 8 || Auth == 11; } }
    }
    public class Info
    {
        public bool Present, On, HardwareOff;
        public string Name;
        public int Signal, Speed;     // the joined network: signal 0-100, speed in Mbit/s
        public List<Network> Networks = new List<Network>();
        public List<string> Known = new List<string>();
    }

    static IntPtr Open()
    {
        uint n; IntPtr h;
        try { return WlanOpenHandle(2, IntPtr.Zero, out n, out h) == 0 ? h : IntPtr.Zero; }
        catch (Exception) { return IntPtr.Zero; }   // no Wi-Fi service (a desktop PC with a cable only)
    }

    static Guid First(IntPtr h)
    {
        IntPtr p;
        if (WlanEnumInterfaces(h, IntPtr.Zero, out p) != 0) { return Guid.Empty; }
        try
        {
            if (Marshal.ReadInt32(p) < 1) { return Guid.Empty; }
            var b = new byte[16];
            Marshal.Copy(new IntPtr(p.ToInt64() + 8), b, 0, 16);
            return new Guid(b);
        }
        finally { WlanFreeMemory(p); }
    }

    static string Text(byte[] b)
    {
        try { return new UTF8Encoding(false, true).GetString(b); } catch (Exception) { return Encoding.GetEncoding(28591).GetString(b); }
    }

    static void Radio(IntPtr h, Guid id, out int sw, out int hw, out int phys)
    {
        sw = 0; hw = 0; phys = 0;
        int size; IntPtr data;
        if (WlanQueryInterface(h, ref id, 4, IntPtr.Zero, out size, out data, IntPtr.Zero) != 0) { return; }
        try
        {
            phys = Math.Min(64, Marshal.ReadInt32(data));
            sw = 2; hw = 2;
            for (int i = 0; i < phys; i++)
            {
                if (Marshal.ReadInt32(data, 8 + i * 12) == 1) { sw = 1; }
                if (Marshal.ReadInt32(data, 12 + i * 12) == 1) { hw = 1; }
            }
        }
        finally { WlanFreeMemory(data); }
    }

    // the joined network's name, signal and speed, or null
    static string Joined(IntPtr h, Guid id, out int signal, out int speed)
    {
        signal = 0; speed = 0;
        int size; IntPtr data;
        if (WlanQueryInterface(h, ref id, 7, IntPtr.Zero, out size, out data, IntPtr.Zero) != 0) { return null; }
        try
        {
            if (Marshal.ReadInt32(data) != 1) { return null; }
            int len = Math.Min(32, Marshal.ReadInt32(data, 520));
            var b = new byte[Math.Max(0, len)];
            Marshal.Copy(new IntPtr(data.ToInt64() + 524), b, 0, b.Length);
            signal = Marshal.ReadInt32(data, 576);
            speed = Marshal.ReadInt32(data, 580) / 1000;
            return Text(b);
        }
        finally { WlanFreeMemory(data); }
    }

    public static Info Read(bool scan)
    {
        var info = new Info();
        IntPtr h = Open();
        if (h == IntPtr.Zero) { return info; }
        try
        {
            Guid id = First(h);
            if (id == Guid.Empty) { return info; }
            info.Present = true;
            int sw, hw, phys;
            Radio(h, id, out sw, out hw, out phys);
            info.On = sw == 1 && hw == 1;
            info.HardwareOff = hw == 2;
            IntPtr pl;
            if (WlanGetProfileList(h, ref id, IntPtr.Zero, out pl) == 0)
            {
                try
                {
                    int n = Marshal.ReadInt32(pl);
                    for (int i = 0; i < n; i++) { info.Known.Add(Marshal.PtrToStringUni(new IntPtr(pl.ToInt64() + 8 + i * 516L))); }
                }
                finally { WlanFreeMemory(pl); }
            }
            if (!info.On) { return info; }
            info.Name = Joined(h, id, out info.Signal, out info.Speed);
            if (scan) { WlanScan(h, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); Thread.Sleep(3000); }
            IntPtr nets;
            if (WlanGetAvailableNetworkList(h, ref id, 0, IntPtr.Zero, out nets) != 0) { return info; }
            try
            {
                int n = Marshal.ReadInt32(nets);
                var all = new Dictionary<string, Network>();
                for (int i = 0; i < n; i++)
                {
                    long q = nets.ToInt64() + 8 + i * 628L;
                    int len = Math.Min(32, Marshal.ReadInt32(new IntPtr(q + 512)));
                    if (len <= 0) { continue; }   // a hidden network
                    var raw = new byte[len];
                    Marshal.Copy(new IntPtr(q + 516), raw, 0, len);
                    int flags = Marshal.ReadInt32(new IntPtr(q + 620));
                    var net = new Network
                    {
                        Ssid = Text(raw), Raw = raw, Profile = Marshal.PtrToStringUni(new IntPtr(q)),
                        Signal = Marshal.ReadInt32(new IntPtr(q + 604)), Secure = Marshal.ReadInt32(new IntPtr(q + 608)) != 0,
                        Auth = Marshal.ReadInt32(new IntPtr(q + 612)), Cipher = Marshal.ReadInt32(new IntPtr(q + 616)),
                        Connected = (flags & 1) != 0, Saved = (flags & 2) != 0
                    };
                    Network had;
                    // the same network can come twice: with its saved profile and without
                    if (!all.TryGetValue(net.Ssid, out had)) { all[net.Ssid] = net; }
                    else if (net.Connected || (net.Saved && !had.Connected)) { net.Signal = Math.Max(net.Signal, had.Signal); all[net.Ssid] = net; }
                    else { had.Signal = Math.Max(net.Signal, had.Signal); }
                }
                info.Networks = all.Values.OrderByDescending(x => x.Connected).ThenByDescending(x => x.Saved).ThenByDescending(x => x.Signal).ToList();
            }
            finally { WlanFreeMemory(nets); }
        }
        catch (Exception ex) { Log.Write("wi-fi: " + ex.Message); }
        finally { WlanCloseHandle(h, IntPtr.Zero); }
        return info;
    }

    public static bool SetOn(bool on)
    {
        IntPtr h = Open();
        if (h == IntPtr.Zero) { return false; }
        try
        {
            Guid id = First(h);
            if (id == Guid.Empty) { return false; }
            int sw, hw, phys;
            Radio(h, id, out sw, out hw, out phys);
            bool ok = false;
            IntPtr one = Marshal.AllocHGlobal(12);
            try
            {
                for (int i = 0; i < Math.Max(1, phys); i++)
                {
                    Marshal.WriteInt32(one, 0, i);
                    Marshal.WriteInt32(one, 4, on ? 1 : 2);
                    Marshal.WriteInt32(one, 8, on ? 1 : 2);
                    int r = WlanSetInterface(h, ref id, 4, 12, one, IntPtr.Zero);
                    if (r == 0) { ok = true; } else { Log.Write("wi-fi radio " + i + ": " + r); }
                }
            }
            finally { Marshal.FreeHGlobal(one); }
            return ok;
        }
        finally { WlanCloseHandle(h, IntPtr.Zero); }
    }

    static string ProfileXml(Network n, string key)
    {
        string auth, enc;
        switch (n.Auth)
        {
            case 1: if (n.Secure) { return null; } auth = "open"; enc = "none"; break;   // WEP is too old to set up
            case 4: auth = "WPAPSK"; enc = n.Cipher == 2 ? "TKIP" : "AES"; break;
            case 7: auth = "WPA2PSK"; enc = n.Cipher == 2 ? "TKIP" : "AES"; break;
            case 9: auth = "WPA3SAE"; enc = "AES"; break;
            case 10: auth = "OWE"; enc = "AES"; break;
            default: return null;
        }
        string name = System.Security.SecurityElement.Escape(n.Ssid);
        string hex = BitConverter.ToString(n.Raw ?? Encoding.UTF8.GetBytes(n.Ssid)).Replace("-", "");
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\"?><WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\"><name>").Append(name)
          .Append("</name><SSIDConfig><SSID><hex>").Append(hex).Append("</hex><name>").Append(name)
          .Append("</name></SSID></SSIDConfig><connectionType>ESS</connectionType><connectionMode>auto</connectionMode><MSM><security><authEncryption><authentication>")
          .Append(auth).Append("</authentication><encryption>").Append(enc).Append("</encryption><useOneX>false</useOneX></authEncryption>");
        if (auth != "open" && auth != "OWE")
        {
            sb.Append("<sharedKey><keyType>passPhrase</keyType><protected>false</protected><keyMaterial>")
              .Append(System.Security.SecurityElement.Escape(key ?? "")).Append("</keyMaterial></sharedKey>");
        }
        sb.Append("</security></MSM></WLANProfile>");
        return sb.ToString();
    }

    public static bool NeedsPassword(Network n) { return !n.Saved && n.Secure && n.Auth != 10; }

    // joins a network and waits until Windows says it is on it; null when it worked, else why not
    public static string Join(Network n, string key)
    {
        IntPtr h = Open();
        if (h == IntPtr.Zero) { return "Wi-Fi is not available on this PC."; }
        try
        {
            Guid id = First(h);
            if (id == Guid.Empty) { return "Wi-Fi is not available on this PC."; }
            string profile = n.Profile;
            bool made = false;
            if (!n.Saved || string.IsNullOrEmpty(profile))
            {
                string xml = ProfileXml(n, key);
                if (xml == null) { return "\"" + n.Ssid + "\" needs a company sign-in or uses old WEP security, which JanOS cannot set up."; }
                uint reason;
                int r = WlanSetProfile(h, ref id, 0, xml, null, true, IntPtr.Zero, out reason);
                if (r != 0) { return "Windows did not accept the network (" + r + ", " + reason + "). For a password, use 8 to 63 characters."; }
                profile = n.Ssid;
                made = true;
            }
            var p = new ConnParams { Mode = 0, Profile = profile, BssType = 1 };
            int c = WlanConnect(h, ref id, ref p, IntPtr.Zero);
            if (c == 0)
            {
                for (int i = 0; i < 40; i++)
                {
                    Thread.Sleep(500);
                    int s, sp;
                    if (Joined(h, id, out s, out sp) == n.Ssid) { return null; }
                }
            }
            if (made) { WlanDeleteProfile(h, ref id, profile, IntPtr.Zero); }
            return made && n.Secure ? "Could not join \"" + n.Ssid + "\". Check the password and try again." : "Could not join \"" + n.Ssid + "\".";
        }
        finally { WlanCloseHandle(h, IntPtr.Zero); }
    }

    public static void Disconnect()
    {
        IntPtr h = Open();
        if (h == IntPtr.Zero) { return; }
        try { Guid id = First(h); if (id != Guid.Empty) { WlanDisconnect(h, ref id, IntPtr.Zero); } }
        finally { WlanCloseHandle(h, IntPtr.Zero); }
    }

    public static bool Forget(string profile)
    {
        IntPtr h = Open();
        if (h == IntPtr.Zero) { return false; }
        try { Guid id = First(h); return id != Guid.Empty && WlanDeleteProfile(h, ref id, profile, IntPtr.Zero) == 0; }
        finally { WlanCloseHandle(h, IntPtr.Zero); }
    }

    public static string Security(Network n)
    {
        switch (n.Auth)
        {
            case 1: return n.Secure ? "WEP" : "Open";
            case 4: return "WPA Personal";
            case 7: return "WPA2 Personal";
            case 9: return "WPA3 Personal";
            case 10: return "Enhanced Open";
            case 3: case 6: return "WPA2 Enterprise";
            case 8: case 11: return "WPA3 Enterprise";
            default: return "Secured";
        }
    }
}

// The Bluetooth radio and devices, through Windows' device functions (the same ones Windows' own settings use).
static class Bluetooth
{
#pragma warning disable 649   // set only where Windows' device functions are built in
    public class Device { public string Id, Name; public int Major; public bool Connected, Le; }
#pragma warning restore 649

#if !NOMEDIA
    static Windows.Devices.Radios.Radio Radio()
    {
        foreach (var r in WinRT.Wait(Windows.Devices.Radios.Radio.GetRadiosAsync()))
        {
            if (r.Kind == Windows.Devices.Radios.RadioKind.Bluetooth) { return r; }
        }
        return null;
    }

    // null: this PC has no Bluetooth
    public static bool? On()
    {
        try { var r = Radio(); return r == null ? (bool?)null : r.State == Windows.Devices.Radios.RadioState.On; }
        catch (Exception ex) { Log.Write("bluetooth: " + ex.Message); return null; }
    }

    public static bool SetOn(bool on)
    {
        try
        {
            WinRT.Wait(Windows.Devices.Radios.Radio.RequestAccessAsync());
            var r = Radio();
            if (r == null) { return false; }
            var st = WinRT.Wait(r.SetStateAsync(on ? Windows.Devices.Radios.RadioState.On : Windows.Devices.Radios.RadioState.Off));
            if (st != Windows.Devices.Radios.RadioAccessStatus.Allowed) { Log.Write("bluetooth radio: " + st); }
            return st == Windows.Devices.Radios.RadioAccessStatus.Allowed;
        }
        catch (Exception ex) { Log.Write("bluetooth: " + ex.Message); return false; }
    }

    static readonly string[] Props = { "System.Devices.Aep.IsConnected", "System.Devices.Aep.Bluetooth.Cod.Major", "System.Devices.Aep.CanPair" };

    static Device Make(Windows.Devices.Enumeration.DeviceInformation d, bool le)
    {
        object v;
        var dev = new Device { Id = d.Id, Name = d.Name, Le = le };
        if (d.Properties.TryGetValue("System.Devices.Aep.IsConnected", out v) && v is bool) { dev.Connected = (bool)v; }
        if (d.Properties.TryGetValue("System.Devices.Aep.Bluetooth.Cod.Major", out v) && v != null) { try { dev.Major = Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch (Exception) { } }
        return dev;
    }

    static string[] Selectors(bool paired)
    {
        return new[] {
            Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromPairingState(paired),
            Windows.Devices.Bluetooth.BluetoothLEDevice.GetDeviceSelectorFromPairingState(paired) };
    }

    public static List<Device> Paired()
    {
        var byName = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase);
        var sel = Selectors(true);
        for (int i = 0; i < sel.Length; i++)
        {
            try
            {
                foreach (var d in WinRT.Wait(Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(sel[i], Props, Windows.Devices.Enumeration.DeviceInformationKind.AssociationEndpoint)))
                {
                    if (string.IsNullOrEmpty(d.Name)) { continue; }
                    var dev = Make(d, i == 1);
                    Device had;
                    // a device that does both kinds of Bluetooth shows once, connected if either is
                    if (!byName.TryGetValue(dev.Name, out had) || (dev.Connected && !had.Connected)) { byName[dev.Name] = dev; }
                }
            }
            catch (Exception ex) { Log.Write("bluetooth devices: " + ex.Message); }
        }
        return byName.Values.OrderByDescending(d => d.Connected).ThenBy(d => d.Name).ToList();
    }

    // devices around that can be paired, found for a few seconds
    public static List<Device> Nearby(int seconds)
    {
        var found = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase);
        var watchers = new List<Windows.Devices.Enumeration.DeviceWatcher>();
        var sel = Selectors(false);
        for (int i = 0; i < sel.Length; i++)
        {
            bool le = i == 1;
            var w = Windows.Devices.Enumeration.DeviceInformation.CreateWatcher(sel[i], Props, Windows.Devices.Enumeration.DeviceInformationKind.AssociationEndpoint);
            w.Added += (s, d) =>
            {
                object canPair;
                if (string.IsNullOrEmpty(d.Name) || (d.Properties.TryGetValue("System.Devices.Aep.CanPair", out canPair) && canPair is bool && !(bool)canPair)) { return; }
                lock (found) { if (!found.ContainsKey(d.Name)) { found[d.Name] = Make(d, le); } }
            };
            w.Updated += (s, u) => { };
            w.Removed += (s, u) => { };
            watchers.Add(w);
            w.Start();
        }
        Thread.Sleep(seconds * 1000);
        foreach (var w in watchers) { try { w.Stop(); } catch (Exception) { } }
        lock (found) { return found.Values.OrderBy(d => d.Name).ToList(); }
    }

    // ask(kind, pin): "match" or "show" with a PIN (true to go on), "enter" (returns the PIN typed, or null)
    public static string Pair(Device dev, Func<string, string, string> ask)
    {
        try
        {
            var d = WinRT.Wait(Windows.Devices.Enumeration.DeviceInformation.CreateFromIdAsync(dev.Id));
            var custom = d.Pairing.Custom;
            custom.PairingRequested += (s, a) =>
            {
                var k = a.PairingKind;
                if (k == Windows.Devices.Enumeration.DevicePairingKinds.ConfirmOnly) { a.Accept(); }
                else if (k == Windows.Devices.Enumeration.DevicePairingKinds.DisplayPin) { a.Accept(); ask("show", a.Pin); }
                else if (k == Windows.Devices.Enumeration.DevicePairingKinds.ConfirmPinMatch) { if (ask("match", a.Pin) != null) { a.Accept(); } }
                else if (k == Windows.Devices.Enumeration.DevicePairingKinds.ProvidePin) { string pin = ask("enter", null); if (pin != null) { a.Accept(pin); } }
            };
            var kinds = Windows.Devices.Enumeration.DevicePairingKinds.ConfirmOnly | Windows.Devices.Enumeration.DevicePairingKinds.DisplayPin
                | Windows.Devices.Enumeration.DevicePairingKinds.ConfirmPinMatch | Windows.Devices.Enumeration.DevicePairingKinds.ProvidePin;
            var r = WinRT.Wait(custom.PairAsync(kinds), 60000);
            if (r.Status == Windows.Devices.Enumeration.DevicePairingResultStatus.Paired || r.Status == Windows.Devices.Enumeration.DevicePairingResultStatus.AlreadyPaired) { return null; }
            return "Could not connect to " + dev.Name + " (" + r.Status + "). Put it in pairing mode and try again.";
        }
        catch (Exception ex) { return "Could not connect to " + dev.Name + ": " + ex.Message; }
    }

    public static string Forget(Device dev)
    {
        try
        {
            var d = WinRT.Wait(Windows.Devices.Enumeration.DeviceInformation.CreateFromIdAsync(dev.Id));
            var r = WinRT.Wait(d.Pairing.UnpairAsync(), 20000);
            return r.Status == Windows.Devices.Enumeration.DeviceUnpairingResultStatus.Unpaired || r.Status == Windows.Devices.Enumeration.DeviceUnpairingResultStatus.AlreadyUnpaired
                ? null : "Could not remove " + dev.Name + " (" + r.Status + ").";
        }
        catch (Exception ex) { return "Could not remove " + dev.Name + ": " + ex.Message; }
    }
#else
    public static bool? On() { return null; }
    public static bool SetOn(bool on) { return false; }
    public static List<Device> Paired() { return new List<Device>(); }
    public static List<Device> Nearby(int seconds) { return new List<Device>(); }
    public static string Pair(Device dev, Func<string, string, string> ask) { return "Bluetooth needs a newer Windows 10."; }
    public static string Forget(Device dev) { return "Bluetooth needs a newer Windows 10."; }
#endif

    public static string Glyph(Device d)
    {
        string n = (d.Name ?? "").ToLowerInvariant();
        if (d.Major == 4 || n.Contains("bud") || n.Contains("head") || n.Contains("speaker") || n.Contains("audio") || n.Contains("sound") || n.Contains("pods")) { return "\uE7F6"; }
        if (n.Contains("mouse")) { return "\uE962"; }
        if (n.Contains("keyboard")) { return "\uE765"; }
        if (d.Major == 2 || n.Contains("phone")) { return "\uE8EA"; }
        if (n.Contains("controller") || n.Contains("gamepad") || n.Contains("xbox")) { return "\uE7FC"; }
        return "\uE702";
    }
}

// Sound through Windows' Core Audio: the volume and mute of the output and input, and which device plays.
static class Sound
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class EnumeratorClass { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int Item(int i, out IMMDevice d);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetAt(int i, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant v);
    }
    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Fmt; public int Pid; }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Vt; public ushort R1, R2, R3; public IntPtr P, P2; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr n);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr n);
        [PreserveSig] int GetChannelCount(out int n);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
        [PreserveSig] int SetChannelVolumeLevel(int ch, float db, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(int ch, float v, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(int ch, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(int ch, out float v);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClass { }
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(IntPtr id, IntPtr f);
        [PreserveSig] int GetDeviceFormat(IntPtr id, int def, IntPtr f);
        [PreserveSig] int ResetDeviceFormat(IntPtr id);
        [PreserveSig] int SetDeviceFormat(IntPtr id, IntPtr a, IntPtr b);
        [PreserveSig] int GetProcessingPeriod(IntPtr id, int def, IntPtr a, IntPtr b);
        [PreserveSig] int SetProcessingPeriod(IntPtr id, IntPtr a);
        [PreserveSig] int GetShareMode(IntPtr id, IntPtr m);
        [PreserveSig] int SetShareMode(IntPtr id, IntPtr m);
        [PreserveSig] int GetPropertyValue(IntPtr id, IntPtr k, IntPtr v);
        [PreserveSig] int SetPropertyValue(IntPtr id, IntPtr k, IntPtr v);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }

    public class Device { public string Id, Name; public bool Default; }
    static readonly Guid VolumeId = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
    static Guid none = Guid.Empty;

    static IMMDeviceEnumerator Enumerator() { return (IMMDeviceEnumerator)new EnumeratorClass(); }

    static string Name(IMMDevice d)
    {
        IPropertyStore store;
        if (d.OpenPropertyStore(0, out store) != 0) { return null; }
        try
        {
            var key = new PropertyKey { Fmt = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };
            PropVariant v;
            if (store.GetValue(ref key, out v) != 0) { return null; }
            try { return v.Vt == 31 ? Marshal.PtrToStringUni(v.P) : null; } finally { PropVariantClear(ref v); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    public static List<Device> Devices(bool output)
    {
        var list = new List<Device>();
        IMMDeviceEnumerator en = null;
        try
        {
            en = Enumerator();
            string def = null;
            IMMDevice d;
            if (en.GetDefaultAudioEndpoint(output ? 0 : 1, 1, out d) == 0) { d.GetId(out def); Marshal.ReleaseComObject(d); }
            IMMDeviceCollection all;
            if (en.EnumAudioEndpoints(output ? 0 : 1, 1, out all) != 0) { return list; }
            int n;
            all.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                if (all.Item(i, out d) != 0) { continue; }
                string id;
                d.GetId(out id);
                list.Add(new Device { Id = id, Name = Name(d) ?? "Sound device", Default = id == def });
                Marshal.ReleaseComObject(d);
            }
            Marshal.ReleaseComObject(all);
        }
        catch (Exception ex) { Log.Write("sound devices: " + ex.Message); }
        finally { if (en != null) { Marshal.ReleaseComObject(en); } }
        return list;
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr id, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr id, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator all);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr s);
        [PreserveSig] int SetDisplayName(IntPtr s, IntPtr ctx);
        [PreserveSig] int GetIconPath(out IntPtr s);
        [PreserveSig] int SetIconPath(IntPtr s, IntPtr ctx);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(IntPtr g, IntPtr ctx);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int GetSessionIdentifier(out IntPtr s);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr s);
        [PreserveSig] int GetProcessId(out uint pid);
    }

    // the processes that play or record sound now, on any device; null when Windows does not say
    public static HashSet<uint> Users()
    {
        var found = new HashSet<uint>();
        IMMDeviceEnumerator en = null;
        try
        {
            en = Enumerator();
            IMMDeviceCollection all;
            if (en.EnumAudioEndpoints(2, 1, out all) != 0) { return null; }
            int n;
            all.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice d;
                if (all.Item(i, out d) != 0) { return null; }
                object o;
                var id = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
                if (d.Activate(ref id, 23, IntPtr.Zero, out o) != 0) { return null; }
                IAudioSessionEnumerator list;
                if (((IAudioSessionManager2)o).GetSessionEnumerator(out list) != 0) { return null; }
                int m;
                list.GetCount(out m);
                for (int k = 0; k < m; k++)
                {
                    object s;
                    if (list.GetSession(k, out s) != 0) { continue; }
                    int state;
                    uint pid;
                    var c = (IAudioSessionControl2)s;
                    if (c.GetState(out state) == 0 && state == 1 && c.GetProcessId(out pid) >= 0) { found.Add(pid); }
                    Marshal.ReleaseComObject(s);
                }
                Marshal.ReleaseComObject(list); Marshal.ReleaseComObject(o); Marshal.ReleaseComObject(d);
            }
            Marshal.ReleaseComObject(all);
            return found;
        }
        catch (Exception ex) { Log.Write("who plays sound: " + ex.Message); return null; }
        finally { if (en != null) { Marshal.ReleaseComObject(en); } }
    }

    static T WithVolume<T>(bool output, Func<IAudioEndpointVolume, T> act, T fallback)
    {
        IMMDeviceEnumerator en = null;
        IMMDevice d = null;
        object o = null;
        try
        {
            en = Enumerator();
            if (en.GetDefaultAudioEndpoint(output ? 0 : 1, 1, out d) != 0) { return fallback; }
            Guid iid = VolumeId;
            if (d.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) { return fallback; }
            return act((IAudioEndpointVolume)o);
        }
        catch (Exception ex) { Log.Write("volume: " + ex.Message); return fallback; }
        finally
        {
            if (o != null) { Marshal.ReleaseComObject(o); }
            if (d != null) { Marshal.ReleaseComObject(d); }
            if (en != null) { Marshal.ReleaseComObject(en); }
        }
    }

    // 0-100, or -1 when there is no such device
    public static int Volume(bool output) { return WithVolume(output, v => { float f; v.GetMasterVolumeLevelScalar(out f); return (int)Math.Round(f * 100); }, -1); }
    public static bool SetVolume(bool output, int value)
    {
        return WithVolume(output, v => v.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(100, value)) / 100f, ref none) == 0 && (value == 0 || v.SetMute(false, ref none) == 0), false);
    }
    public static bool Muted(bool output) { return WithVolume(output, v => { bool m; v.GetMute(out m); return m; }, false); }
    public static bool SetMuted(bool output, bool mute) { return WithVolume(output, v => v.SetMute(mute, ref none) == 0, false); }

    public static bool SetDefault(string id)
    {
        try
        {
            var pc = (IPolicyConfig)new PolicyConfigClass();
            bool ok = true;
            for (int role = 0; role < 3; role++) { if (pc.SetDefaultEndpoint(id, role) != 0) { ok = false; } }
            Marshal.ReleaseComObject(pc);
            return ok;
        }
        catch (Exception ex) { Log.Write("sound device: " + ex.Message); return false; }
    }
}

// Power: the active plan's display and sleep timers, the power mode, and when energy saver starts.
static class Power
{
    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
    [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
    [DllImport("powrprof.dll")] static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
    [DllImport("powrprof.dll")] static extern uint PowerGetActualOverlayScheme(out Guid mode);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(ref Guid mode);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

    public static readonly Guid Video = new Guid("7516b95f-f776-4464-8c53-06167f40cc99"), VideoIdle = new Guid("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");
    public static readonly Guid SleepGroup = new Guid("238c9fa8-0aad-41ed-83f4-97be242c8f20"), SleepIdle = new Guid("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
    public static readonly Guid SaverGroup = new Guid("de830923-a562-41af-a086-e3a2c6bad2da"), SaverAt = new Guid("e69653ca-cf7f-4f05-aa73-cb833fa90ad4");
    public static readonly Guid NoGroup = new Guid("fea3413e-7e12-4911-9a77-6f82b2dd1b46"), LockOnWake = new Guid("0e796bdb-100d-47d6-a2d5-f7d2daa51f51");
    public static readonly Guid Efficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a"), Balanced = Guid.Empty, Performance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

    static Guid Scheme()
    {
        IntPtr p;
        if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) { return Guid.Empty; }
        try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); } finally { LocalFree(p); }
    }

    // a setting of the active plan (seconds for timers), or -1
    public static int Read(Guid group, Guid setting, bool battery)
    {
        try
        {
            Guid s = Scheme(), g = group, k = setting;
            uint v;
            uint r = battery ? PowerReadDCValueIndex(IntPtr.Zero, ref s, ref g, ref k, out v) : PowerReadACValueIndex(IntPtr.Zero, ref s, ref g, ref k, out v);
            return r == 0 ? (int)v : -1;
        }
        catch (Exception) { return -1; }
    }

    public static bool Write(Guid group, Guid setting, bool battery, int value)
    {
        try
        {
            Guid s = Scheme(), g = group, k = setting;
            uint r = battery ? PowerWriteDCValueIndex(IntPtr.Zero, ref s, ref g, ref k, (uint)value) : PowerWriteACValueIndex(IntPtr.Zero, ref s, ref g, ref k, (uint)value);
            if (r == 0) { r = PowerSetActiveScheme(IntPtr.Zero, ref s); }   // makes it take effect now
            if (r != 0) { Log.Write("power setting: " + r); }
            return r == 0;
        }
        catch (Exception ex) { Log.Write("power setting: " + ex.Message); return false; }
    }

    // Windows' Balanced plan: the only one where the power mode does anything
    public static readonly Guid BalancedPlan = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static bool OnBalancedPlan { get { return Scheme() == BalancedPlan; } }

    public static Guid Mode()
    {
        try { Guid m; return PowerGetActualOverlayScheme(out m) == 0 ? m : Balanced; } catch (Exception) { return Balanced; }
    }

    public static bool SetMode(Guid mode)
    {
        try { return PowerSetActiveOverlayScheme(ref mode) == 0; } catch (Exception) { return false; }
    }

    public static bool HasBattery { get { return (SystemInformation.PowerStatus.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0; } }

    public static string TimeLeft()
    {
        int s = SystemInformation.PowerStatus.BatteryLifeRemaining;
        if (s <= 0) { return null; }
        var t = TimeSpan.FromSeconds(s);
        return (int)t.TotalHours + ":" + t.Minutes.ToString("00", CultureInfo.InvariantCulture);
    }
}

// The screens: brightness (the built-in screen through WMI, others through DDC/CI), resolutions, and Night Shift,
// which warms the colors at night with the screens' color ramps (JanOS's own, like Windows' night light).
static class Screens
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PHYSICAL_MONITOR { public IntPtr Handle; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string driver, string device, string output, IntPtr init);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc, ushort[] ramp);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, int flags);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr mon, out int n);
    [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr mon, int n, [Out] PHYSICAL_MONITOR[] list);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(int n, PHYSICAL_MONITOR[] list);
    [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr h, out int min, out int cur, out int max);
    [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr h, int value);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);

    // ---- brightness of the main screen, 0-100, or -1 when Windows cannot change it
    public static int Brightness()
    {
        try
        {
            using (var s = new System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
            {
                foreach (System.Management.ManagementObject o in s.Get()) { return Convert.ToInt32(o["CurrentBrightness"], CultureInfo.InvariantCulture); }
            }
        }
        catch (Exception) { }
        int value = -1;
        External(h => { int min, cur, max; if (GetMonitorBrightness(h, out min, out cur, out max) && max > min) { value = (cur - min) * 100 / (max - min); } });
        return value;
    }

    public static bool SetBrightness(int value)
    {
        value = Math.Max(0, Math.Min(100, value));
        try
        {
            using (var s = new System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods"))
            {
                bool any = false;
                foreach (System.Management.ManagementObject o in s.Get()) { o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)value }); any = true; }
                if (any) { return true; }
            }
        }
        catch (Exception) { }
        bool ok = false;
        External(h => { int min, cur, max; if (GetMonitorBrightness(h, out min, out cur, out max) && max > min) { ok = SetMonitorBrightness(h, min + (max - min) * value / 100) || ok; } });
        return ok;
    }

    static void External(Action<IntPtr> act)
    {
        try
        {
            IntPtr mon = MonitorFromPoint(Point.Empty, 1);
            int n;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(mon, out n) || n < 1) { return; }
            var list = new PHYSICAL_MONITOR[n];
            if (!GetPhysicalMonitorsFromHMONITOR(mon, n, list)) { return; }
            try { foreach (var m in list) { act(m.Handle); } } finally { DestroyPhysicalMonitors(n, list); }
        }
        catch (Exception) { }
    }

    // ---- resolutions
    public static DEVMODE Current(string device)
    {
        var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
        EnumDisplaySettings(device, -1, ref dm);
        return dm;
    }

    public static List<DEVMODE> Modes(string device)
    {
        var list = new List<DEVMODE>();
        var cur = Current(device);
        for (int i = 0; ; i++)
        {
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            if (!EnumDisplaySettings(device, i, ref dm)) { break; }
            if (dm.dmBitsPerPel != 32 || dm.dmPelsWidth < 800 || dm.dmPelsHeight < 600 || dm.dmDisplayOrientation != cur.dmDisplayOrientation) { continue; }
            list.Add(dm);
        }
        return list;
    }

    // DISP_CHANGE: 0 done, 1 needs a restart, below 0 refused
    public static int Apply(string device, DEVMODE dm)
    {
        dm.dmFields = 0x80000 | 0x100000 | 0x400000;   // width, height, frequency
        return ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, 1, IntPtr.Zero);
    }

    public static int ScalePercent(Screen s)
    {
        try
        {
            IntPtr mon = MonitorFromPoint(new Point(s.Bounds.Left + 1, s.Bounds.Top + 1), 2);
            uint x, y;
            if (GetDpiForMonitor(mon, 0, out x, out y) == 0) { return (int)Math.Round(x * 100 / 96.0); }
        }
        catch (Exception) { }
        return 100;
    }

    // ---- Night Shift (nightshift=off|on|schedule, nightshift_warmth=0-100, nightshift_from=22:00, nightshift_to=07:00)
    static int applied = -1;

    public static bool NightShiftNow()
    {
        string m = Prefs.Get("nightshift", "off").ToLowerInvariant();
        if (m == "on") { return true; }
        if (m != "schedule") { return false; }
        TimeSpan from = Clock(Prefs.Get("nightshift_from", "22:00"), 22), to = Clock(Prefs.Get("nightshift_to", "07:00"), 7), now = DateTime.Now.TimeOfDay;
        return from <= to ? now >= from && now < to : now >= from || now < to;
    }

    static TimeSpan Clock(string t, int hour)
    {
        TimeSpan v;
        return TimeSpan.TryParse(t, CultureInfo.InvariantCulture, out v) ? v : TimeSpan.FromHours(hour);
    }

    // sets the color ramps when they should change; force after a screen change or waking up (Windows resets them).
    // Until Night Shift is used, the ramps are never touched (another app may set them).
    public static void Follow(bool force)
    {
        int warmth = NightShiftNow() ? Prefs.GetInt("nightshift_warmth", 50, 0, 100) : 0;
        if (warmth == 0 && applied <= 0) { applied = 0; return; }
        if (warmth == applied && !force) { return; }
        if (Warm(warmth)) { applied = warmth; }
    }

    // when JanOS Desktop quits: normal colors again
    public static void Reset() { if (applied > 0) { Warm(0); applied = 0; } }

    // brightness from a slider: only the newest value is sent, in the background (WMI takes a moment)
    static int wanted = -1;
    static bool sending;
    static readonly object gate = new object();
    public static void SetBrightnessSoon(int value)
    {
        lock (gate) { wanted = value; if (sending) { return; } sending = true; }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            while (true)
            {
                int v;
                lock (gate) { v = wanted; wanted = -1; if (v < 0) { sending = false; return; } }
                SetBrightness(v);
            }
        });
    }

    public static bool Warm(int warmth)
    {
        double g = 1 - 0.16 * warmth / 100.0, b = 1 - 0.40 * warmth / 100.0;
        var ramp = new ushort[768];
        for (int i = 0; i < 256; i++)
        {
            ramp[i] = (ushort)(i * 257);
            ramp[256 + i] = (ushort)(i * 257 * g);
            ramp[512 + i] = (ushort)(i * 257 * b);
        }
        bool ok = true;
        foreach (var s in Screen.AllScreens)
        {
            IntPtr dc = CreateDC(s.DeviceName, null, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) { ok = false; continue; }
            try { if (!SetDeviceGammaRamp(dc, ramp)) { ok = false; } } finally { DeleteDC(dc); }
        }
        if (!ok) { Log.Write("night shift: a screen did not take the warmer colors"); }
        return ok;
    }
}

// The desktop picture and color.
static class Backdrop
{
    [DllImport("user32.dll")] static extern bool SetSysColors(int n, int[] which, int[] colors);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(uint action, uint size, string value, uint winIni);

    public static string Current()
    {
        var sb = new StringBuilder(1024);
        Native.SystemParametersInfo(0x73, (uint)sb.Capacity, sb, 0);
        return sb.ToString();
    }

    // style: 10 fill, 6 fit, 2 stretch, 0 center, 22 span
    public static bool Set(string file, string style)
    {
        Reg.Set(@"Control Panel\Desktop", "WallpaperStyle", style, RegistryValueKind.String);
        Reg.Set(@"Control Panel\Desktop", "TileWallpaper", "0", RegistryValueKind.String);
        return SystemParametersInfo(0x14, 0, file, 3);
    }

    public static bool SetColor(Color c)
    {
        Reg.Set(@"Control Panel\Colors", "Background", c.R + " " + c.G + " " + c.B, RegistryValueKind.String);
        bool ok = SetSysColors(1, new[] { 1 }, new[] { c.R | (c.G << 8) | (c.B << 16) });
        return SystemParametersInfo(0x14, 0, "", 3) && ok;
    }

    public static string Style() { return Convert.ToString(Reg.Get(@"Control Panel\Desktop", "WallpaperStyle", "10"), CultureInfo.InvariantCulture); }

    // pictures to choose from: Windows' own wallpapers, then the user's Pictures folder (newest first)
    public static List<string> Pictures()
    {
        var list = new List<string>();
        string[] kinds = { ".jpg", ".jpeg", ".png", ".bmp" };
        try
        {
            string web = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Web\Wallpaper");
            if (Directory.Exists(web)) { list.AddRange(Directory.GetFiles(web, "*.*", SearchOption.AllDirectories).Where(f => kinds.Contains(Path.GetExtension(f).ToLowerInvariant())).OrderBy(f => f)); }
        }
        catch (Exception) { }
        try
        {
            string pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var mine = new List<FileInfo>();
            foreach (string d in new[] { pics, Path.Combine(pics, "Wallpapers") })
            {
                if (Directory.Exists(d)) { mine.AddRange(new DirectoryInfo(d).GetFiles().Where(f => kinds.Contains(f.Extension.ToLowerInvariant()) && f.Length > 60000)); }
            }
            list.AddRange(mine.OrderByDescending(f => f.LastWriteTime).Take(24).Select(f => f.FullName));
        }
        catch (Exception) { }
        return list;
    }

    static readonly Dictionary<string, Bitmap> thumbs = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

    // a small picture of a file, made once in the background
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(Native.SIZE size, int flags, out IntPtr bitmap); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr bind, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    // the picture itself, or Windows' own thumbnail of it for formats .NET cannot read (AVIF, HEIC, WebP)
    static Image Open(string file)
    {
        try { return Image.FromStream(new MemoryStream(File.ReadAllBytes(file)), false, false); }
        catch (Exception) { }
        IntPtr h = IntPtr.Zero;
        try
        {
            IShellItemImageFactory f;
            SHCreateItemFromParsingName(file, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out f);
            if (f.GetImage(new Native.SIZE { cx = 480, cy = 300 }, 0, out h) != 0 || h == IntPtr.Zero) { return null; }
            return Image.FromHbitmap(h);
        }
        catch (Exception ex) { Log.Write("wallpaper picture: " + ex.Message); return null; }
        finally { if (h != IntPtr.Zero) { Native.DeleteObject(h); } }
    }

    public static Bitmap Thumb(string file, Action ready)
    {
        lock (thumbs)
        {
            Bitmap b;
            if (thumbs.TryGetValue(file, out b)) { return b; }
            thumbs[file] = null;
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Bitmap small = null;
            try
            {
                using (var img = Open(file))
                {
                    if (img == null) { throw new IOException("no picture"); }
                    int w = 240, h = 150;
                    small = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        float f = Math.Max(w / (float)img.Width, h / (float)img.Height);
                        g.DrawImage(img, (w - img.Width * f) / 2, (h - img.Height * f) / 2, img.Width * f, img.Height * f);
                    }
                }
            }
            catch (Exception) { }
            lock (thumbs) { thumbs[file] = small; }
            if (small != null && ready != null) { ready(); }
        });
        return null;
    }
}

// Notifications and Focus: Windows' own switches for banners, their sound, the lock screen, and each app.
static class Notify
{
    const string Push = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
    public const string Apps = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

    public static bool Allowed { get { return Reg.GetInt(Push, "ToastEnabled", 1) != 0; } }
    public static void Allow(bool on) { Reg.Set(Push, "ToastEnabled", on ? 1 : 0, RegistryValueKind.DWord); Reg.Announce("Notifications"); }

    public static bool Global(string name) { return Reg.GetInt(Apps, name, 1) != 0; }
    public static void SetGlobal(string name, bool on) { Reg.Set(Apps, name, on ? 1 : 0, RegistryValueKind.DWord); }

    public class App { public string Id, Name; public bool On; }

    // the apps that have shown notifications, with names from the Start menu's list
    public static List<App> List()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in AppIndex.Apps)
        {
            string id = a.Value.Substring(a.Value.IndexOf('\\') + 1);
            if (!names.ContainsKey(id)) { names[id] = a.Key; }
        }
        var list = new List<App>();
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Apps))
            {
                if (k == null) { return list; }
                foreach (string id in k.GetSubKeyNames())
                {
                    string name;
                    if (!names.TryGetValue(id, out name)) { continue; }
                    list.Add(new App { Id = id, Name = name, On = Reg.GetInt(Apps + "\\" + id, "Enabled", 1) != 0 });
                }
            }
        }
        catch (Exception ex) { Log.Write("notifications: " + ex.Message); }
        return list.OrderBy(a => a.Name).ToList();
    }

    public static void SetApp(string id, bool on) { Reg.Set(Apps + "\\" + id, "Enabled", on ? 1 : 0, RegistryValueKind.DWord); }

    // ---- Focus: banners off until a time (focus=on, or focus=until <ISO time>); what was on before comes back
    public static bool FocusOn { get { return Prefs.Get("focus", "off") != "off"; } }

    public static DateTime FocusUntil()
    {
        string f = Prefs.Get("focus", "off");
        DateTime t;
        return f.StartsWith("until ") && DateTime.TryParse(f.Substring(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t) ? t : DateTime.MaxValue;
    }

    public static void StartFocus(TimeSpan? length)
    {
        if (!FocusOn) { Prefs.Set("focus_before", Allowed ? "1" : "0"); }
        Prefs.Set("focus", length.HasValue ? "until " + (DateTime.Now + length.Value).ToString("o", CultureInfo.InvariantCulture) : "on");
        Allow(false);
    }

    public static void EndFocus()
    {
        bool before = Prefs.Get("focus_before", "1") != "0";
        Prefs.Set("focus", "off");
        Allow(before);
    }

    // every minute: ends a Focus whose time is up, and starts or ends the Sleep schedule (10 PM to 7 AM)
    public static void Follow()
    {
        if (FocusOn && DateTime.Now >= FocusUntil()) { EndFocus(); }
        if (Prefs.Get("focus_sleep", "0") != "1") { return; }
        var now = DateTime.Now;
        bool night = now.Hour >= 22 || now.Hour < 7;
        if (night && !FocusOn && Prefs.Get("focus_sleep_day", "") != now.AddHours(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
        {
            // once a night: turning it off by hand keeps it off until the next night
            Prefs.Set("focus_sleep_day", now.AddHours(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            Prefs.Set("focus_mode", "Sleep");
            var end = now.Hour >= 22 ? now.Date.AddDays(1).AddHours(7) : now.Date.AddHours(7);
            StartFocus(end - now);
        }
    }
}

// Camera, microphone and location: Windows' per-account switches, and who used them last.
static class Privacy
{
    const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

    public static bool Allowed(string what) { return !"Deny".Equals(Convert.ToString(Reg.Get(Store + what, "Value", "Allow")), StringComparison.OrdinalIgnoreCase); }
    public static bool DeviceOff(string what) { return "Deny".Equals(Convert.ToString(Reg.Machine(Store + what, "Value", "Allow")), StringComparison.OrdinalIgnoreCase); }
    public static void Allow(string what, bool on) { Reg.Set(Store + what, "Value", on ? "Allow" : "Deny", RegistryValueKind.String); }

    public class Use { public string Name; public DateTime When; public bool Now; }

    public static List<Use> Recent(string what)
    {
        var list = new List<Use>();
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Store + what))
            {
                if (k == null) { return list; }
                foreach (string sub in k.GetSubKeyNames())
                {
                    if (sub == "NonPackaged")
                    {
                        using (var np = k.OpenSubKey(sub)) { if (np != null) { foreach (string exe in np.GetSubKeyNames()) { Add(list, np, exe, ExeName(exe.Replace('#', '\\'))); } } }
                    }
                    else { Add(list, k, sub, PackageName(sub)); }
                }
            }
        }
        catch (Exception ex) { Log.Write("privacy: " + ex.Message); }
        return list.OrderByDescending(u => u.Now).ThenByDescending(u => u.When).Take(6).ToList();
    }

    static void Add(List<Use> list, RegistryKey parent, string sub, string name)
    {
        using (var k = parent.OpenSubKey(sub))
        {
            if (k == null) { return; }
            long start = Convert.ToInt64(k.GetValue("LastUsedTimeStart", 0L)), stop = Convert.ToInt64(k.GetValue("LastUsedTimeStop", 0L));
            if (start <= 0) { return; }
            list.Add(new Use { Name = name, When = DateTime.FromFileTime(Math.Max(start, stop)), Now = stop == 0 || stop < start });
        }
    }

    static string ExeName(string path)
    {
        try { if (File.Exists(path)) { string d = FileVersionInfo.GetVersionInfo(path).FileDescription; if (!string.IsNullOrEmpty(d)) { return d.Trim(); } } } catch (Exception) { }
        return Path.GetFileNameWithoutExtension(path);
    }

    static string PackageName(string family)
    {
        foreach (var a in AppIndex.Apps) { if (a.Value.IndexOf("\\" + family + "!", StringComparison.OrdinalIgnoreCase) >= 0) { return a.Key; } }
        string n = family.Split('_')[0];
        n = n.Substring(n.LastIndexOf('.') + 1);
        return Regex.Replace(n, "([a-z])([A-Z])", "$1 $2");
    }

    public static bool FirewallOn()
    {
        object v = Reg.Machine(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\PublicProfile", "EnableFirewall", 1);
        object w = Reg.Machine(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\StandardProfile", "EnableFirewall", 1);
        return Convert.ToInt32(v) != 0 && Convert.ToInt32(w) != 0;
    }

    // Microsoft Defender's own status (read only); null when Windows does not say
    public static Dictionary<string, object> Defender()
    {
        try
        {
            using (var s = new System.Management.ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", "SELECT * FROM MSFT_MpComputerStatus"))
            {
                foreach (System.Management.ManagementObject o in s.Get())
                {
                    var d = new Dictionary<string, object>();
                    foreach (string p in new[] { "AntivirusEnabled", "RealTimeProtectionEnabled", "AntivirusSignatureLastUpdated", "AntivirusSignatureVersion", "QuickScanEndTime", "FullScanEndTime" })
                    {
                        try { d[p] = o[p]; } catch (Exception) { }
                    }
                    return d;
                }
            }
        }
        catch (Exception ex) { Log.Write("defender status: " + ex.Message); }
        return null;
    }
}

// Accessibility and the mouse, through Windows' SystemParametersInfo.
static class Access
{
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint size, ref int value, uint winIni);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint size, IntPtr value, uint winIni);
    [StructLayout(LayoutKind.Sequential)] struct STICKYKEYS { public int Size, Flags; }
    [StructLayout(LayoutKind.Sequential)] struct HIGHCONTRAST { public int Size, Flags; public IntPtr Scheme; }
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint size, ref STICKYKEYS value, uint winIni);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint size, ref HIGHCONTRAST value, uint winIni);

    static bool GetBool(uint action) { int v = 0; SystemParametersInfo(action, 0, ref v, 0); return v != 0; }
    static bool SetBool(uint action, bool on) { return SystemParametersInfo(action, 0, new IntPtr(on ? 1 : 0), 3); }

    public static bool ReduceMotion { get { return !GetBool(0x1042); } }
    public static bool SetReduceMotion(bool on) { return SetBool(0x1043, !on); }

    public static bool PointerFinder { get { return GetBool(0x101C); } }
    public static bool SetPointerFinder(bool on) { return SetBool(0x101D, on); }

    public static int MouseSpeed { get { int v = 10; SystemParametersInfo(0x70, 0, ref v, 0); return v; } }   // 1-20
    public static bool SetMouseSpeed(int v) { return SystemParametersInfo(0x71, 0, new IntPtr(Math.Max(1, Math.Min(20, v))), 3); }

    public static int KeyRepeat { get { int v = 31; SystemParametersInfo(0x0A, 0, ref v, 0); return v; } }    // 0 slow - 31 fast
    public static bool SetKeyRepeat(int v) { return SystemParametersInfo(0x0B, (uint)Math.Max(0, Math.Min(31, v)), IntPtr.Zero, 3); }
    public static int KeyDelay { get { int v = 1; SystemParametersInfo(0x16, 0, ref v, 0); return v; } }       // 0 short - 3 long
    public static bool SetKeyDelay(int v) { return SystemParametersInfo(0x17, (uint)Math.Max(0, Math.Min(3, v)), IntPtr.Zero, 3); }

    public static bool StickyKeys
    {
        get { var s = new STICKYKEYS { Size = 8 }; SystemParametersInfo(0x3A, 8, ref s, 0); return (s.Flags & 1) != 0; }
    }
    public static bool SetStickyKeys(bool on)
    {
        var s = new STICKYKEYS { Size = 8 };
        SystemParametersInfo(0x3A, 8, ref s, 0);
        s.Flags = on ? s.Flags | 1 : s.Flags & ~1;
        return SystemParametersInfo(0x3B, 8, ref s, 3);
    }

    public static bool HighContrast
    {
        get { var h = new HIGHCONTRAST { Size = Marshal.SizeOf(typeof(HIGHCONTRAST)) }; SystemParametersInfo(0x42, (uint)h.Size, ref h, 0); return (h.Flags & 1) != 0; }
    }
    public static bool SetHighContrast(bool on)
    {
        var h = new HIGHCONTRAST { Size = Marshal.SizeOf(typeof(HIGHCONTRAST)) };
        SystemParametersInfo(0x42, (uint)h.Size, ref h, 0);
        h.Flags = on ? h.Flags | 1 : h.Flags & ~1;
        h.Scheme = IntPtr.Zero;
        return SystemParametersInfo(0x43, (uint)h.Size, ref h, 3);
    }

    public static bool Running(string exe) { return Process.GetProcessesByName(exe).Length > 0; }

    // ---- the screen saver (Lock Screen page)
    public static bool ScreenSaverOn { get { return GetBool(0x10) && Convert.ToString(Reg.Get(@"Control Panel\Desktop", "SCRNSAVE.EXE", "")).Length > 0; } }
    public static int ScreenSaverWait { get { int v = 0; SystemParametersInfo(0x0E, 0, ref v, 0); return v; } }
    public static bool SetScreenSaver(int seconds)
    {
        if (seconds > 0 && Convert.ToString(Reg.Get(@"Control Panel\Desktop", "SCRNSAVE.EXE", "")).Length == 0)
        {
            // none chosen yet: Windows' blank one
            Reg.Set(@"Control Panel\Desktop", "SCRNSAVE.EXE", Path.Combine(Environment.SystemDirectory, "scrnsave.scr"), RegistryValueKind.String);
        }
        if (seconds > 0 && !SystemParametersInfo(0x0F, (uint)seconds, IntPtr.Zero, 3)) { return false; }
        return SystemParametersInfo(0x11, (uint)(seconds > 0 ? 1 : 0), IntPtr.Zero, 3);
    }
    public static bool ScreenSaverSecure { get { return GetBool(0x76); } }
    public static bool SetScreenSaverSecure(bool on) { return SystemParametersInfo(0x77, (uint)(on ? 1 : 0), IntPtr.Zero, 3); }

    // ---- the mouse
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern bool SwapMouseButton(bool swap);
    [DllImport("user32.dll")] static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] static extern bool SetDoubleClickTime(uint ms);
    public static int ScrollLines { get { int v = 3; SystemParametersInfo(0x68, 0, ref v, 0); return v; } }
    public static bool SetScrollLines(int n) { return SystemParametersInfo(0x69, (uint)n, IntPtr.Zero, 3); }
    public static bool SwapButtons { get { return GetSystemMetrics(23) != 0; } }
    public static bool SetSwapButtons(bool on)
    {
        SwapMouseButton(on);
        return SystemParametersInfo(0x21, (uint)(on ? 1 : 0), IntPtr.Zero, 3);
    }
    public static int DoubleClick { get { return (int)GetDoubleClickTime(); } }
    public static bool SetDoubleClick(int ms)
    {
        ms = Math.Max(200, Math.Min(900, ms));
        Reg.Set(@"Control Panel\Mouse", "DoubleClickSpeed", ms.ToString(CultureInfo.InvariantCulture), RegistryValueKind.String);
        return SetDoubleClickTime((uint)ms);
    }
}

// This PC, its account and what starts with it.
static class ThisPC
{
    [StructLayout(LayoutKind.Sequential)] struct MEMORYSTATUSEX { public int Length, Load; public long Total, Free, PageTotal, PageFree, VirtualTotal, VirtualFree, Extended; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("secur32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserNameEx(int format, StringBuilder name, ref int size);

    const string Nt = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    public static string WindowsName()
    {
        string name = Convert.ToString(Reg.Machine(Nt, "ProductName", "Windows"));
        int build;
        int.TryParse(Convert.ToString(Reg.Machine(Nt, "CurrentBuild", "0")), out build);
        if (build >= 22000) { name = name.Replace("Windows 10", "Windows 11"); }   // Windows 11 still names itself 10 here
        return name;
    }

    public static string Version()
    {
        string v = Convert.ToString(Reg.Machine(Nt, "DisplayVersion", Reg.Machine(Nt, "ReleaseId", "")));
        return (v.Length > 0 ? "Version " + v + ", " : "") + "build " + Reg.Machine(Nt, "CurrentBuild", "?") + "." + Reg.Machine(Nt, "UBR", 0);
    }

    public static string Processor() { return Convert.ToString(Reg.Machine(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "")).Trim(); }

    public static string Model()
    {
        string maker = Convert.ToString(Reg.Machine(@"HARDWARE\DESCRIPTION\System\BIOS", "SystemManufacturer", "")).Trim();
        string model = Convert.ToString(Reg.Machine(@"HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", "")).Trim();
        return (maker.Length > 0 && !model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? maker + " " : "") + model;
    }

    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    public static TimeSpan Uptime() { return TimeSpan.FromMilliseconds(GetTickCount64()); }

    public static long Memory() { var m = new MEMORYSTATUSEX { Length = Marshal.SizeOf(typeof(MEMORYSTATUSEX)) }; return GlobalMemoryStatusEx(ref m) ? m.Total : 0; }
    [DllImport("kernel32.dll")] static extern bool GetPhysicallyInstalledSystemMemory(out long kb);
    // memory is counted in 1024s (a 16 GB PC has 17.2 billion bytes), disks in 1000s
    public static string Installed()
    {
        long kb;
        if (!GetPhysicallyInstalledSystemMemory(out kb)) { kb = Memory() / 1024; }
        return Math.Round(kb / 1048576.0, kb < 8 * 1048576L ? 1 : 0).ToString(CultureInfo.CurrentCulture) + " GB";
    }
    public static int MemoryLoad() { var m = new MEMORYSTATUSEX { Length = Marshal.SizeOf(typeof(MEMORYSTATUSEX)) }; return GlobalMemoryStatusEx(ref m) ? m.Load : 0; }

    public static string Wmi(string cls, string prop)
    {
        try
        {
            using (var s = new System.Management.ManagementObjectSearcher("SELECT " + prop + " FROM " + cls))
            {
                var all = new List<string>();
                foreach (System.Management.ManagementObject o in s.Get()) { string v = Convert.ToString(o[prop]).Trim(); if (v.Length > 0 && !all.Contains(v)) { all.Add(v); } }
                return string.Join(", ", all.ToArray());
            }
        }
        catch (Exception) { return ""; }
    }

    public static string Size(long bytes)
    {
        double v = bytes;
        string[] u = { "bytes", "KB", "MB", "GB", "TB" };
        int i = 0;
        while (v >= 1000 && i < u.Length - 1) { v /= 1000; i++; }
        return (i == 0 ? v.ToString("0", CultureInfo.CurrentCulture) : v.ToString(v < 10 ? "0.0" : "0", CultureInfo.CurrentCulture)) + " " + u[i];
    }

    // ---- the account
    public static string FullName()
    {
        var sb = new StringBuilder(256);
        int n = sb.Capacity;
        try { if (GetUserNameEx(3, sb, ref n) && sb.Length > 0) { return sb.ToString(); } } catch (Exception) { }
        return Environment.UserName;
    }

    public static bool IsAdmin()
    {
        try
        {
            var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            var admins = new System.Security.Principal.SecurityIdentifier("S-1-5-32-544");
            if (id.Groups != null && id.Groups.Contains(admins)) { return true; }
            // with UAC the administrators group is in the token only for denying
            return id.Claims.Any(c => c.Type == System.Security.Claims.ClaimTypes.DenyOnlySid && c.Value == "S-1-5-32-544");
        }
        catch (Exception) { return false; }
    }

    public static string Picture()
    {
        try
        {
            string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
            foreach (string size in new[] { "Image192", "Image240", "Image448", "Image96" })
            {
                string f = Convert.ToString(Reg.Machine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\" + sid, size, ""));
                if (f.Length > 0 && File.Exists(f)) { return f; }
            }
        }
        catch (Exception) { }
        return null;
    }

    static Bitmap picture;
    static bool pictureRead;
    public static Bitmap PictureImage()
    {
        if (!pictureRead)
        {
            pictureRead = true;
            try { string f = Picture(); if (f != null) { using (var i = Image.FromStream(new MemoryStream(File.ReadAllBytes(f)))) { picture = new Bitmap(i); } } } catch (Exception) { }
        }
        return picture;
    }

    public static List<string> OtherUsers()
    {
        var list = new List<string>();
        try
        {
            using (var s = new System.Management.ManagementObjectSearcher("SELECT Name, FullName FROM Win32_UserAccount WHERE LocalAccount=True AND Disabled=False"))
            {
                foreach (System.Management.ManagementObject o in s.Get())
                {
                    string n = Convert.ToString(o["Name"]);
                    if (n.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase)) { continue; }
                    string f = Convert.ToString(o["FullName"]);
                    list.Add(f.Length > 0 ? f : n);
                }
            }
        }
        catch (Exception ex) { Log.Write("users: " + ex.Message); }
        return list;
    }

    // ---- login items: the Run keys and the Startup folder, on or off the way Task Manager does it
    public class Startup { public string Name, Command, Where; public bool On, Mine; }
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<Startup> LoginItems()
    {
        var list = new List<Startup>();
        AddRun(list, Registry.CurrentUser, true);
        AddRun(list, Registry.LocalMachine, false);
        try
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (Directory.Exists(folder))
            {
                foreach (string f in Directory.GetFiles(folder))
                {
                    string n = Path.GetFileName(f);
                    if (n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) { continue; }
                    list.Add(new Startup { Name = Path.GetFileNameWithoutExtension(f), Command = f, Where = "StartupFolder|" + n, On = IsOn(Registry.CurrentUser, "StartupFolder", n), Mine = true });
                }
            }
        }
        catch (Exception) { }
        return list.OrderBy(s => s.Name).ToList();
    }

    static void AddRun(List<Startup> list, RegistryKey root, bool mine)
    {
        try
        {
            using (var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (k == null) { return; }
                foreach (string n in k.GetValueNames())
                {
                    if (n.Length == 0) { continue; }
                    list.Add(new Startup { Name = n, Command = Convert.ToString(k.GetValue(n)), Where = "Run|" + n, On = IsOn(root, "Run", n), Mine = mine });
                }
            }
        }
        catch (Exception) { }
    }

    static bool IsOn(RegistryKey root, string kind, string name)
    {
        try
        {
            using (var k = root.OpenSubKey(Approved + kind))
            {
                var b = k == null ? null : k.GetValue(name) as byte[];
                return b == null || b.Length == 0 || (b[0] & 1) == 0;
            }
        }
        catch (Exception) { return true; }
    }

    public static void SetLoginItem(Startup s, bool on)
    {
        var parts = s.Where.Split(new[] { '|' }, 2);
        var b = new byte[12];
        b[0] = (byte)(on ? 2 : 3);
        if (!on) { BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(b, 4); }
        Reg.Set(Approved + parts[0], parts[1], b, RegistryValueKind.Binary);
    }

    // ---- date and time
    public static bool Clock24 { get { return !Convert.ToString(Reg.Get(@"Control Panel\International", "sShortTime", "h:mm tt")).Contains("t"); } }
    public static void SetClock24(bool on)
    {
        Reg.Set(@"Control Panel\International", "sShortTime", on ? "HH:mm" : "h:mm tt", RegistryValueKind.String);
        Reg.Set(@"Control Panel\International", "sTimeFormat", on ? "HH:mm:ss" : "h:mm:ss tt", RegistryValueKind.String);
        Reg.Announce("intl");
    }

    public static int FirstDay { get { return Reg.GetInt(@"Control Panel\International", "iFirstDayOfWeek", 6); } }   // 0 Monday ... 6 Sunday
    public static void SetFirstDay(int d) { Reg.Set(@"Control Panel\International", "iFirstDayOfWeek", d.ToString(CultureInfo.InvariantCulture), RegistryValueKind.String); Reg.Announce("intl"); }
}

// ---------------------------------------------------------------- window buttons
// Red, yellow and green buttons on the windows of every app. No other program is changed: JanOS lays a thin window of
// its own over the place where the app has its Windows buttons, in the title bar's color, and follows the app's window.
// It asks each window where those buttons are (WM_NCHITTEST, as Windows' snap layouts do), so apps that draw their own
// title bar (browsers, chat apps) work too; a window that does not answer keeps its own buttons.
// They swipe: drag them, or slide two fingers sideways over them, to the other side of the title bar.
//   buttons=0 off; buttons_side=auto, left or right; buttons_apps=<program>:<side>,... the ones that were swiped;
//   buttons_size=small, medium or large; buttons_color=graphite; buttons_order=mac (red first on the right side too)
// All of it runs on a thread of its own, so a busy app never makes the menu bar or the Dock wait.
static class WindowButtons
{
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint kind);
    [DllImport("gdi32.dll")] static extern int GetPixel(IntPtr dc, int x, int y);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out Native.RECT value, int size);

    static readonly Dictionary<IntPtr, Bar> bars = new Dictionary<IntPtr, Bar>();
    static readonly Dictionary<IntPtr, int> due = new Dictionary<IntPtr, int>();       // windows to look at again, and when
    static readonly List<IntPtr> hooks = new List<IntPtr>();
    static readonly Native.WinEventProc proc = OnEvent;
    static Control home;                 // a control of the buttons' thread
    static Control ui;                   // and one of JanOS Desktop's own
    static System.Windows.Forms.Timer clock;
    static float scale = 1;
    static volatile bool on;
    // the choices, copied when the settings change
    static string side = "auto", size = "medium";
    static bool graphite, macOrder;
    static Dictionary<string, string> apps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    static int S(float v) { return (int)Math.Round(v * scale); }

    public static bool On { get { return Prefs.Get("buttons", "1") != "0"; } }

    public static void Start(Control main, float factor)
    {
        if (home != null) { Choices(); return; }
        ui = main;
        scale = factor;
        Read();
        var ready = new ManualResetEvent(false);
        var t = new Thread(() =>
        {
            home = new Control();
            var made = home.Handle;
            clock = new System.Windows.Forms.Timer { Interval = 40 };
            clock.Tick += (s, e) => LookAgain();
            Application.ThreadException += (s, e) => Log.Write("window buttons: " + e.Exception.Message);
            ready.Set();
            Follow();
            Application.Run();
            Leave();
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Name = "Window buttons";
        t.Start();
        ready.WaitOne(3000);
    }

    // on JanOS Desktop's thread, when the settings changed
    public static void Choices()
    {
        if (home == null) { return; }
        Read();
        try { home.BeginInvoke(new Action(() => { Follow(); foreach (var b in bars) { b.Value.Settle(); Again(b.Key, 500); } })); } catch (Exception) { }
    }

    // after the minimize animation: a title bar's color read while it was over the window is not the title bar's
    public static void LookAtAll()
    {
        if (home == null || !on) { return; }
        try { home.BeginInvoke(new Action(() => { foreach (var h in bars.Keys.ToList()) { Again(h, 60); } })); } catch (Exception) { }
    }

    static void Read()
    {
        side = Prefs.Get("buttons_side", "auto").ToLowerInvariant();
        size = Prefs.Get("buttons_size", "medium").ToLowerInvariant();
        graphite = Prefs.Get("buttons_color", "") == "graphite";
        macOrder = Prefs.Get("buttons_order", "") == "mac";
        var a = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string one in Prefs.Get("buttons_apps", "").Split(','))
        {
            int i = one.LastIndexOf(':');
            if (i > 0) { a[one.Substring(0, i).Trim()] = one.Substring(i + 1).Trim().ToLowerInvariant(); }
        }
        apps = a;
        on = On;
    }

    static void Follow()
    {
        if (!on) { Leave(); return; }
        if (hooks.Count > 0) { return; }
        // in front; minimized and back; closed, shown, hidden; moved or renamed; cloaked (another desktop) and back
        foreach (var r in new[] { new uint[] { 3, 3 }, new uint[] { 0x16, 0x17 }, new uint[] { 0x8001, 0x8003 }, new uint[] { 0x800B, 0x800C }, new uint[] { 0x8017, 0x8018 } })
        {
            hooks.Add(Native.SetWinEventHook(r[0], r[1], IntPtr.Zero, proc, 0, 0, 2));     // 2: not JanOS's own windows
        }
        Native.EnumWindows((h, l) => { if (Fits(h)) { Again(h, 0); } return true; }, IntPtr.Zero);
    }

    static void Leave()
    {
        foreach (var h in hooks) { Native.UnhookWinEvent(h); }
        hooks.Clear();
        due.Clear();
        foreach (var b in bars.Values.ToList()) { b.End(); }
        bars.Clear();
    }

    static bool Fits(IntPtr h)
    {
        if (!Apps.IsAppWindow(h) || Native.IsIconic(h)) { return false; }
        uint pid;
        Native.GetWindowThreadProcessId(h, out pid);
        return pid != Apps.Self;
    }

    static void Again(IntPtr h, int wait)
    {
        int at = Environment.TickCount + wait, old;
        if (!due.TryGetValue(h, out old) || at - old < 0) { due[h] = at; }
        if (!clock.Enabled) { clock.Start(); }
    }

    static void LookAgain()
    {
        int now = Environment.TickCount;
        foreach (var h in due.Where(d => now - d.Value >= 0).Select(d => d.Key).ToList())
        {
            due.Remove(h);
            try { Look(h); } catch (Exception ex) { Log.Write("window buttons: " + ex.Message); }
        }
        if (due.Count == 0) { clock.Stop(); }
    }

    static void Forget(IntPtr h)
    {
        Bar b;
        due.Remove(h);
        calmSince.Remove(h);
        if (bars.TryGetValue(h, out b)) { bars.Remove(h); b.End(); }
    }

    static void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        if (obj != 0 || child != 0 || h == IntPtr.Zero || !on) { return; }       // the pointer and the carets move too
        try
        {
            Bar b;
            bars.TryGetValue(h, out b);
            switch (ev)
            {
                case 3:
                    if (b == null) { if (Fits(h)) { Again(h, 0); Again2(h); } }
                    foreach (var x in bars.Values) { x.Front(x == b); }
                    if (b != null) { Again(h, 90); Again2(h); }                             // its title bar changes color when it comes to the front
                    break;
                case 0x16: case 0x8003: case 0x8017: if (b != null) { b.Cover(false); } break;
                case 0x8001: if (b != null) { Forget(h); } break;
                case 0x17: case 0x8018: Again(h, 0); if (Fits(h)) { Again2(h); } break;       // a Store app comes this way, before it has drawn itself
                case 0x8002: if (Native.GetWindow(h, 4) == IntPtr.Zero && Fits(h)) { Again(h, 0); Again2(h); } break;
                case 0x800B: if (b != null) { b.Moved(); } break;
                case 0x800C: if (b != null) { b.Renamed(); } else if (GetAncestor(h, 2) == h && Fits(h)) { Again(h, 60); Again2(h); } break;
            }
        }
        catch (Exception ex) { Log.Write("window buttons: " + ex.Message); }
    }

    // a new window often makes its title bar a moment after it shows
    // (Store apps show an empty window of another color for some seconds)
    static void Again2(IntPtr h)
    {
        if (!later.Add(h)) { return; }
        int n = 0;
        var t = new System.Windows.Forms.Timer { Interval = 700 };
        t.Tick += (s, e) =>
        {
            bool there = on && Native.IsWindowVisible(h);
            if (there) { Again(h, 0); }
            if (!there || ++n == 5) { later.Remove(h); t.Stop(); t.Dispose(); } else { t.Interval = n == 1 ? 1500 : n == 2 ? 3500 : n == 3 ? 7000 : 14000; }
        };
        t.Start();
    }
    static readonly HashSet<IntPtr> later = new HashSet<IntPtr>();

    static bool FrameOf(IntPtr h, out Rectangle r)
    {
        Native.RECT f;
        r = Rectangle.Empty;
        if (DwmGetWindowAttribute(h, 9, out f, 16) != 0) { return false; }
        r = Rectangle.FromLTRB(f.Left, f.Top, f.Right, f.Bottom);
        // a full window of a Store app reaches a little past the edges of the screen's free part, under the menu bar
        if (Native.IsZoomed(h)) { var seen = Rectangle.Intersect(r, Screen.FromHandle(h).WorkingArea); if (seen.Width > S(150)) { r = seen; } }
        return r.Width > S(150) && r.Height > S(60);
    }

    // which part of the window is at a point of the screen (2 title bar, 3 its icon, 8 minimize, 9 maximize, 20 close); -1: no answer
    static int AskOne(IntPtr h, int x, int y)
    {
        IntPtr r;
        return SendMessageTimeout(h, 0x84, IntPtr.Zero, new IntPtr((y << 16) | (x & 0xFFFF)), 2, 80, out r) == IntPtr.Zero ? -1 : r.ToInt32();
    }

    // File Explorer, Terminal and Store apps have windows inside for their title bar and for what they draw in it. The
    // window itself says "title bar" where those hold tabs, a menu or a back arrow, or does not tell about the buttons.
    struct Inner { public IntPtr Handle; public Rectangle At; }
    static readonly List<Inner> inner = new List<Inner>();              // those in the title bar being looked at, the upper ones first

    static void Inside(IntPtr h, Rectangle f)
    {
        inner.Clear();
        var row = new Rectangle(f.X, f.Y, f.Width, S(40));
        EnumChildWindows(h, (c, l) =>
        {
            Native.RECT q;
            // a switched-off one gets no clicks (browsers draw on such a window)
            if (inner.Count >= 12 || !Native.IsWindowVisible(c) || (Native.GetWindowLong(c, -16) & 0x08000000) != 0 || !GetWindowRect(c, out q)) { return true; }
            var at = Rectangle.FromLTRB(q.Left, q.Top, q.Right, q.Bottom);
            if (at.IntersectsWith(row)) { inner.Add(new Inner { Handle = c, At = at }); }
            return true;
        }, IntPtr.Zero);
    }
    delegate bool ChildProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, ChildProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Native.RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);

    static int Hit(IntPtr h, int x, int y)
    {
        int own = AskOne(h, x, y);
        if (own == -1 || own == 8 || own == 9 || own == 20) { return own; }
        int first = 0;
        foreach (var c in inner)
        {
            if (!c.At.Contains(x, y)) { continue; }
            int hit = AskOne(c.Handle, x, y);
            if (hit == 8 || hit == 9 || hit == 20) { return hit; }
            if (first == 0 && hit > 0) { first = hit; }
        }
        return first != 0 ? first : own;
    }

    // Does the app draw something in its title bar between two places? Asked of the window's own picture, without JanOS's
    // buttons and whatever covers it. null: it gives no picture.
    static bool? Drawn(IntPtr h, Rectangle f, int height, int from, int to)
    {
        Native.RECT q;
        if (to <= from || !GetWindowRect(h, out q)) { return null; }
        int dx = f.X - q.Left, dy = f.Y - q.Top, top = S(5), rows = Math.Max(1, height - S(9));
        using (var b = new Bitmap(dx + to, dy + height, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(b))
            {
                IntPtr dc = g.GetHdc();
                bool ok = PrintWindow(h, dc, 2);
                g.ReleaseHdc(dc);
                if (!ok) { return null; }
            }
            var d = b.LockBits(new Rectangle(dx + from, dy + top, to - from, rows), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                var line = new int[to - from];
                int back = 0, ink = 0;
                for (int y = 0; y < rows; y++)
                {
                    Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), line, 0, line.Length);
                    if (y == 0) { back = line[line.Length - 1]; }
                    foreach (int c in line)
                    {
                        if (Math.Abs((c & 255) - (back & 255)) + Math.Abs(((c >> 8) & 255) - ((back >> 8) & 255)) + Math.Abs(((c >> 16) & 255) - ((back >> 16) & 255)) > 60) { ink++; }
                    }
                }
                return ink > S(6);
            }
            finally { b.UnlockBits(d); }
        }
    }

    // Zone: how far from the right edge its buttons begin. Plain: a title bar drawn by Windows. Titled: drawn by the app,
    // with nothing but its title. Free: the left end has room.
    class Shape { public int Zone, Height; public bool Plain, Free, Titled; }

    static Shape Ask(IntPtr h, Rectangle f)
    {
        Inside(h, f);
        int y = f.Top + S(10), found = 0, close = 0, step = Math.Max(2, S(4));
        for (int x = f.Right - S(6); x > Math.Max(f.Left, f.Right - S(270)); x -= step)
        {
            int hit = Hit(h, x, y);
            if (hit == -1) { return null; }
            if (hit == 20 || hit == 8 || hit == 9) { found = x; if (hit == 20 && close == 0) { close = x; } }
            else if (close == 0 && f.Right - x > S(30)) { return null; }        // no close button in the corner
            else if (close != 0 && found - x > S(10)) { break; }
        }
        if (close == 0) { return null; }
        for (int i = 0; i < step && Hit(h, found - 1, y) >= 8 && found > f.Left; i++) { found--; }
        var s = new Shape { Zone = f.Right - found };
        int low = y;
        while (low < f.Top + S(60) && Hit(h, close, low + 2) == 20) { low += 2; }
        s.Height = Math.Max(S(24), low + 2 - f.Top);
        // the left end is free when it is only title bar and icon
        s.Free = true;
        for (int x = f.Left + S(10); x <= f.Left + S(82) && s.Free; x += S(9)) { int hit = Hit(h, x, f.Top + s.Height / 2); s.Free = hit == 2 || hit == 3; }
        // a title bar drawn by Windows: the app's own part begins under it
        var p = new Native.POINT();
        ClientToScreen(h, ref p);
        s.Plain = s.Free && p.Y - f.Top >= s.Height - S(6);
        if (s.Plain)
        {
            int mid = f.Left + Math.Max(S(90), (f.Width - s.Zone) / 2), end = y;
            while (end < f.Top + S(60) && Hit(h, mid, end + 1) == 2) { end++; }
            s.Height = Math.Max(s.Height, end + 1 - f.Top);
        }
        else if (s.Free)
        {
            // the app draws its own: is there a title where the buttons would go, and only that?
            int over = S(82), right = f.Width - s.Zone, half = Math.Max(over, right / 2);
            if (Drawn(h, f, s.Height, S(4), over) != false)
            {
                bool only = true;
                for (int x = over; x < right && only; x += S(24)) { int hit = Hit(h, f.Left + x, f.Top + s.Height / 2); only = hit == 2 || hit == 3; }
                s.Titled = only && Apps.TitleOf(h).Length > 0 && Drawn(h, f, s.Height, half, right - S(2)) == false;
                s.Free = s.Titled;
            }
        }
        return s;
    }
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Native.POINT p);

    static void Look(IntPtr h)
    {
        Rectangle f;
        if (!Fits(h) || !FrameOf(h, out f)) { Bar gone; if (bars.TryGetValue(h, out gone)) { gone.Cover(false); } return; }
        Bar b;
        bars.TryGetValue(h, out b);
        var s = Ask(h, f);
        // Windows 11 lights up a button it is asked about: nothing is under the pointer
        foreach (var c in inner) { Native.PostMessage(c.Handle, 0x2A2, IntPtr.Zero, IntPtr.Zero); }
        if (s == null) { if (b != null) { b.Cover(false); } return; }            // full screen, or it does not say
        if (!s.Plain && s.Free && !Calm(h)) { s.Free = s.Titled = false; }
        else if (!s.Free) { calmSince.Remove(h); }
        if (b == null)
        {
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            b = new Bar(h, Path.GetFileName(Apps.ExeOfPid(pid) ?? "?"));
            bars[h] = b;
        }
        b.Fit(s, f);
    }

    // A Store app shows an empty window with only its name while it starts, and draws its own title bar (a back arrow, a
    // search field) when it is ready, sometimes many seconds later. The left end counts as free only after the app's own
    // part is there and it has stayed free for a while; until then the buttons are at the right.
    static readonly Dictionary<IntPtr, int> calmSince = new Dictionary<IntPtr, int>();
    static bool Calm(IntPtr h)
    {
        if (ClassOf(h) != "ApplicationFrameWindow") { return true; }
        int now = Environment.TickCount, since;
        if (!inner.Any(c => ClassOf(c.Handle) == "Windows.UI.Core.CoreWindow")) { calmSince.Remove(h); return false; }
        if (!calmSince.TryGetValue(h, out since)) { calmSince[h] = since = now; }
        if (now - since >= 3000) { return true; }
        Again(h, 3050 - (now - since));
        return false;
    }

    static string ClassOf(IntPtr h) { var s = new StringBuilder(64); GetClassName(h, s, 64); return s.ToString(); }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

    // the same where another window covers it: the window draws itself once more, for JanOS only
    static Color? Under(IntPtr h, int x, int y)
    {
        Native.RECT r;
        if (!Native.GetWindowRect(h, out r) || x < r.Left || y < r.Top || x >= r.Right || y - r.Top > S(60)) { return null; }
        using (var b = new Bitmap(x - r.Left + 1, y - r.Top + 1, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(b)) { IntPtr dc = g.GetHdc(); bool ok = PrintWindow(h, dc, 2); g.ReleaseHdc(dc); if (!ok) { return null; } }
            var c = b.GetPixel(b.Width - 1, b.Height - 1);
            return Color.FromArgb(c.R, c.G, c.B);
        }
    }

    // the color of a window's title bar at a point
    static Color? ColorAt(IntPtr h, int x, int y)
    {
        if (GetAncestor(WindowFromPoint(new Native.POINT { X = x, Y = y }), 2) != h) { return Under(h, x, y); }
        IntPtr dc = Native.GetDC(IntPtr.Zero);
        int c = GetPixel(dc, x, y);
        Native.ReleaseDC(IntPtr.Zero, dc);
        return c == -1 ? (Color?)null : Color.FromArgb(c & 0xFF, (c >> 8) & 0xFF, (c >> 16) & 0xFF);
    }

    static void Save(string exe, string where)
    {
        try
        {
            ui.BeginInvoke(new Action(() =>
            {
                var a = new Dictionary<string, string>(apps, StringComparer.OrdinalIgnoreCase);
                a[exe] = where;
                Prefs.Set("buttons_apps", string.Join(",", a.Select(x => x.Key + ":" + x.Value).ToArray()));
            }));
        }
        catch (Exception) { }
    }

    static readonly Color[] Fills = { Color.FromArgb(255, 95, 87), Color.FromArgb(254, 188, 46), Color.FromArgb(40, 200, 64) };
    static readonly Color[] Edges = { Color.FromArgb(224, 68, 62), Color.FromArgb(222, 161, 35), Color.FromArgb(26, 171, 41) };

    // the three buttons; x: their left end; lit: colors (the window in front, or the pointer is over them)
    static void Draw(Graphics g, float x, float middle, float d, float pitch, bool redFirst, bool lit, bool marks, int pressed, bool canMin, bool canMax, bool darkBar, bool full)
    {
        for (int slot = 0; slot < 3; slot++)
        {
            int i = redFirst ? slot : 2 - slot;
            var r = new RectangleF(x + slot * pitch, middle - d / 2, d, d);
            bool can = i == 0 || (i == 1 ? canMin : canMax);
            Color fill = graphite ? Color.FromArgb(142, 142, 147) : Fills[i], edge = graphite ? Color.FromArgb(118, 118, 124) : Edges[i];
            if (!lit || !can) { fill = darkBar ? Color.FromArgb(84, 84, 88) : Color.FromArgb(206, 206, 210); edge = darkBar ? Color.FromArgb(98, 98, 102) : Color.FromArgb(188, 188, 192); }
            if (pressed == i && can) { fill = Motion.Blend(fill, Color.Black, 0.22); }
            using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Motion.Blend(fill, Color.White, 0.16), fill, LinearGradientMode.Vertical)) { g.FillEllipse(b, r); }
            using (var p = new Pen(edge, Math.Max(1f, d / 18))) { g.DrawEllipse(p, r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1); }
            if (!marks || !can) { continue; }
            float cx = r.X + d / 2, cy = r.Y + d / 2, k = d * 0.23f;
            Color ink = Color.FromArgb(150, 0, 0, 0);
            using (var p = new Pen(ink, d * 0.115f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (i == 0) { g.DrawLine(p, cx - k, cy - k, cx + k, cy + k); g.DrawLine(p, cx + k, cy - k, cx - k, cy + k); }
                else if (i == 1) { g.DrawLine(p, cx - k * 1.25f, cy, cx + k * 1.25f, cy); }
                else
                {
                    // two corners pointing out, or in when the window is full already
                    float o = full ? d * 0.05f : d * 0.27f, n = full ? d * 0.33f : -d * 0.12f;
                    using (var b = new SolidBrush(ink))
                    {
                        g.FillPolygon(b, new[] { new PointF(cx - o, cy - o), new PointF(cx - n, cy - o), new PointF(cx - o, cy - n) });
                        g.FillPolygon(b, new[] { new PointF(cx + o, cy + o), new PointF(cx + n, cy + o), new PointF(cx + o, cy + n) });
                    }
                }
            }
        }
    }

    // one app window's title bar: nothing but the buttons and the patches under them is there for the pointer
    class Bar : Form
    {
        readonly IntPtr target;
        readonly string exe;
        Shape shape;
        Rectangle frame;
        Color rightBack = Color.White, leftBack = Color.White;
        bool active, over, dragging;
        int hot = -1, pressed = -1, downX, grab, wheel;
        double at = -1, goal;                 // the left end of the buttons, from the window's left edge
        readonly System.Windows.Forms.Timer glide = new System.Windows.Forms.Timer { Interval = 15 };
        double glideFrom;
        int glideStart;
        Cap cap;

        public Bar(IntPtr target, string exe)
        {
            this.target = target;
            this.exe = exe;
            Text = "JanOS Window Buttons";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            glide.Tick += (s, e) => Glide();
        }

        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000; return cp; } }
        protected override bool ShowWithoutActivation { get { return true; } }

        float D { get { return (size == "small" ? 12 : size == "large" ? 17 : 14) * scale; } }
        float Pitch { get { return D * 1.6f; } }
        int Wide { get { return (int)Math.Ceiling(Pitch * 2 + D); } }
        int Pad { get { return Math.Max(S(11), (int)((shape.Height - D) / 2)); } }
        string Side
        {
            get
            {
                string s;
                if (apps.TryGetValue(exe, out s) && (s == "left" || s == "right")) { return s; }
                return side == "left" || side == "right" ? side : (shape.Free ? "left" : "right");
            }
        }
        double Rest { get { return Side == "left" ? Pad : frame.Width - Pad - Wide; } }
        // red is at the outer edge on both sides, unless the Mac order is chosen
        bool RedFirst { get { return macOrder || at + Wide / 2.0 < frame.Width / 2.0; } }
        bool NeedsCap { get { return (shape.Plain || shape.Titled) && Side == "left" && !dragging; } }

        public void Fit(Shape s, Rectangle f)
        {
            shape = s;
            frame = f;
            active = Native.GetForegroundWindow() == target;
            Colors();
            at = goal = Rest;
            glide.Stop();
            Cover(true);
            Render();
            Order();
        }

        void Colors()
        {
            int y = frame.Top + S(5);
            var r = shape.Plain ? ColorAt(target, frame.Left + frame.Width / 2, frame.Top + 2) : ColorAt(target, frame.Right - shape.Zone - S(5), y);
            if (r.HasValue) { rightBack = r.Value; }
            var l = shape.Plain ? r : ColorAt(target, frame.Left + (shape.Titled ? (frame.Width - shape.Zone) * 3 / 4 : Pad * 2 + Wide + S(4)), y);
            if (l.HasValue) { leftBack = l.Value; }
        }

        // the settings changed
        public void Settle()
        {
            if (shape == null) { return; }
            glideFrom = at; goal = Rest; glideStart = Environment.TickCount;
            if (Motion.Reduced || !Visible) { at = goal; Render(); } else { glide.Start(); }
        }

        void Glide()
        {
            double t = (Environment.TickCount - glideStart) / 380.0;
            at = glideFrom + (goal - glideFrom) * (t >= 1 ? 1 : Motion.Spring(t));
            if (t >= 1) { glide.Stop(); }
            Render();
        }

        public void Cover(bool show)
        {
            if (show == Visible) { return; }
            if (show) { Show(); } else { over = false; hot = pressed = -1; dragging = false; Hide(); if (cap != null) { cap.Hide(); } }
        }

        public void End()
        {
            glide.Dispose();
            if (cap != null) { cap.Dispose(); cap = null; }
            Dispose();
        }

        public void Front(bool now)
        {
            if (shape == null || !Visible) { return; }
            if (active != now) { active = now; Render(); }
            Order();
        }

        public void Moved()
        {
            if (shape == null) { return; }
            Rectangle f;
            if (Native.IsIconic(target) || !FrameOf(target, out f)) { Cover(false); return; }
            if (f == frame) { return; }
            bool sized = f.Size != frame.Size;
            frame = f;
            if (!sized)
            {
                if (Visible) { Location = f.Location; if (cap != null && cap.Visible) { cap.Location = new Point(f.X, f.Y + CapTop); } }
                return;
            }
            // the buttons keep their place from the edge; what the title bar looks like now is asked when the window rests
            if (!dragging) { at = goal = Rest; glide.Stop(); }
            if (Visible) { Render(); }
            Again(target, 70);
        }

        public void Renamed() { if (Visible && shape != null && NeedsCap) { DrawCap(); } }

        // just above its app's window, so any window that covers the app covers these too
        void Order()
        {
            if (!Visible) { return; }
            IntPtr p = Native.GetWindow(target, 3);
            if (p == Handle) { return; }
            if (cap != null && cap.Visible && p == cap.Handle && Native.GetWindow(p, 3) == Handle) { return; }
            while (p == Handle || (cap != null && p == cap.Handle)) { p = Native.GetWindow(p, 3); }
            bool top = (Native.GetWindowLong(target, -20) & 8) != 0;
            if (p == IntPtr.Zero || (!top && (Native.GetWindowLong(p, -20) & 8) != 0)) { p = top ? new IntPtr(-1) : IntPtr.Zero; }
            SetWindowPos(Handle, p, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200);
            if (cap != null && cap.Visible) { SetWindowPos(cap.Handle, Handle, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200); }
        }

        int CapTop { get { return 3; } }

        // the corner of the title bar's patch, round where the window's own corner is
        void Patch(Graphics g, Rectangle r, Color c, bool leftCorner, bool rightCorner)
        {
            int k = Native.IsZoomed(target) ? 0 : S(8);
            using (var b = new SolidBrush(c))
            {
                if (k == 0 || (!leftCorner && !rightCorner)) { g.FillRectangle(b, r); return; }
                using (var p = new GraphicsPath())
                {
                    if (leftCorner) { p.AddArc(r.X, r.Y, k * 2, k * 2, 180, 90); } else { p.AddLine(r.X, r.Y, r.X, r.Y); }
                    if (rightCorner) { p.AddArc(r.Right - k * 2, r.Y, k * 2, k * 2, 270, 90); } else { p.AddLine(r.Right, r.Y, r.Right, r.Y); }
                    p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
                    p.CloseFigure();
                    g.FillPath(b, p);
                }
            }
        }

        void Render()
        {
            if (shape == null || frame.Width < 1) { return; }
            int w = frame.Width, h = shape.Height, edge = Native.IsZoomed(target) ? 0 : 1;
            int style = Native.GetWindowLong(target, -16);
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    // over Windows' own buttons, wherever JanOS's are: a click there must never close the window unseen
                    // (its last rows stay to be seen, for a line under the title bar, but take the clicks too)
                    int thin = shape.Plain ? 0 : S(2);
                    if (thin > 0) { using (var b = new SolidBrush(Color.FromArgb(1, 0, 0, 0))) { g.FillRectangle(b, w - shape.Zone, h - thin, shape.Zone, thin); } }
                    Patch(g, new Rectangle(w - shape.Zone, edge, shape.Zone - edge, h - edge - thin), rightBack, false, true);
                    if (Side == "left" && !dragging) { Patch(g, new Rectangle(edge, edge, Pad * 2 + Wide, h - edge), leftBack, true, false); }
                    var back = at < w / 2.0 ? leftBack : rightBack;
                    bool dark = back.GetBrightness() < 0.5f;
                    if (dragging || glide.Enabled)
                    {
                        var pill = new RectangleF((float)at - S(9), h / 2f - D / 2 - S(5), Wide + S(18), D + S(10));
                        using (var p = Theme.Round(pill, pill.Height / 2)) using (var b = new SolidBrush(Color.FromArgb(235, Motion.Blend(back, dark ? Color.White : Color.Black, 0.12)))) { g.FillPath(b, p); }
                    }
                    Draw(g, (float)at, h / 2f, D, Pitch, RedFirst, active || over || dragging, over || dragging, hot == pressed ? pressed : -1, (style & 0x20000) != 0, (style & 0x10000) != 0, dark, Native.IsZoomed(target));
                }
                Layered.Apply(this, bmp, frame.Location);
            }
            if (NeedsCap) { DrawCap(); } else if (cap != null && cap.Visible) { cap.Hide(); }
        }

        // a title bar drawn by Windows has its icon and title where the buttons are now: the title goes to the middle
        void DrawCap()
        {
            if (cap == null) { cap = new Cap(); }
            bool first = !cap.Visible;
            if (first) { cap.Show(); }
            int w = frame.Width, h = shape.Height - CapTop, edge = Native.IsZoomed(target) ? 0 : 1;
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    Patch(g, new Rectangle(edge, 0, w - edge * 2, h), leftBack, true, true);
                    int side2 = Pad * 2 + Wide;
                    bool dark = leftBack.GetBrightness() < 0.5f;
                    using (var f = new Font("Segoe UI Semibold", S(13), GraphicsUnit.Pixel))
                    using (var b = new SolidBrush(Color.FromArgb(active ? 230 : 130, dark ? Color.White : Color.Black)))
                    using (var fmt = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
                    {
                        g.DrawString(Apps.TitleOf(target), f, b, new RectangleF(side2, -CapTop / 2f, Math.Max(1, w - side2 * 2), h), fmt);
                    }
                }
                Layered.Apply(cap, bmp, new Point(frame.X, frame.Y + CapTop));
            }
            if (first) { Order(); }
        }

        // ---- the pointer
        // it came to the buttons: is the title bar still what it was? (an app can change it without telling anyone)
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (!dragging && pressed < 0) { Again(target, 0); } }

        int ButtonAt(int x, int y)
        {
            for (int slot = 0; slot < 3; slot++)
            {
                double l = at + slot * Pitch - (Pitch - D) / 2;
                if (x >= l && x < l + Pitch && Math.Abs(y - shape.Height / 2f) <= D / 2 + S(5)) { return RedFirst ? slot : 2 - slot; }
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (shape == null) { return; }
            if (pressed >= 0 && !dragging && Math.Abs(e.X - downX) > S(7)) { dragging = true; glide.Stop(); }
            if (dragging)
            {
                at = Math.Max(S(4), Math.Min(frame.Width - Wide - S(4), e.X - grab));
                Render();
                return;
            }
            int now = ButtonAt(e.X, e.Y);
            if (now != hot || !over) { hot = now; over = now >= 0; Render(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!dragging && (over || hot >= 0)) { over = false; hot = -1; Render(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || shape == null) { return; }
            pressed = hot = ButtonAt(e.X, e.Y);
            downX = e.X;
            grab = (int)(e.X - at);
            Render();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (shape == null) { return; }
            if (e.Button == MouseButtons.Right) { if (ButtonAt(e.X, e.Y) == 2) { Layouts(); } return; }
            int was = pressed;
            pressed = -1;
            if (dragging)
            {
                dragging = false;
                over = false;
                Swipe(at + Wide / 2.0 < frame.Width / 2.0 ? "left" : "right");
                return;
            }
            Render();
            if (was >= 0 && ButtonAt(e.X, e.Y) == was) { Press(was); }
        }

        void Swipe(string to)
        {
            var a = new Dictionary<string, string>(apps, StringComparer.OrdinalIgnoreCase);
            a[exe] = to;
            apps = a;
            Colors();
            foreach (var b in bars.Values.Where(x => x.exe.Equals(exe, StringComparison.OrdinalIgnoreCase)).ToList()) { b.Settle(); }
            Save(exe, to);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }                // a click here does not take the keyboard from the app
            if (m.Msg == 0x20E && shape != null)                                    // two fingers sideways
            {
                wheel += (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                if (Math.Abs(wheel) >= 120) { string to = wheel > 0 ? "right" : "left"; wheel = 0; if (to != Side) { Swipe(to); } }
                m.Result = new IntPtr(1);
                return;
            }
            base.WndProc(ref m);
        }

        void Press(int button)
        {
            int style = Native.GetWindowLong(target, -16);
            if (button == 0) { Native.PostMessage(target, 0x112, new IntPtr(0xF060), IntPtr.Zero); }
            else if (button == 1 && (style & 0x20000) != 0) { if (!Genie.Minimize(target)) { Native.PostMessage(target, 0x112, new IntPtr(0xF020), IntPtr.Zero); } }
            else if (button == 2 && (style & 0x10000) != 0) { Native.PostMessage(target, 0x112, new IntPtr(Native.IsZoomed(target) ? 0xF120 : 0xF030), IntPtr.Zero); }
        }

        // right-click on green: Windows' own snap layouts for this window
        void Layouts()
        {
            WinKey.Front(target);
            Apps.Keys(0x5B, 0x5A);
        }
    }

    class Cap : Form
    {
        public Cap()
        {
            Text = "JanOS Window Title";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
        }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000; return cp; } }   // clicks go through it to the app's title bar
        protected override bool ShowWithoutActivation { get { return true; } }
    }
}

// Minimizing a window: JanOS shows it pouring into its icon in the Dock like a genie into its lamp, and out again when
// the icon is clicked. First the side near the Dock stretches down to the icon and bends the window into a funnel, then
// the rest slides through it. The picture is a photo of the window (Smoke, below); a window that is minimized by its app
// or by the keyboard is gone before a photo can be taken, so Windows' compositor (DWM) draws its last picture in strips.
// Each frame waits for the screen. Hold Shift for slow motion. It runs on a thread of its own, on a click-through window. Off when animations are off,
// and when Windows animates minimizing itself (then both would show). minimize=scale: the window only shrinks.
class Genie : Form
{
    [StructLayout(LayoutKind.Sequential)]
    public struct THUMB
    {
        public int Flags;
        public Native.RECT Dest, Source;
        public byte Opacity;
        public int Visible, ClientOnly;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PLACEMENT
    {
        public int Length, Flags, ShowCmd;
        public Native.POINT Min, Max;
        public Native.RECT Normal;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ANIMATIONINFO { public int Size, MinAnimate; }
    [DllImport("dwmapi.dll")] public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] public static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] public static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref THUMB props);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out Native.SIZE size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out Native.RECT value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref PLACEMENT p);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref ANIMATIONINFO info, uint ini);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, int key, byte alpha, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);

    const int Duration = 620;
    static Genie current;
    readonly Native.WinEventProc proc;
    readonly IntPtr hook;
    readonly Control ui;
    readonly Func<string, Rectangle> target;
    readonly List<IntPtr> thumbs = new List<IntPtr>();
    readonly Smoke smoke = new Smoke();
    Rectangle from, to;
    Size source;
    int sent;                // when JanOS minimized a window itself, and which: its event is not a second animation
    IntPtr sentTo;
    int busyUntil;
    public static int StripCount;        // for tests: how many strips (0: 30, which old graphics chips draw at full speed)

    public static void Start(Control ui, Func<string, Rectangle> target)
    {
        var t = new Thread(() =>
        {
            try { current = new Genie(ui, target); Application.Run(); }
            catch (Exception ex) { Log.Write("minimize animation: " + ex.Message); }
            var c = current;
            current = null;
            if (c != null) { Native.UnhookWinEvent(c.hook); c.smoke.Close(true); c.smoke.Dispose(); c.Dispose(); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Name = "Minimize animation";
        t.Start();
    }

    Genie(Control ui, Func<string, Rectangle> target)
    {
        this.ui = ui;
        this.target = target;
        Text = "JanOS Minimize";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = SystemInformation.VirtualScreen;
        SetLayeredWindowAttributes(Handle, 0, 255, 2);
        proc = OnMinimize;
        hook = Native.SetWinEventHook(0x16, 0x16, IntPtr.Zero, proc, 0, 0, 0);    // EVENT_SYSTEM_MINIMIZESTART
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8 | 0x00200000; return cp; } }   // click-through, tool window, no activation, topmost, and no picture of its own: only the strips are drawn
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override bool ShowWithoutActivation { get { return true; } }

    static bool WindowsAnimates()
    {
        var a = new ANIMATIONINFO { Size = 8 };
        return SystemParametersInfo(0x48, 8, ref a, 0) && a.MinAnimate != 0;
    }

    static bool Plays { get { return current != null && !Motion.Reduced && !WindowsAnimates(); } }

    // minimizes a window with its last picture already in place, so nothing blinks; false: the caller does it
    public static bool Minimize(IntPtr hwnd)
    {
        var g = current;
        if (g == null || !Plays || Native.IsIconic(hwnd)) { return false; }
        try { g.BeginInvoke(new Action(() => g.Go(hwnd, true, null))); return true; } catch (Exception) { return false; }
    }

    // brings a minimized window back out of the Dock, then calls done; false: the caller does it
    public static bool Restore(IntPtr hwnd, Action<IntPtr> done)
    {
        var g = current;
        if (g == null || !Plays || !Native.IsIconic(hwnd)) { return false; }
        try { g.BeginInvoke(new Action(() => g.Go(hwnd, false, done))); return true; } catch (Exception) { return false; }
    }

    void OnMinimize(IntPtr h, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (obj != 0 || child != 0 || hwnd == IntPtr.Zero || !Plays) { return; }
        if (hwnd == sentTo && Environment.TickCount - sent < 4000) { sentTo = IntPtr.Zero; return; }
        // several at once (Show Desktop), or one that waited for the animation before it: too late to show
        if (Environment.TickCount - busyUntil < 60 || Environment.TickCount - (int)time > 250) { return; }
        Go(hwnd, false, null, true);
    }

    // where the window is, or was when it was minimized
    static Rectangle PlaceOf(IntPtr hwnd)
    {
        if (!Native.IsIconic(hwnd))
        {
            Native.RECT r;
            if (DwmGetWindowAttribute(hwnd, 9, out r, 16) == 0) { return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom); }
        }
        var p = new PLACEMENT { Length = Marshal.SizeOf(typeof(PLACEMENT)) };
        if (!GetWindowPlacement(hwnd, ref p)) { return Rectangle.Empty; }
        var normal = Rectangle.FromLTRB(p.Normal.Left, p.Normal.Top, p.Normal.Right, p.Normal.Bottom);
        var screen = Screen.FromRectangle(normal);
        // the screen's work area when it was maximized, else its own place (given in work-area coordinates)
        if ((p.Flags & 2) != 0) { return screen.WorkingArea; }
        normal.Offset(screen.WorkingArea.X - screen.Bounds.X, screen.WorkingArea.Y - screen.Bounds.Y);
        // a window has see-through edges for resizing at its left, right and bottom
        int k = SystemInformation.FrameBorderSize.Width + SystemInformation.Border3DSize.Width + 1;
        return Rectangle.FromLTRB(normal.Left + k, normal.Top, normal.Right - k, normal.Bottom - k);
    }

    void Go(IntPtr hwnd, bool minimize, Action<IntPtr> done, bool gone = false)
    {
        bool back = !minimize && !gone, played = false;
        try
        {
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            string key = null;
            Rectangle into = Rectangle.Empty;
            bool tool = (Native.GetWindowLong(hwnd, -20) & 0x80) != 0;             // tool windows have no Dock icon
            if (!tool) { ui.Invoke(new Action(() => { key = Apps.KeyOf(hwnd); if (key != null || pid != Apps.Self) { into = target(key); } })); }
            var was = PlaceOf(hwnd);
            if (!into.IsEmpty && was.Width >= 40 && was.Height >= 40) { Play(hwnd, was, into, back, minimize); played = true; }
        }
        catch (Exception ex) { Log.Write("minimize animation: " + ex.Message); }
        if (!played && minimize) { sentTo = hwnd; sent = Environment.TickCount; ShowWindowAsync(hwnd, 6); }
        if (back)
        {
            ShowWindowAsync(hwnd, 9);
            // the animation's last picture stays until the window itself is there
            for (int i = 0; i < 30 && Native.IsIconic(hwnd); i++) { Thread.Sleep(8); }
            if (played) { for (int i = 0; i < 8; i++) { DwmFlush(); } }
            if (done != null) { try { ui.BeginInvoke(done, hwnd); } catch (Exception) { } }
        }
        Clear();
        busyUntil = Environment.TickCount;
        WindowButtons.LookAtAll();
    }

    void Play(IntPtr hwnd, Rectangle was, Rectangle into, bool back, bool minimize)
    {
        Bounds = Rectangle.Inflate(Rectangle.Union(was, into), 4, 4);
        from = new Rectangle(was.X - Left, was.Y - Top, was.Width, was.Height);
        to = new Rectangle(into.X - Left, into.Y - Top, into.Width, into.Height);
        // which side the Dock is on: the screen's edge nearest to the icon
        var screen = Screen.FromRectangle(into).Bounds;
        int low = screen.Bottom - into.Bottom, l = into.Left - screen.Left, r = screen.Right - into.Right;
        int edge = low <= l && low <= r ? 0 : (l < r ? 1 : 2);
        bool scaleOnly = Prefs.Get("minimize", "genie") == "scale";
        if (!scaleOnly && StripCount == 0)
        {
            var photo = back ? Smoke.Kept(hwnd, !Maximized(hwnd)) : (minimize && Clear(hwnd, was) ? Smoke.Take(was, !Native.IsZoomed(hwnd)) : null);
            if (photo != null)
            {
                if (back && Math.Abs(photo.W[0] - from.Width) < 30 && Math.Abs(photo.H[0] - from.Height) < 30) { from = new Rectangle(from.X + (from.Width - photo.W[0]) / 2, from.Y, photo.W[0], photo.H[0]); }
                smoke.Open(Bounds);
                Run(back, minimize ? hwnd : IntPtr.Zero, t => Bend(photo, t, edge), "photo", photo.W[0], photo.H[0]);
                if (minimize) { Smoke.Keep(hwnd, photo); }
                return;
            }
        }
        // shown and painted before it gets the pictures: the frames below leave this thread no time to answer Windows
        if (!Visible) { Show(); }
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);      // above every window, or the open ones hide it
        int strips = scaleOnly ? 1 : StripCount > 0 ? StripCount : 30;
        for (int i = 0; i < strips; i++)
        {
            IntPtr t;
            if (DwmRegisterThumbnail(Handle, hwnd, out t) != 0) { if (i == 0) { throw new InvalidOperationException("no picture of the window"); } break; }
            thumbs.Add(t);
        }
        Native.SIZE size;
        if (DwmQueryThumbnailSourceSize(thumbs[0], out size) != 0 || size.cx <= 0 || size.cy <= 0) { throw new InvalidOperationException("the window's picture is empty"); }
        source = new Size(size.cx, size.cy);
        // a minimized window's own place is known only with its see-through edges: its picture has the exact size
        if (back && Math.Abs(source.Width - from.Width) < 30 && Math.Abs(source.Height - from.Height) < 30) { from = new Rectangle(from.X + (from.Width - source.Width) / 2, from.Y, source.Width, source.Height); }
        Run(back, minimize ? hwnd : IntPtr.Zero, t => Frame(t, edge, scaleOnly), thumbs.Count + " strips", source.Width, source.Height);
    }

    // is the whole window to be seen (its own part of the screen is its photo)?
    static bool Clear(IntPtr hwnd, Rectangle r)
    {
        if (Native.GetForegroundWindow() == hwnd) { return true; }
        foreach (var p in new[] { new Point(r.X + 12, r.Y + r.Height / 2), new Point(r.Right - 12, r.Y + r.Height / 2), new Point(r.X + r.Width / 2, r.Bottom - 12), new Point(r.X + r.Width / 2, r.Y + r.Height / 2), new Point(r.X + 12, r.Bottom - 12), new Point(r.Right - 12, r.Bottom - 12) })
        {
            if (GetAncestor(WindowFromPoint(new Native.POINT { X = p.X, Y = p.Y }), 2) != hwnd) { return false; }
        }
        return true;
    }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint kind);

    static bool Maximized(IntPtr hwnd)
    {
        var p = new PLACEMENT { Length = Marshal.SizeOf(typeof(PLACEMENT)) };
        return GetWindowPlacement(hwnd, ref p) && (p.Flags & 2) != 0;
    }

    // draws the way from one end to the other; leaving: the window to minimize once its picture is in its place
    void Run(bool back, IntPtr leaving, Action<double> draw, string how, int width, int height)
    {
        draw(back ? 1 : 0);
        DwmFlush();
        if (leaving != IntPtr.Zero)
        {
            DwmFlush();
            sentTo = leaving;
            sent = Environment.TickCount;
            ShowWindowAsync(leaving, 6);
        }
        double length = Duration * ((GetAsyncKeyState(0x10) & 0x8000) != 0 ? 6 : 1);
        var clock = Stopwatch.StartNew();
        int frames = 0;
        double worst = 0, last = 0;
        while (true)
        {
            double now = clock.Elapsed.TotalMilliseconds, t = Math.Min(1, now / length);
            if (frames > 0) { worst = Math.Max(worst, now - last); }
            last = now;
            draw(back ? 1 - t : t);
            frames++;
            if (t >= 1) { break; }
            if (DwmFlush() != 0) { Thread.Sleep(15); }
        }
        if (Program.GenieTest) { Log.Write(string.Format(CultureInfo.InvariantCulture, "genie: {0}, {1} frames in {2:0} ms, slowest {3:0.0} ms, picture {4}x{5} for {6}x{7}, icon at {8},{9}", how, frames, last, worst, width, height, from.Width, from.Height, Left + to.X + to.Width / 2, Top + to.Y + to.Height / 2)); }
    }

    static double Smooth(double t) { t = Motion.Clamp(t); return t * t * (3 - 2 * t); }

    // the funnel at one moment. Along: the way to the Dock (down, left or right); across: the window's width seen from there
    struct Way
    {
        public double Tail, Head, Far, Mouth, Bend, A0, A1, B0, B1;
        public void Sides(double m, out double a, out double b)
        {
            double s = Smooth((m - Far) / (Mouth - Far)) * Bend;
            a = A0 + (B0 - A0) * s;
            b = A1 + (B1 - A1) * s;
        }
    }

    Way WayAt(double t, int edge)
    {
        double near, end0, end1;
        var y = new Way();
        if (edge == 0) { y.Far = from.Top; near = from.Bottom; end0 = to.Top; end1 = to.Bottom; y.A0 = from.Left; y.A1 = from.Right; y.B0 = to.Left; y.B1 = to.Right; }
        else if (edge == 2) { y.Far = from.Left; near = from.Right; end0 = to.Left; end1 = to.Right; y.A0 = from.Top; y.A1 = from.Bottom; y.B0 = to.Top; y.B1 = to.Bottom; }
        else { y.Far = -from.Right; near = -from.Left; end0 = -to.Right; end1 = -to.Left; y.A0 = from.Top; y.A1 = from.Bottom; y.B0 = to.Top; y.B1 = to.Bottom; }
        y.Bend = Smooth(t / 0.42);                                         // first: the near side reaches the icon, the sides curve
        double slide = Motion.Clamp((t - 0.24) / 0.76);
        slide = slide * slide * (3 - 2 * slide) * 0.55 + slide * slide * slide * 0.45;      // then the rest falls in, faster and faster
        y.Head = near + (end1 - near) * y.Bend;
        y.Tail = y.Far + (end0 - y.Far) * slide;
        y.Mouth = Math.Max(y.Far + 1, end0 + (end1 - end0) * 0.15);
        return y;
    }

    void Bend(Smoke.Photo photo, double t, int edge)
    {
        Way way = WayAt(t, edge);
        double shift = edge == 1 ? -Width : 0;             // a Dock at the left: the way runs from right to left
        smoke.Draw(photo, edge == 0, edge == 1, delegate(double m, out double a, out double b, out double part)
        {
            m += shift;
            way.Sides(m, out a, out b);
            part = way.Head - way.Tail < 0.01 ? -1 : (m - way.Tail) / (way.Head - way.Tail);
        }, (byte)(t < 0.92 ? 255 : 255 * (1 - (t - 0.92) / 0.08)));
    }

    // t: 0 the window in its place, 1 in the icon
    void Frame(double t, int edge, bool scaleOnly)
    {
        double alpha = t < 0.9 ? 1 : 1 - (t - 0.9) / 0.1;
        if (scaleOnly)
        {
            double p = Smooth(t);
            Strip(0, 0, 1, Rectangle.FromLTRB((int)Motion.Lerp(from.Left, to.Left, p), (int)Motion.Lerp(from.Top, to.Top, p), (int)Motion.Lerp(from.Right, to.Right, p), (int)Motion.Lerp(from.Bottom, to.Bottom, p)), true, 1 - p * p);
            return;
        }
        Way way = WayAt(t, edge);
        int n = thumbs.Count;
        for (int i = 0; i < n; i++)
        {
            double u0 = i / (double)n, u1 = (i + 1) / (double)n;
            double m0 = way.Tail + (way.Head - way.Tail) * u0, m1 = way.Tail + (way.Head - way.Tail) * u1, c0, c1;
            way.Sides((m0 + m1) / 2, out c0, out c1);
            Rectangle d;
            if (edge == 0) { d = Rectangle.FromLTRB((int)Math.Round(c0), (int)Math.Round(m0), (int)Math.Round(c1), (int)Math.Round(m1) + (i < n - 1 ? 1 : 0)); }
            else if (edge == 2) { d = Rectangle.FromLTRB((int)Math.Round(m0), (int)Math.Round(c0), (int)Math.Round(m1) + (i < n - 1 ? 1 : 0), (int)Math.Round(c1)); }
            else { d = Rectangle.FromLTRB((int)Math.Round(-m1) - (i < n - 1 ? 1 : 0), (int)Math.Round(c0), (int)Math.Round(-m0), (int)Math.Round(c1)); }
            if (edge == 1) { Strip(i, 1 - u1, 1 - u0, d, false, alpha); } else { Strip(i, u0, u1, d, edge == 0, alpha); }
        }
    }

    void Strip(int i, double u0, double u1, Rectangle dest, bool rows, double alpha)
    {
        // Windows keeps a picture's proportions, so a strip that only gets narrower would leave a gap: each strip shows
        // as many of the window's rows (or columns) around its own as fill it at its scale
        Native.RECT src;
        double mid = (u0 + u1) / 2;
        if (rows)
        {
            double need = Math.Min(source.Height, Math.Max(1, dest.Height) * (double)source.Width / Math.Max(1, dest.Width));
            double at = Math.Max(0, Math.Min(source.Height - need, source.Height * mid - need / 2));
            src = new Native.RECT { Left = 0, Top = (int)Math.Floor(at), Right = source.Width, Bottom = Math.Min(source.Height, (int)Math.Ceiling(at + need) + 1) };
        }
        else
        {
            double need = Math.Min(source.Width, Math.Max(1, dest.Width) * (double)source.Height / Math.Max(1, dest.Height));
            double at = Math.Max(0, Math.Min(source.Width - need, source.Width * mid - need / 2));
            src = new Native.RECT { Left = (int)Math.Floor(at), Top = 0, Right = Math.Min(source.Width, (int)Math.Ceiling(at + need) + 1), Bottom = source.Height };
        }
        var props = new THUMB
        {
            Flags = 1 | 2 | 4 | 8,
            Dest = new Native.RECT { Left = dest.Left, Top = dest.Top, Right = Math.Max(dest.Left + 1, dest.Right), Bottom = Math.Max(dest.Top + 1, dest.Bottom) },
            Source = src,
            Opacity = (byte)(255 * Motion.Clamp(alpha)),
            Visible = 1
        };
        DwmUpdateThumbnailProperties(thumbs[i], ref props);
    }

    void Clear()
    {
        foreach (var t in thumbs) { DwmUnregisterThumbnail(t); }
        thumbs.Clear();
        smoke.Close(true);
        if (Visible) { Hide(); }
    }
}

// The minimize animation's picture: one photo of the window, bent row by row into the curve, with soft edges. Smaller
// copies of the photo are used as it gets narrower, so nothing shimmers. The last photos are kept packed (JPEG, at
// most 8), so a window comes back out of the Dock the same way; one without a photo uses Windows' live strips.
class Smoke : Form
{
    [StructLayout(LayoutKind.Sequential)] struct INFO { public Native.BITMAPINFOHEADER Head; public int Colors; }
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref INFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);

    public class Photo { public int[][] Levels = new int[4][]; public int[] W = new int[4], H = new int[4]; }
    static readonly Dictionary<IntPtr, byte[]> packed = new Dictionary<IntPtr, byte[]>();
    static readonly List<IntPtr> order = new List<IntPtr>();

    IntPtr dc, dib, old, bits;
    int w, h;
    double[] c0, inverse;
    int[] line;

    public Smoke()
    {
        Text = "JanOS Minimize";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
    }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8; return cp; } }
    protected override bool ShowWithoutActivation { get { return true; } }

    // ---- photos
    // of the screen where the window is; round: its corners are see-through
    public static Photo Take(Rectangle r, bool round)
    {
        using (var b = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(b)) { g.CopyFromScreen(r.Location, Point.Empty, r.Size); }
            return FromBitmap(b, round);
        }
    }

    static Photo FromBitmap(Bitmap b, bool round)
    {
        var p = new Photo();
        int bw = b.Width, bh = b.Height;
        var d = b.LockBits(new Rectangle(0, 0, bw, bh), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var a = new int[bw * bh];
        for (int y = 0; y < bh; y++) { Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), a, y * bw, bw); }
        b.UnlockBits(d);
        System.Threading.Tasks.Parallel.For(0, bh, y => { int i = y * bw, e = i + bw; for (; i < e; i++) { a[i] |= unchecked((int)0xFF000000); } });
        if (round)
        {
            int k = Math.Min(10, Math.Min(bw, bh) / 2);
            for (int y = 0; y < k; y++)
            {
                for (int x = 0; x < k; x++)
                {
                    double away = Math.Sqrt((k - x - 0.5) * (k - x - 0.5) + (k - y - 0.5) * (k - y - 0.5)) - k;
                    double f = Motion.Clamp(0.5 - away);
                    if (f >= 1) { continue; }
                    foreach (int i in new[] { y * bw + x, y * bw + bw - 1 - x, (bh - 1 - y) * bw + x, (bh - 1 - y) * bw + bw - 1 - x }) { a[i] = Times(a[i], (int)(f * 256)); }
                }
            }
        }
        p.Levels[0] = a; p.W[0] = bw; p.H[0] = bh;
        for (int l = 1; l < 4; l++)
        {
            int pw = p.W[l - 1], cw = Math.Max(1, pw / 2), ch = Math.Max(1, p.H[l - 1] / 2), ph = p.H[l - 1];
            int[] from = p.Levels[l - 1], to = new int[cw * ch];
            System.Threading.Tasks.Parallel.For(0, ch, y =>
            {
                int r0 = Math.Min(ph - 1, y * 2) * pw, r1 = Math.Min(ph - 1, y * 2 + 1) * pw;
                for (int x = 0; x < cw; x++)
                {
                    int x0 = Math.Min(pw - 1, x * 2), x1 = Math.Min(pw - 1, x * 2 + 1);
                    // the mean of four colors: a quarter of each, two bits lost
                    uint m = (((uint)from[r0 + x0] >> 2) & 0x3F3F3F3F) + (((uint)from[r0 + x1] >> 2) & 0x3F3F3F3F) + (((uint)from[r1 + x0] >> 2) & 0x3F3F3F3F) + (((uint)from[r1 + x1] >> 2) & 0x3F3F3F3F);
                    to[y * cw + x] = unchecked((int)(m + 0x03030303));
                }
            });
            p.Levels[l] = to; p.W[l] = cw; p.H[l] = ch;
        }
        return p;
    }

    // a color with its alpha times f / 256
    static int Times(int c, int f)
    {
        uint u = unchecked((uint)c);
        uint rb = (((u & 0x00FF00FF) * (uint)f) >> 8) & 0x00FF00FF, ag = (((u >> 8) & 0x00FF00FF) * (uint)f) & 0xFF00FF00;
        return unchecked((int)(rb | ag));
    }

    public static void Keep(IntPtr window, Photo p)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                byte[] data;
                using (var b = new Bitmap(p.W[0], p.H[0], PixelFormat.Format32bppRgb))
                {
                    var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                    for (int y = 0; y < b.Height; y++) { Marshal.Copy(p.Levels[0], y * b.Width, new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), b.Width); }
                    b.UnlockBits(d);
                    using (var m = new MemoryStream())
                    using (var q = new EncoderParameters(1))
                    {
                        q.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                        b.Save(m, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), q);
                        data = m.ToArray();
                    }
                }
                lock (packed)
                {
                    order.Remove(window);
                    order.Add(window);
                    packed[window] = data;
                    while (order.Count > 8) { packed.Remove(order[0]); order.RemoveAt(0); }
                }
            }
            catch (Exception ex) { Log.Write("minimize photo: " + ex.Message); }
        });
    }

    public static Photo Kept(IntPtr window, bool round)
    {
        byte[] data;
        lock (packed) { if (!packed.TryGetValue(window, out data)) { return null; } packed.Remove(window); order.Remove(window); }
        using (var m = new MemoryStream(data)) using (var b = new Bitmap(m)) { return FromBitmap(b, round); }
    }

    // ---- drawing
    public void Open(Rectangle place)
    {
        Close(false);
        w = place.Width;
        h = place.Height;
        var i = new INFO();
        i.Head.biSize = 40; i.Head.biWidth = w; i.Head.biHeight = -h; i.Head.biPlanes = 1; i.Head.biBitCount = 32;
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        dc = Native.CreateCompatibleDC(screen);
        dib = CreateDIBSection(dc, ref i, 0, out bits, IntPtr.Zero, 0);
        Native.ReleaseDC(IntPtr.Zero, screen);
        if (dib == IntPtr.Zero) { throw new OutOfMemoryException("no room for the animation"); }
        old = Native.SelectObject(dc, dib);
        Location = place.Location;
        c0 = new double[Math.Max(w, h)]; inverse = new double[Math.Max(w, h)]; line = new int[Math.Max(w, h)];
    }

    // rows: the Dock is at the bottom (a row of the picture stays a row), else columns; curve(m) gives, for a place on the
    // way to the Dock, both sides and which part of the window is there (0-1, below 0: nothing)
    public delegate void Curve(double m, out double a, out double b, out double part);

    public void Draw(Photo p, bool rows, bool mirrored, Curve curve, byte alpha)
    {
        if (rows)
        {
            System.Threading.Tasks.Parallel.For(0, h, () => new int[w], (y, state, row) =>
            {
                double a, b, u;
                curve(y + 0.5, out a, out b, out u);
                Array.Clear(row, 0, w);
                if (u >= 0 && u < 1 && b - a > 0.5)
                {
                    int l = 0;
                    while (l < 3 && (b - a) * 1.4 < p.W[l]) { l++; }
                    int pw = p.W[l], from = Math.Min(p.H[l] - 1, (int)(u * p.H[l])) * pw;
                    int[] src = p.Levels[l];
                    int x0 = Math.Max(0, (int)Math.Floor(a)), x1 = Math.Min(w, (int)Math.Ceiling(b));
                    double k = pw / (b - a);
                    long step = (long)(k * 65536), at = (long)((x0 + 0.5 - a) * k * 65536);
                    for (int x = x0; x < x1; x++, at += step)
                    {
                        int sx = (int)(at >> 16);
                        row[x] = src[from + (sx < 0 ? 0 : (sx >= pw ? pw - 1 : sx))];
                    }
                    if (x0 < x1)
                    {
                        if (a > x0) { row[x0] = Times(row[x0], (int)((x0 + 1 - a) * 256)); }
                        if (b < x1) { row[x1 - 1] = Times(row[x1 - 1], (int)((b - x1 + 1) * 256)); }
                    }
                }
                Marshal.Copy(row, 0, new IntPtr(bits.ToInt64() + (long)y * w * 4), w);
                return row;
            }, row => { });
        }
        else
        {
            // columns: what each one shows is worked out once, then every row goes through them
            int l = 1;
            for (int x = 0; x < w; x++)
            {
                double a, b, u;
                curve(mirrored ? w - x - 0.5 : x + 0.5, out a, out b, out u);
                bool some = u >= 0 && u < 1 && b - a > 0.5;
                c0[x] = a;
                inverse[x] = some ? 1 / (b - a) : 0;
                line[x] = some ? (int)((mirrored ? 1 - u : u) * 65536) : -1;
            }
            int[] src0 = p.Levels[0], src1 = p.Levels[l];
            System.Threading.Tasks.Parallel.For(0, h, () => new int[w], (y, state, row) =>
            {
                for (int x = 0; x < w; x++)
                {
                    double v = line[x] < 0 ? -1 : (y + 0.5 - c0[x]) * inverse[x];
                    if (v < 0 || v >= 1) { row[x] = 0; continue; }
                    bool big = inverse[x] * p.H[0] < 1.5;
                    int pw = big ? p.W[0] : p.W[l], ph = big ? p.H[0] : p.H[l];
                    row[x] = (big ? src0 : src1)[(int)(v * ph) * pw + Math.Min(pw - 1, (int)(((long)line[x] * pw) >> 16))];
                }
                Marshal.Copy(row, 0, new IntPtr(bits.ToInt64() + (long)y * w * 4), w);
                return row;
            }, row => { });
        }
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        var size = new Native.SIZE { cx = w, cy = h };
        var src2 = new Native.POINT();
        var dst = new Native.POINT { X = Location.X, Y = Location.Y };
        var blend = new Native.BLENDFUNCTION { Alpha = alpha, Format = 1 };
        Native.UpdateLayeredWindow(Handle, screen, ref dst, ref size, dc, ref src2, 0, ref blend, 2);
        Native.ReleaseDC(IntPtr.Zero, screen);
        if (!Visible)
        {
            var place = Location;
            Show();
            SetWindowPos(Handle, new IntPtr(-1), place.X, place.Y, w, h, 0x10);        // above every window
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, dc, ref src2, 0, ref blend, 2);
        }
    }

    public void Close(bool hide)
    {
        if (hide && Visible) { Hide(); }
        if (dc != IntPtr.Zero) { Native.SelectObject(dc, old); Native.DeleteDC(dc); dc = IntPtr.Zero; }
        if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; }
        c0 = inverse = null;
        line = null;
    }
}

class SettingsWindow : Form
{
    static SettingsWindow current;
    public static void ClickAt(Point p)
    {
        if (current == null || current.IsDisposed) { return; }
        var e = new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0);
        current.OnMouseMove(e);
        current.OnMouseUp(e);
    }

    // a hidden preview's window is off the screen, where Windows never paints it: this paints it (pages start
    // reading their data when they are drawn)
    // for tests (-motion): pages change, the list scrolls and Search finds settings, while frames are drawn
    public static void TestMotion(int step)
    {
        if (current == null || current.IsDisposed) { return; }
        string[] pages = { "displays", "sound", "appearance", "battery", "about", "accessibility" };
        if (step % 3 == 0) { current.Go(pages[(step / 3) % pages.Length]); }
        else if (step % 3 == 1) { current.ScrollTo(current.pageGoal + current.S(400), current.sideGoal + current.S(200)); }
        else if (step == 5) { current.find.Set("bright"); }
        else if (step == 8) { var f = current.Found().FirstOrDefault(); if (f != null) { current.OpenFound(f); } }
    }

    public static void PaintHidden()
    {
        if (current == null || current.IsDisposed || !current.Visible) { return; }
        using (var img = new Bitmap(current.ClientSize.Width, current.ClientSize.Height)) { current.DrawToBitmap(img, new Rectangle(Point.Empty, img.Size)); }
    }

    public static bool Picture(string file)
    {
        if (current == null || current.IsDisposed || !current.Visible) { return false; }
        using (var img = new Bitmap(current.ClientSize.Width, current.ClientSize.Height))
        {
            current.DrawToBitmap(img, new Rectangle(Point.Empty, img.Size));
            img.Save(file, ImageFormat.Png);
        }
        return true;
    }
    public static Rectangle OpenBounds { get { return current != null && !current.IsDisposed && current.Visible ? current.Bounds : Rectangle.Empty; } }

    public static void Show(string page, float scale)
    {
        if (current == null || current.IsDisposed) { current = new SettingsWindow(scale); }
        current.Go(string.IsNullOrEmpty(page) ? "general" : page);
        if (!current.Visible) { current.Show(); }
        if (current.WindowState == FormWindowState.Minimized) { current.WindowState = FormWindowState.Normal; }
        if (Program.Hidden) { return; }
        current.Activate();
        Native.SetForegroundWindow(current.Handle);
    }

    protected override bool ShowWithoutActivation { get { return Program.Hidden; } }

    class Item
    {
        public string Title, Glyph, Target;   // Target: "page:<name>" or what Windows opens
        public Color Tile;
        public int Group;
    }

    static readonly Color Blue = Color.FromArgb(0, 122, 255), Gray = Color.FromArgb(142, 142, 147), Green = Color.FromArgb(52, 199, 89),
        Black = Color.FromArgb(36, 36, 40), Red = Color.FromArgb(255, 59, 48), Pink = Color.FromArgb(255, 45, 85), Indigo = Color.FromArgb(88, 86, 214),
        Teal = Color.FromArgb(48, 176, 199), Orange = Color.FromArgb(255, 149, 0);

    static readonly Item[] Items = {
        new Item { Title = "Wi-Fi", Glyph = "\uE701", Tile = Blue, Target = "page:wifi", Group = 0 },
        new Item { Title = "Bluetooth", Glyph = "\uE702", Tile = Blue, Target = "page:bluetooth", Group = 0 },
        new Item { Title = "Network", Glyph = "\uE774", Tile = Blue, Target = "page:network", Group = 0 },
        new Item { Title = "Battery", Glyph = "\uE83F", Tile = Green, Target = "page:battery", Group = 0 },
        new Item { Title = "General", Glyph = "\uE713", Tile = Gray, Target = "page:general", Group = 1 },
        new Item { Title = "Accessibility", Glyph = "\uE776", Tile = Blue, Target = "page:accessibility", Group = 1 },
        new Item { Title = "Appearance", Glyph = "\uE790", Tile = Black, Target = "page:appearance", Group = 1 },
        new Item { Title = "Desktop & Dock", Glyph = "\uE7F4", Tile = Black, Target = "page:dock", Group = 1 },
        new Item { Title = "Displays", Glyph = "\uE7F8", Tile = Blue, Target = "page:displays", Group = 1 },
        new Item { Title = "Menu Bar", Glyph = "\uE737", Tile = Gray, Target = "page:menubar", Group = 1 },
        new Item { Title = "Search or Ask", Glyph = "\uE721", Tile = Blue, Target = "page:search", Group = 1 },
        new Item { Title = "Wallpaper", Glyph = "\uE91B", Tile = Teal, Target = "page:wallpaper", Group = 1 },
        new Item { Title = "Notifications", Glyph = "\uEA8F", Tile = Red, Target = "page:notifications", Group = 2 },
        new Item { Title = "Sound", Glyph = "\uE767", Tile = Pink, Target = "page:sound", Group = 2 },
        new Item { Title = "Focus", Glyph = "\uE708", Tile = Indigo, Target = "page:focus", Group = 2 },
        new Item { Title = "Lock Screen", Glyph = "\uE72E", Tile = Black, Target = "page:lockscreen", Group = 3 },
        new Item { Title = "Privacy & Security", Glyph = "\uE72E", Tile = Blue, Target = "page:privacy", Group = 3 },
        new Item { Title = "JanOS Protect", Glyph = "\uEA18", Tile = Green, Target = "page:protect", Group = 3 },
        new Item { Title = "Users & Accounts", Glyph = "\uE77B", Tile = Gray, Target = "page:users", Group = 3 },
        new Item { Title = "Keyboard", Glyph = "\uE765", Tile = Gray, Target = "page:keyboard", Group = 4 },
        new Item { Title = "Mouse", Glyph = "\uE962", Tile = Gray, Target = "page:mouse", Group = 4 },
        new Item { Title = "Trackpad", Glyph = "\uEFA5", Tile = Gray, Target = "page:trackpad", Group = 4 },
        new Item { Title = "Right-Click Menus", Glyph = "\uE8FD", Tile = Black, Target = "page:menus", Group = 4 },
        new Item { Title = "Software Update", Glyph = "\uE895", Tile = Gray, Target = "page:update", Group = 5 },
    };

    // pages under General, with their titles
    static readonly string[][] SubPages = {
        new[] { "about", "About" }, new[] { "storage", "Storage" }, new[] { "datetime", "Date & Time" },
        new[] { "language", "Language & Region" }, new[] { "loginitems", "Login Items" }, new[] { "winupdate", "Windows Update" },
        new[] { "apps", "Apps" }, new[] { "elsewhere", "Windows Settings" } };

    static readonly string[][] AskPlaces = {
        new[] { "Bing", SearchBox.AskDefault }, new[] { "Google", "https://www.google.com/search?q={q}" },
        new[] { "DuckDuckGo", "https://duckduckgo.com/?q={q}" }, new[] { "ChatGPT", "https://chatgpt.com/?q={q}" },
        new[] { "Perplexity", "https://www.perplexity.ai/search?q={q}" }, new[] { "Copilot", "https://copilot.microsoft.com/?q={q}" } };

    static readonly string[][] Accents = {
        new[] { "default", "Multicolor" }, new[] { "blue", "Blue" }, new[] { "purple", "Purple" }, new[] { "pink", "Pink" }, new[] { "red", "Red" },
        new[] { "orange", "Orange" }, new[] { "yellow", "Yellow" }, new[] { "green", "Green" }, new[] { "graphite", "Graphite" } };
    static readonly Color[] AccentColors = {
        Color.Empty, Color.FromArgb(0, 122, 255), Color.FromArgb(175, 82, 222), Color.FromArgb(255, 45, 85), Color.FromArgb(255, 59, 48),
        Color.FromArgb(255, 149, 0), Color.FromArgb(255, 204, 0), Color.FromArgb(52, 199, 89), Color.FromArgb(142, 142, 147) };

    readonly float scale;
    readonly TextField find = new TextField();
    readonly Font font, bold, title, small, big, side, head;
    readonly List<KeyValuePair<Rectangle, Action>> clicks = new List<KeyValuePair<Rectangle, Action>>();
    readonly Stack<string> back = new Stack<string>();
    readonly Stack<string> ahead = new Stack<string>();
    string page = "general";
    int sideScroll, pageScroll, pageHeight, sideHeight, hover = -1;
    Point mouse = new Point(-1, -1);
    Rectangle glassTrack;
    bool dragGlass;
    int glass;
    string busy = "";            // a janos command that is running
    Dictionary<string, int> numbers;   // the red number on each page
    string updateText, updateSub, updateNewer;
    bool checking;

    int S(float v) { return (int)Math.Round(v * scale); }
    int SideW { get { return S(292); } }
    Rectangle Content { get { return new Rectangle(SideW + S(24), S(66), ClientSize.Width - SideW - S(48), ClientSize.Height - S(80)); } }

    Color Bg { get { return Theme.Dark ? Color.FromArgb(30, 30, 32) : Color.FromArgb(252, 252, 253); } }
    Color Card { get { return Theme.Dark ? Color.FromArgb(44, 44, 48) : Color.FromArgb(243, 243, 245); } }
    Color Ink { get { return Theme.Dark ? Color.FromArgb(240, 240, 242) : Color.FromArgb(28, 28, 30); } }
    Color Dim { get { return Theme.Dark ? Color.FromArgb(152, 152, 158) : Color.FromArgb(124, 124, 130); } }
    Color Sep { get { return Theme.Dark ? Color.FromArgb(62, 62, 68) : Color.FromArgb(226, 226, 230); } }

    SettingsWindow(float scale)
    {
        this.scale = scale;
        Text = "JanOS Settings";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        ShowInTaskbar = true;
        KeyPreview = true;
        font = new Font("Segoe UI", S(14.5f), GraphicsUnit.Pixel);
        side = new Font("Segoe UI", S(15), GraphicsUnit.Pixel);
        bold = new Font("Segoe UI Semibold", S(15), GraphicsUnit.Pixel);
        title = new Font("Segoe UI Semibold", S(18), GraphicsUnit.Pixel);
        head = new Font("Segoe UI Semibold", S(27), GraphicsUnit.Pixel);
        small = new Font("Segoe UI", S(13), GraphicsUnit.Pixel);
        big = new Font("Segoe UI", S(15), GraphicsUnit.Pixel);
        var area = Displays.Free(Displays.Here);
        Size = new Size(Math.Min(S(980), area.Width - S(40)), Math.Min(S(700), area.Height - S(40)));
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
        if (Program.Hidden) { Location = new Point(-32000, -32000); ShowInTaskbar = false; }
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        find.Changed += () => { sideScroll = 0; sideGoal = 0; Invalidate(); };
        // back from Windows' sign-in options: a finger may have been added there
        Activated += (s, e) => { object v; lock (cache) { cache.TryGetValue("lockreaders", out v); } var had = v as bool[]; if (had != null && !had[1]) { LockWindow.Forget(); Forget("lockreaders"); } };
        glass = Prefs.GetInt("glass", 45, 0, 100);
        Prefs.Changed += OnPrefs;
        numbers = Badges.All();
        Action count = () => Ui(CountNew);
        NoticeBoard.Changed += count;
        Badges.Changed += count;
        Activated += (s, e) => CountNew();
        FormClosed += (s, e) => { Prefs.Changed -= OnPrefs; NoticeBoard.Changed -= count; Badges.Changed -= count; refresh.Stop(); WinSettings.CloseHeld(); };
        // what changes by itself (networks, devices, battery, volume) is read again every 5 s while the window shows
        refresh.Tick += (s, e) =>
        {
            if (!Visible || WindowState == FormWindowState.Minimized || sliding != null || working != null) { return; }
            switch (page)
            {
                case "wifi": Forget("wifi"); break;
                case "bluetooth": Forget("bt", "bt-mine"); break;
                case "network": Forget("net"); break;
                case "privacy": Forget("priv-location", "priv-webcam", "priv-microphone"); break;
                case "battery": case "sound": case "displays": case "focus": case "datetime": Invalidate(); break;
            }
        };
        VisibleChanged += (s, e) => { if (Visible) { refresh.Start(); } else { refresh.Stop(); } };
    }

    // the red numbers. The page in front has none of its own: its notices are being looked at
    void CountNew()
    {
        if (ActiveForm == this) { NoticeBoard.MarkSeen(page); }
        numbers = Badges.All();
        Invalidate();
    }
    int New(string page) { int n; numbers.TryGetValue(page, out n); return n; }

    void OnPrefs() { if (!dragGlass) { glass = Prefs.GetInt("glass", 45, 0, 100); } Invalidate(); }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; cp.Style |= 0x00020000 | 0x00010000; return cp; }   // shadow; minimize and maximize boxes (taskbar)
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2;
        Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
        int dark = Theme.Dark ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
    }

    // the top strip moves the window
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x84 && m.Result.ToInt32() == 1)
        {
            var p = PointToClient(new Point((short)(m.LParam.ToInt32() & 0xFFFF), (short)((m.LParam.ToInt32() >> 16) & 0xFFFF)));
            if (p.Y < S(58) && !clicks.Any(c => c.Key.Contains(p))) { m.Result = new IntPtr(2); }
        }
    }

    public void Go(string to)
    {
        if (to == page) { return; }
        back.Push(page);
        ahead.Clear();
        page = to;
        Arrive(1);
        // a page shown again reads its data again
        lock (cache) { foreach (string k in cache.Keys.Where(k => k != "pics" && k != "gpu" && k != "serial").ToList()) { cache.Remove(k); } }
        Invalidate();
    }

    void Open(Item it)
    {
        if (it.Target.StartsWith("page:")) { Go(it.Target.Substring(5)); } else { Apps.Open(it.Target); }
    }

    // ---- input
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys code = keyData & Keys.KeyCode;
        if (code == Keys.Escape) { if (find.Text.Length > 0) { find.Set(""); } return true; }
        if (code == Keys.W && (keyData & Keys.Control) != 0) { Close(); return true; }
        if (code == Keys.Enter)
        {
            var first = ShownItems().FirstOrDefault();
            var found = Found().FirstOrDefault();
            if (first != null && find.Text.Length > 0) { Open(first); }
            else if (found != null) { OpenFound(found); }
            return true;
        }
        if (find.Key(keyData)) { Invalidate(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (find.Char(e.KeyChar)) { e.Handled = true; }
        base.OnKeyPress(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse = e.Location;
        if (dragGlass) { glass = GlassAt(e.X); Invalidate(); return; }
        if (sliding != null) { slideValue = SlideAt(sliding, e.X); SlideLive(false); Invalidate(); return; }
        int h = -1;
        for (int i = 0; i < clicks.Count; i++) { if (clicks[i].Key.Contains(e.Location)) { h = i; break; } }
        if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = new Point(-1, -1); if (hover != -1) { hover = -1; Invalidate(); } }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && glassTrack.Contains(e.Location)) { dragGlass = true; glass = GlassAt(e.X); Capture = true; Invalidate(); return; }
        if (e.Button != MouseButtons.Left) { return; }
        foreach (var s in slides)
        {
            if (Rectangle.Inflate(s.Track, S(10), S(8)).Contains(e.Location))
            {
                sliding = s;
                slideValue = SlideAt(s, e.X);
                Capture = true;
                SlideLive(true);
                Invalidate();
                return;
            }
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (sliding != null)
        {
            var s = sliding;
            SlideLive(true);
            sliding = null;
            Capture = false;
            try { if (s.Done != null) { s.Done(slideValue); } } catch (Exception ex) { Log.Write("settings slider: " + ex.Message); }
            Invalidate();
            return;
        }
        if (dragGlass)
        {
            dragGlass = false;
            Capture = false;
            Prefs.Set("glass", glass.ToString(CultureInfo.InvariantCulture));
            return;
        }
        if (e.Button != MouseButtons.Left) { return; }
        foreach (var c in clicks.ToList())
        {
            if (c.Key.Contains(e.Location))
            {
                try { c.Value(); } catch (Exception ex) { Log.Write("settings: " + ex.Message); }
                Invalidate();
                return;
            }
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int step = S(90) * Math.Sign(e.Delta);
        if (e.X < SideW + S(10)) { ScrollTo(pageGoal, sideGoal - step); }
        else { ScrollTo(pageGoal - step, sideGoal); }
    }

    int GlassAt(int x) { return Math.Max(0, Math.Min(100, (int)Math.Round((x - glassTrack.X) * 100.0 / Math.Max(1, glassTrack.Width)))); }

    void Hot(Rectangle r, Action a) { clicks.Add(new KeyValuePair<Rectangle, Action>(r, a)); }
    bool Over(Rectangle r) { return r.Contains(mouse) && !dragGlass && sliding == null; }

    IEnumerable<Item> ShownItems()
    {
        string q = find.Text.Trim();
        return q.Length == 0 ? Items : Items.Where(i => i.Title.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0);
    }

    // ---- drawing
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        clicks.Clear();
        slides.Clear();
        glassTrack = Rectangle.Empty;
        shimmer = false;
        var arriving = Motions["page"];
        if (arriving.Moving)
        {
            if (pageBmp == null || pageBmp.Size != ClientSize) { if (pageBmp != null) { pageBmp.Dispose(); } pageBmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb); }
            using (var pg = Graphics.FromImage(pageBmp))
            {
                pg.Clear(Bg);
                pg.SmoothingMode = SmoothingMode.AntiAlias;
                pg.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                DrawPage(pg);
            }
            double v = arriving.Value;
            var area = new Rectangle(SideW, S(58), ClientSize.Width - SideW, ClientSize.Height - S(58));
            int dx = (int)Math.Round((1 - v) * S(28) * pageDir);
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)Motion.Clamp(v) });
                g.DrawImage(pageBmp, new Rectangle(area.X + dx, area.Y, area.Width, area.Height), area.X, area.Y, area.Width, area.Height, GraphicsUnit.Pixel, ia);
            }
        }
        else { DrawPage(g); }
        DrawSidebar(g);
        DrawToolbar(g);
        using (var p = new Pen(Theme.Dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(50, 0, 0, 0))) { g.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1); }
    }

    void DrawSidebar(Graphics g)
    {
        var r = new Rectangle(S(10), S(10), SideW - S(10), ClientSize.Height - S(20));
        using (var path = Theme.Round(r, S(18)))
        using (var b = new LinearGradientBrush(r, Theme.Dark ? Color.FromArgb(46, 48, 56) : Color.FromArgb(234, 242, 251), Theme.Dark ? Color.FromArgb(38, 40, 46) : Color.FromArgb(226, 236, 248), LinearGradientMode.Vertical))
        using (var p = new Pen(Theme.Dark ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(28, 0, 0, 0)))
        {
            g.FillPath(b, path);
            g.DrawPath(p, path);
        }
        // close, minimize, zoom
        Color[] dots = { Color.FromArgb(255, 95, 87), Color.FromArgb(254, 188, 46), Color.FromArgb(40, 200, 64) };
        Action[] acts = { Close, () => Apps.Minimize(Handle), () => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized };
        string[] marks = { "\u00D7", "\u2212", "+" };
        var lights = new Rectangle(S(28), S(26), S(66), S(16));
        bool near = Rectangle.Inflate(lights, S(6), S(6)).Contains(mouse);
        for (int i = 0; i < 3; i++)
        {
            var d = new Rectangle(S(30) + i * S(22), S(28), S(14), S(14));
            using (var b = new SolidBrush(dots[i])) { g.FillEllipse(b, d); }
            if (near)
            {
                using (var f = new Font("Segoe UI Semibold", S(11), GraphicsUnit.Pixel))
                using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(marks[i], f, b, new RectangleF(d.X, d.Y - S(1), d.Width, d.Height), fmt);
                }
            }
            Hot(Rectangle.Inflate(d, S(3), S(3)), acts[i]);
        }
        // search
        var sr = new Rectangle(S(26), S(60), SideW - S(42), S(36));
        using (var path = Theme.Round(sr, S(18)))
        using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(18, 0, 0, 0))) { g.FillPath(b, path); }
        Program.DrawMagnifier(g, new Rectangle(sr.X + S(12), sr.Y + S(10), S(16), S(16)), Dim, scale);
        find.Draw(g, side, Ink, Dim, new RectangleF(sr.X + S(36), sr.Y, sr.Width - S(46), sr.Height), "Search", ContainsFocus && find.Text.Length > 0);
        // the rest scrolls
        var clip = new Rectangle(r.X, S(104), r.Width, r.Bottom - S(104) - S(8));
        var old = g.Clip;
        g.SetClip(clip);
        int y = S(112) - sideScroll;
        // the account
        string name = Environment.UserName;
        var av = new Rectangle(S(26), y, S(46), S(46));
        DrawAvatar(g, av);
        DrawText(g, name, bold, Ink, new Rectangle(av.Right + S(12), y + S(4), SideW - S(110), S(22)));
        DrawText(g, "Windows account", small, Dim, new Rectangle(av.Right + S(12), y + S(25), SideW - S(110), S(20)));
        var accountRow = new Rectangle(S(18), y - S(4), SideW - S(26), S(56));
        if (page == "users" && find.Text.Length == 0) { using (var path = Theme.Round(accountRow, S(9))) using (var b = new SolidBrush(Color.FromArgb(40, Theme.Accent))) { g.FillPath(b, path); } }
        if (clip.Contains(accountRow.Location)) { Hot(accountRow, () => Go("users")); }
        y += S(70);
        // where each row goes, then the highlight, which glides from the row chosen before
        int group = -1;
        var rows = new List<KeyValuePair<Item, Rectangle>>();
        int selY = int.MinValue;
        foreach (var it in ShownItems())
        {
            if (group >= 0 && it.Group != group) { y += S(14); }
            group = it.Group;
            var row = new Rectangle(S(20), y, SideW - S(30), S(36));
            rows.Add(new KeyValuePair<Item, Rectangle>(it, row));
            if ((it.Target == "page:" + page || (it.Target == "page:general" && SubPages.Any(p => p[0] == page))) && find.Text.Length == 0) { selY = row.Y + sideScroll; }
            y += S(38);
        }
        float hy = float.NaN;
        if (selY != int.MinValue)
        {
            hy = Motions.To("side", selY, 220) - sideScroll;
            using (var path = Theme.Round(new RectangleF(S(20), hy, SideW - S(30), S(36)), S(9))) using (var b = new SolidBrush(Theme.Accent)) { g.FillPath(b, path); }
        }
        foreach (var kv in rows)
        {
            var it = kv.Key;
            var row = kv.Value;
            bool sel = !float.IsNaN(hy) && Math.Abs(row.Y - hy) < row.Height / 2f;
            if (!sel && Over(row)) { using (var path = Theme.Round(row, S(9))) using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0))) { g.FillPath(b, path); } }
            Glyphs.Tile(g, new Rectangle(row.X + S(8), row.Y + S(5), S(26), S(26)), it.Tile, it.Glyph);
            int used = (int)Badges.Draw(g, it.Target.StartsWith("page:") ? New(it.Target.Substring(5)) : 0, S(20), w => new PointF(row.Right - S(10) - w, row.Y + S(8)));
            DrawText(g, it.Title, side, sel ? Color.White : Ink, new Rectangle(row.X + S(44), row.Y, row.Width - S(50) - (used > 0 ? used + S(10) : 0), row.Height));
            var target = it;
            if (row.Bottom > clip.Top && row.Top < clip.Bottom) { Hot(Rectangle.Intersect(row, clip), () => Open(target)); }
        }
        // settings inside the pages that match the search
        var found = Found().ToList();
        if (found.Count > 0)
        {
            y += S(10);
            DrawText(g, "In Pages", small, Dim, new Rectangle(S(28), y, SideW - S(50), S(22)));
            y += S(26);
            foreach (var f in found)
            {
                var row = new Rectangle(S(20), y, SideW - S(30), S(44));
                if (Over(row)) { using (var path = Theme.Round(row, S(9))) using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0))) { g.FillPath(b, path); } }
                var owner = Items.FirstOrDefault(i => i.Target == "page:" + f[1]);
                var sub = SubPages.FirstOrDefault(p => p[0] == f[1]);
                string where = owner != null ? owner.Title : (sub != null ? "General \u203A " + sub[1] : "");
                if (owner != null) { Glyphs.Tile(g, new Rectangle(row.X + S(8), row.Y + S(9), S(26), S(26)), owner.Tile, owner.Glyph); }
                else { Glyphs.Tile(g, new Rectangle(row.X + S(8), row.Y + S(9), S(26), S(26)), Gray, "\uE713"); }
                DrawText(g, f[0], side, Ink, new Rectangle(row.X + S(44), row.Y + S(3), row.Width - S(50), S(22)));
                DrawText(g, where, small, Dim, new Rectangle(row.X + S(44), row.Y + S(23), row.Width - S(50), S(18)));
                var target = f;
                if (row.Bottom > clip.Top && row.Top < clip.Bottom) { Hot(Rectangle.Intersect(row, clip), () => OpenFound(target)); }
                y += S(46);
            }
        }
        sideHeight = y + sideScroll - clip.Bottom + S(12);
        g.Clip = old;
    }

    void DrawToolbar(Graphics g)
    {
        int x = SideW + S(24);
        var pill = new Rectangle(x, S(14), S(84), S(38));
        using (var path = Theme.Round(pill, S(19)))
        using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(52, 52, 56) : Color.White))
        using (var p = new Pen(Theme.Dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(30, 0, 0, 0)))
        {
            g.FillPath(b, path);
            g.DrawPath(p, path);
        }
        var l = new Rectangle(pill.X, pill.Y, pill.Width / 2, pill.Height);
        var r = new Rectangle(pill.X + pill.Width / 2, pill.Y, pill.Width / 2, pill.Height);
        Glyphs.Chevron(g, new Rectangle(l.X + S(10), l.Y + S(10), l.Width - S(16), l.Height - S(20)), back.Count > 0 ? Ink : Color.FromArgb(90, Dim), scale, true);
        Glyphs.Chevron(g, new Rectangle(r.X + S(6), r.Y + S(10), r.Width - S(16), r.Height - S(20)), ahead.Count > 0 ? Ink : Color.FromArgb(90, Dim), scale, false);
        using (var p = new Pen(Sep)) { g.DrawLine(p, pill.X + pill.Width / 2, pill.Y + S(9), pill.X + pill.Width / 2, pill.Bottom - S(9)); }
        Hot(l, () => { if (back.Count > 0) { ahead.Push(page); page = back.Pop(); Arrive(-1); } });
        Hot(r, () => { if (ahead.Count > 0) { back.Push(page); page = ahead.Pop(); Arrive(1); } });
        if (page != "general") { DrawText(g, PageTitle(), title, Ink, new Rectangle(pill.Right + S(18), pill.Y, S(400), pill.Height)); }
        if (working != null)
        {
            int w = Math.Min(S(420), TextRenderer.MeasureText(working, small).Width + S(44));
            var pillW = new Rectangle(ClientSize.Width - S(24) - w, S(18), w, S(30));
            using (var path = Theme.Round(pillW, S(15))) using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 60 : 30, Theme.Accent))) { g.FillPath(b, path); }
            // a ring that turns while it works (redrawn by the timer below)
            float turn = (Environment.TickCount / 4) % 360;
            using (var p = new Pen(Theme.Accent, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawArc(p, pillW.X + S(12), pillW.Y + S(8), S(14), S(14), turn, 270); }
            DrawText(g, working, small, Ink, new Rectangle(pillW.X + S(34), pillW.Y, pillW.Width - S(42), pillW.Height));
            if (spin == null) { spin = new System.Windows.Forms.Timer { Interval = 60 }; spin.Tick += (s, e) => { if (working == null) { spin.Stop(); } Invalidate(new Rectangle(0, 0, ClientSize.Width, S(60))); }; }
            if (!spin.Enabled) { spin.Start(); }
        }
    }
    System.Windows.Forms.Timer spin;

    string PageTitle()
    {
        var it = Items.FirstOrDefault(i => i.Target == "page:" + page);
        if (it != null) { return it.Title; }
        var sub = SubPages.FirstOrDefault(p => p[0] == page);
        return sub != null ? sub[1] : "JanOS Settings";
    }

    void DrawPage(Graphics g)
    {
        var area = Content;
        var old = g.Clip;
        g.SetClip(new Rectangle(area.X - S(4), area.Y - S(4), area.Width + S(8), ClientSize.Height - area.Y));
        int y = area.Y - pageScroll;
        switch (page)
        {
            case "update": y = UpdatePage(g, area, y); break;
            case "appearance": y = AppearancePage(g, area, y); break;
            case "dock": y = DockPage(g, area, y); break;
            case "menubar": y = MenuBarPage(g, area, y); break;
            case "search": y = SearchPage(g, area, y); break;
            case "protect": y = ProtectPage(g, area, y); break;
            case "wifi": y = WifiPage(g, area, y); break;
            case "bluetooth": y = BluetoothPage(g, area, y); break;
            case "network": y = NetworkPage(g, area, y); break;
            case "battery": y = BatteryPage(g, area, y); break;
            case "accessibility": y = AccessibilityPage(g, area, y); break;
            case "displays": y = DisplaysPage(g, area, y); break;
            case "wallpaper": y = WallpaperPage(g, area, y); break;
            case "notifications": y = NotificationsPage(g, area, y); break;
            case "sound": y = SoundPage(g, area, y); break;
            case "focus": y = FocusPage(g, area, y); break;
            case "privacy": y = PrivacyPage(g, area, y); break;
            case "lockscreen": y = LockPage(g, area, y); break;
            case "users": y = UsersPage(g, area, y); break;
            case "keyboard": y = KeyboardPage(g, area, y); break;
            case "mouse": y = MousePage(g, area, y); break;
            case "trackpad": y = TrackpadPage(g, area, y); break;
            case "menus": y = MenusPage(g, area, y); break;
            case "about": y = AboutPage(g, area, y); break;
            case "storage": y = StoragePage(g, area, y); break;
            case "datetime": y = DateTimePage(g, area, y); break;
            case "language": y = LanguagePage(g, area, y); break;
            case "loginitems": y = LoginItemsPage(g, area, y); break;
            case "winupdate": y = WindowsUpdatePage(g, area, y); break;
            case "apps": y = AppsPage(g, area, y); break;
            case "elsewhere": y = ElsewherePage(g, area, y); break;
            default: y = GeneralPage(g, area, y); break;
        }
        pageHeight = y + pageScroll - area.Y + S(16);
        g.Clip = old;
    }

    // ---- the pages
    int GeneralPage(Graphics g, Rectangle a, int y)
    {
        y = Header(g, a, y, Gray, "\uE713", "General", "Manage this PC's setup: JanOS updates, storage, language, date and time, and more.");
        y = Group(g, a, y, new[] {
            Link(Gray, "\uE946", "About", null, () => Go("about")),
            Counted(Link(Gray, "\uE895", "Software Update", null, () => Go("update")), New("update")),
            Counted(Link(Blue, "\uE895", "Windows Update", null, () => Go("winupdate")), New("winupdate")),
            Counted(Link(Gray, "\uEDA2", "Storage", null, () => Go("storage")), New("storage")) });
        y = Group(g, a, y, new[] {
            Link(Blue, "\uE71D", "Apps", null, () => Go("apps")),
            Link(Blue, "\uEC92", "Date & Time", null, () => Go("datetime")),
            Link(Blue, "\uE774", "Language & Region", null, () => Go("language")),
            Link(Gray, "\uE7E8", "Login Items", null, () => Go("loginitems")) });
        y = Group(g, a, y, new[] {
            Link(Black, "\uE737", "Restart JanOS Desktop", null, Program.RestartSelf),
            Link(Orange, "\uE7E8", "Quit JanOS Desktop (back to the Windows taskbar)", null, Application.Exit) });
        y = Group(g, a, y, new[] {
            Tiled(Toggle("Open JanOS Settings instead of Windows Settings", "Windows+I, Windows Update and the other Windows Settings pages open here",
                WinSettings.On, on => Prefs.Set("settings_redirect", on ? "1" : "0")), Gray, "\uE713") });
        return Note(g, a, y, "When an app or Windows opens Windows Settings, JanOS shows the same page here. A Windows page JanOS has no page for yet comes with a button that opens it in Windows Settings.");
    }

    // ---- Windows Update: read through Windows' own update agent; installing asks for administrator rights
    bool wuInstalling;
    int WindowsUpdatePage(Graphics g, Rectangle a, int y)
    {
        y = Header(g, a, y, Blue, "\uE895", "Windows Update", "Security and quality updates for Windows itself, from Microsoft. JanOS asks Windows Update; it never skips or fakes them.");
        var st = Data("wu-state", () => WinUpdate.Read()) as WinUpdate.State;
        var found = Data("wu-found", () =>
        {
            var now = WinUpdate.Find();
            Badges.Windows = Math.Max(now.Count, WinUpdate.RestartNeeded ? 1 : 0);
            return now;
        }) as List<WinUpdate.Entry>;
        bool searching = !Loaded("wu-found");
        var card = new Rectangle(a.X, y, a.Width, S(84));
        Fill(g, card);
        bool restart = st != null && st.Restart;
        string t, sub;
        Color tile;
        if (wuInstalling) { t = "Installing updates\u2026"; sub = "Windows Update is working. A notice says when it is done."; tile = Blue; }
        else if (restart) { t = "Restart required"; sub = "Restart the PC to finish installing updates."; tile = Orange; }
        else if (searching) { t = "Checking for updates\u2026"; sub = "Asking Windows Update. This can take a minute."; tile = Gray; }
        else if (found == null) { t = "Could not check for updates"; sub = "Windows Update did not answer. Try again later."; tile = Orange; }
        else if (found.Count == 0) { t = "You're up to date"; sub = st != null && st.LastCheck > DateTime.MinValue ? "Last checked: " + st.LastCheck.ToString("g", CultureInfo.CurrentCulture) : "Windows has every update it offers"; tile = Green; }
        else { t = found.Count == 1 ? "1 update available" : found.Count + " updates available"; sub = "Download size up to " + ThisPC.Size(found.Sum(u => u.Size)); tile = Blue; }
        Glyphs.Tile(g, new Rectangle(card.X + S(18), card.Y + S(20), S(44), S(44)), tile, tile == Green ? "\uE73E" : (restart ? "\uE777" : "\uE895"));
        DrawText(g, t, big, Ink, new Rectangle(card.X + S(76), card.Y + S(18), card.Width - S(300), S(26)));
        DrawText(g, sub, small, Dim, new Rectangle(card.X + S(76), card.Y + S(44), card.Width - S(300), S(22)));
        string button = restart ? "Restart Now" : (found != null && found.Count > 0 ? "Install Now" : "Check Again");
        bool can = !wuInstalling && !searching;
        var br = Button(g, card.Right - S(18), card.Y + (card.Height - S(34)) / 2, button, can, restart || (found != null && found.Count > 0));
        if (can)
        {
            Hot(br, () =>
            {
                if (restart)
                {
                    if (Sure("Restart this PC now?", "Save your work first. Windows finishes installing updates while it restarts.", "Restart")) { Apps.Open("shutdown.exe", "/r /t 0"); }
                }
                else if (found != null && found.Count > 0)
                {
                    if (!Sure("Install " + (found.Count == 1 ? "this update" : "these " + found.Count + " updates") + "?",
                        "Windows asks for administrator rights. By installing, you accept the updates' Microsoft license terms. You can keep working meanwhile.", "Install")) { return; }
                    wuInstalling = true;
                    Invalidate();
                    Program.RunHidden("windows-update -Notify", (code, output) => Ui(() =>
                    {
                        wuInstalling = false;
                        Forget("wu-state", "wu-found");
                        ThreadPool.QueueUserWorkItem(_ => Badges.Look(true));
                        if (code != 0) { Say("Not every update was installed. Windows Update says why in its history below; JanOS's log has the details."); }
                    }), -1);
                }
                else { Forget("wu-state", "wu-found"); }
            });
        }
        y = card.Bottom + S(16);
        if (found != null && found.Count > 0)
        {
            y = Section(g, a, y, "Available");
            y = Group(g, a, y, found.Take(12).Select(u => Fact(Short(u.Title), u.Size > 0 ? ThisPC.Size(u.Size) : "")).ToArray());
        }
        y = Section(g, a, y, "Update History");
        if (st == null) { y = Wait(g, a, y, Loaded("wu-state") ? "Windows Update's history could not be read" : "Reading\u2026"); }
        else if (st.History.Count == 0) { y = Wait(g, a, y, "No updates installed yet"); }
        else
        {
            y = Group(g, a, y, st.History.Take(10).Select(h => Fact(Short(h.Title), WinUpdate.ResultText(h.Result) + ", " + h.When.ToString("d", CultureInfo.CurrentCulture))).ToArray());
        }
        y = Group(g, a, y, new[] {
            Link(Gray, "\uE713", "Advanced options, pause and delivery", "Windows", () => Apps.Open("ms-settings:windowsupdate-options")),
            Link(Gray, "\uE81C", "Full update history and uninstalling updates", "Windows", () => Apps.Open("ms-settings:windowsupdate-history")) });
        return Note(g, a, y, "Pausing updates, optional driver updates and the Windows Insider Program have no supported way to be changed from another app, so those open in Windows Settings.");
    }

    // ---- Apps: the installed apps, from Windows' own list; removing one runs the app's own uninstaller
    int AppsPage(Graphics g, Rectangle a, int y)
    {
        y = Header(g, a, y, Blue, "\uE71D", "Apps", "The apps installed on this PC. Removing one runs its own uninstaller, the way Windows does.");
        y = Group(g, a, y, new[] {
            Link(Gray, "\uE7E8", "Login Items", null, () => Go("loginitems")),
            Link(Gray, "\uE8A7", "Default apps", "Windows", () => Apps.Open("ms-settings:defaultapps")),
            Link(Blue, "\uE719", "App Store", null, () => Apps.Open("ms-windows-store:")) });
        var apps = Data("apps", () => Installed.List()) as List<Installed.App>;
        y = Section(g, a, y, apps == null ? "Installed" : "Installed (" + apps.Count + ")");
        if (apps == null) { return Wait(g, a, y, "Reading the apps\u2026"); }
        y = Group(g, a, y, apps.Select(p =>
        {
            var parts = new List<string>();
            if (p.Publisher.Length > 0) { parts.Add(p.Publisher); }
            if (p.Version.Length > 0) { parts.Add(p.Version); }
            if (p.Bytes > 0) { parts.Add(ThisPC.Size(p.Bytes)); }
            return Action(Short(p.Name), string.Join(" \u00B7 ", parts), "Uninstall\u2026", () =>
            {
                if (!Sure("Uninstall " + p.Name + "?", "Its own uninstaller opens" + (p.Machine ? " and Windows may ask for administrator rights" : "") + ". Follow its steps to remove it.", "Uninstall")) { return; }
                Work("Uninstalling " + p.Name + "\u2026", () => Installed.Remove(p), "apps");
            });
        }).ToArray());
        return Note(g, a, y, "Store apps and apps that are part of Windows are not listed here: remove those from the Start menu (right-click, Uninstall).");
    }

    // ---- a Windows Settings page JanOS has no page for (yet): Windows Settings waits, out of sight
    int ElsewherePage(Graphics g, Rectangle a, int y)
    {
        string what = WinSettings.HeldPage ?? "Windows Settings";
        y = Header(g, a, y, Gray, "\uE713", what, "This Windows setting has no page in JanOS Settings yet.");
        y = Group(g, a, y, new[] {
            Action(WinSettings.HeldPage == null ? "Open Windows Settings" : "Open \u201C" + what + "\u201D in Windows Settings", "Windows Settings comes back, at this page", "Open", () => { WinSettings.ShowHeld(); Close(); }),
            Link(Gray, "\uE713", "Back to General", null, () => { WinSettings.CloseHeld(); Go("general"); }) });
        return Note(g, a, y, "JanOS changes Windows settings only through the ways Windows offers to other apps. Where Windows offers none, the setting opens in Windows Settings itself.");
    }

    int UpdatePage(Graphics g, Rectangle a, int y)
    {
        string version = Program.JanOSVersion();
        var card = new Rectangle(a.X, y, a.Width, S(84));
        Fill(g, card);
        bool ok = updateText != null && updateNewer == null && !checking;
        Glyphs.Tile(g, new Rectangle(card.X + S(18), card.Y + S(20), S(44), S(44)), ok ? Green : (updateNewer != null ? Blue : Gray), ok ? "\uE73E" : "\uE895");
        string t = checking ? "Checking for updates\u2026" : (updateText ?? "JanOS " + version);
        string sub = checking ? "Asking JanOS's GitHub for the newest release" : (updateSub ?? "Updates come from JanOS's own GitHub releases");
        DrawText(g, t, big, Ink, new Rectangle(card.X + S(76), card.Y + S(18), card.Width - S(300), S(26)));
        DrawText(g, sub, small, Dim, new Rectangle(card.X + S(76), card.Y + S(44), card.Width - S(300), S(22)));
        string button = updateNewer != null ? "Update Now" : "Check for Updates";
        var br = Button(g, card.Right - S(18), card.Y + (card.Height - S(34)) / 2, button, !checking, updateNewer != null);
        if (!checking)
        {
            Hot(br, () =>
            {
                if (updateNewer != null) { Program.RunJanOS("update"); return; }
                checking = true;
                Program.RunHidden("update check", (code, output) => BeginInvoke(new Action(() =>
                {
                    checking = false;
                    var m = Regex.Match(output, @"JanOS (\S+) is available");
                    if (m.Success) { updateNewer = m.Groups[1].Value; updateText = "JanOS " + updateNewer + " is available"; updateSub = "You have JanOS " + version + ". It keeps your settings."; Badges.JanOS = updateNewer; }
                    else if (output.Contains("up to date")) { updateNewer = null; updateText = "JanOS is up to date."; updateSub = "JanOS " + version; Badges.JanOS = null; }
                    else { updateNewer = null; updateText = "Could not check for updates"; updateSub = "No answer from GitHub. Check the internet connection and try again."; }
                    Invalidate();
                })));
            });
        }
        y = card.Bottom + S(16);
        bool notice = Program.StateHas("UpdateNotice", "true");
        y = Group(g, a, y, new[] {
            Toggle("Update notice", "A notice when a new JanOS release is out (it installs nothing by itself)", notice, on => RunJanOS("update notify " + (on ? "on" : "off"))),
            Counted(Link(Gray, "\uE895", "Windows Update", null, () => Go("winupdate")), New("winupdate")) });
        var note = new Rectangle(a.X, y, a.Width, S(84));
        Fill(g, note);
        TextRenderer.DrawText(g, "JanOS updates come from JanOS's own GitHub releases and keep your settings. The Mac desktop is updated only when you ask.", small,
            new Rectangle(note.X + S(18), note.Y + S(12), note.Width - S(36), S(40)), Dim, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
        var link = new Rectangle(note.X + S(18), note.Y + S(54), S(140), S(20));
        DrawText(g, "Release notes\u2026", small, Theme.Accent, link);
        Hot(link, () => Apps.Open("https://github.com/janarmel23-gif/JanOS/releases"));
        return note.Bottom + S(16);
    }

    int AppearancePage(Graphics g, Rectangle a, int y)
    {
        // light, dark, auto
        var card = new Rectangle(a.X, y, a.Width, S(150));
        Fill(g, card);
        DrawText(g, "Appearance", big, Ink, new Rectangle(card.X + S(18), card.Y + S(16), S(200), S(24)));
        string mode = Program.StateValue("Appearance");
        string now = mode == "Auto" ? "Auto" : (Theme.Dark ? "Dark" : "Light");
        string[] names = { "Light", "Dark", "Auto" };
        int tw = S(112), th = S(76), gap = S(18);
        int tx = card.Right - S(18) - names.Length * tw - (names.Length - 1) * gap;
        for (int i = 0; i < names.Length; i++)
        {
            var t = new Rectangle(tx + i * (tw + gap), card.Y + S(18), tw, th);
            DrawModeThumb(g, t, i);
            bool sel = names[i] == now;
            if (sel) { using (var p = new Pen(Theme.Accent, S(3))) using (var path = Theme.Round(Rectangle.Inflate(t, S(3), S(3)), S(11))) { g.DrawPath(p, path); } }
            DrawText(g, names[i], sel ? bold : font, sel ? Ink : Dim, new Rectangle(t.X, t.Bottom + S(8), t.Width, S(22)), true);
            string arg = names[i].ToLowerInvariant();
            Hot(new Rectangle(t.X, t.Y, t.Width, t.Height + S(30)), () => RunJanOS("appearance " + arg));
        }
        y = card.Bottom + S(16);
        // the glass
        var gc = new Rectangle(a.X, y, a.Width, S(300));
        Fill(g, gc);
        DrawText(g, "Glass", big, Ink, new Rectangle(gc.X + S(18), gc.Y + S(16), S(200), S(24)));
        DrawText(g, "The Dock, from clear to tinted", small, Dim, new Rectangle(gc.X + S(18), gc.Y + S(42), S(220), S(40)));
        var pv = new Rectangle(gc.Right - S(18) - S(420), gc.Y + S(18), S(420), S(214));
        DrawGlassPreview(g, pv, glass);
        glassTrack = new Rectangle(pv.X + S(34), pv.Bottom + S(24), pv.Width - S(68), S(22));
        DrawSlider(g, glassTrack, glass);
        y = gc.Bottom + S(16);
        string[] motions = { "on", "windows", "off" };
        int mi = Math.Max(0, Array.IndexOf(motions, Prefs.Get("motion", "on").ToLowerInvariant()));
        y = Group(g, a, y, new[] { Choice("Animations", "Pages, switches, Control Center and windows going to the Dock",
            new[] { "On", Access.ReduceMotion ? "Like Windows (off now)" : "Like Windows (on now)", "Off" }, mi, k => { Prefs.Set("motion", motions[k]); Motion.Forget(); }) });
        y += S(10);
        // the accent color
        DrawText(g, "Theme", title, Ink, new Rectangle(a.X + S(4), y, S(200), S(26)));
        y += S(36);
        var cc = new Rectangle(a.X, y, a.Width, S(96));
        Fill(g, cc);
        DrawText(g, "Color", big, Ink, new Rectangle(cc.X + S(18), cc.Y + S(16), S(120), S(24)));
        string accent = Program.StateValue("Accent") ?? "default";
        int d = S(30), dg = S(14);
        int dx = cc.Right - S(18) - Accents.Length * d - (Accents.Length - 1) * dg;
        for (int i = 0; i < Accents.Length; i++)
        {
            var dot = new Rectangle(dx + i * (d + dg), cc.Y + S(16), d, d);
            if (i == 0) { DrawMulticolor(g, dot); } else { using (var b = new SolidBrush(AccentColors[i])) { g.FillEllipse(b, dot); } }
            bool sel = Accents[i][0] == accent;
            if (sel)
            {
                using (var p = new Pen(Bg, S(2))) { g.DrawEllipse(p, Rectangle.Inflate(dot, -S(3), -S(3))); }
                using (var p = new Pen(i == 0 ? Theme.Accent : AccentColors[i], S(2))) { g.DrawEllipse(p, Rectangle.Inflate(dot, S(2), S(2))); }
                DrawText(g, Accents[i][1], small, Dim, new Rectangle(dot.X - S(30), dot.Bottom + S(10), dot.Width + S(60), S(20)), true);
            }
            string name = Accents[i][0];
            Hot(Rectangle.Inflate(dot, S(4), S(4)), () => RunJanOS("accent " + name));
        }
        return cc.Bottom + S(16);
    }

    int DockPage(Graphics g, Rectangle a, int y)
    {
        y = Header(g, a, y, Black, "\uE7F4", "Desktop & Dock", "The Dock, Downloads and the Trash, and which desktop this PC uses.");
        // the Dock: its size and magnification follow the sliders at once, and are kept when the slider is let go
        int size = Prefs.GetInt("dock_size", 48, 28, 96);
        int big = Prefs.GetInt("dock_magnify", 0, 0, 144);
        bool magnifies = big > size;
        string[] places = { "left", "bottom", "right" };
        int place = Math.Max(0, Array.IndexOf(places, Prefs.Get("dock_position", "bottom").ToLowerInvariant()));
        var dock = new List<Row> {
            Slider("dock_size", "Size", size, 28, 96, v => { if (DockBar.Current != null) { DockBar.Current.Try("dock_size", v); } },
                v => Prefs.Set("dock_size", v.ToString(CultureInfo.InvariantCulture)), "\uE8A9", "\uE8A9"),
            Toggle("Magnification", "Icons grow under the pointer", magnifies, on => Prefs.Set("dock_magnify", on ? Math.Max(size + 32, 80).ToString(CultureInfo.InvariantCulture) : "0")) };
        if (magnifies)
        {
            dock.Add(Slider("dock_magnify", "Magnified size", big, Math.Min(144, size + 8), 144, v => { if (DockBar.Current != null) { DockBar.Current.Try("dock_magnify", v); } },
                v => Prefs.Set("dock_magnify", v.ToString(CultureInfo.InvariantCulture)), "\uE71E", "\uE71E"));
        }
        dock.Add(Choice("Position on screen", "Where the Dock sits", new[] { "Left", "Bottom", "Right" }, place, k => Prefs.Set("dock_position", places[k])));
        dock.Add(Toggle("Automatically hide and show the Dock", "It slides away and comes back when the pointer touches the screen's edge", Prefs.Get("dock_autohide", "0") == "1", on => Prefs.Set("dock_autohide", on ? "1" : "0")));
        dock.Add(Toggle("Animate opening applications", "The icon bounces until the app opens", Prefs.Get("dock_bounce", "1") != "0", on => Prefs.Set("dock_bounce", on ? "1" : "0")));
        dock.Add(Toggle("Show indicators for open applications", "A dot under each app that is open", Prefs.Get("dock_dots", "1") != "0", on => Prefs.Set("dock_dots", on ? "1" : "0")));
        dock.Add(Toggle("Show recent applications in Dock", "Up to three apps you closed lately, after the open ones", Prefs.Get("dock_recents", "1") != "0", on => Prefs.Set("dock_recents", on ? "1" : "0")));
        dock.Insert(0, Choice("Icons", "Rounded tiles of one size, like on a Mac, or Windows' own icons as they are", new[] { "Rounded tiles", "As they are" }, Tiles.On ? 0 : 1, k => Prefs.Set("dock_icons", k == 0 ? "mac" : "windows")));
        y = Section(g, a, y, "Dock");
        y = Group(g, a, y, dock.ToArray());
        y = Note(g, a, y, "Drag an icon along the Dock to move it, or up and away from it to remove it.");
        y = Group(g, a, y, new[] {
            Toggle("Downloads and Trash in the Dock", "After a line at the end of the Dock", Prefs.Get("dock_ends", "1") != "0", on => Prefs.Set("dock_ends", on ? "1" : "0")),
            Action("Add the usual apps", "Apps, browser, mail, photos, calendar, notes, music, store: the ones on this PC", "Add", () => { if (DockBar.Current != null) { DockBar.Current.FillWithUsual(); } }),
            Link(Gray, "\uE70F", "Apps kept in the Dock", "Edit list", () => Apps.Open("notepad.exe", "\"" + DockList.FilePath + "\"")),
            Link(Black, "\uE790", "Dock glass", glass + " of 100", () => Go("appearance")) });
        y = Section(g, a, y, "Window Buttons");
        var buttons = new List<Row> { Toggle("Red, yellow and green buttons", "On the windows of every app that tells where its own buttons are", WindowButtons.On, on => Prefs.Set("buttons", on ? "1" : "0")) };
        if (WindowButtons.On)
        {
            string[] sides = { "auto", "left", "right" }, sizes = { "small", "medium", "large" };
            buttons.Add(Choice("Side", "Automatic: left where the app has room, else right", new[] { "Automatic", "Left", "Right" }, Math.Max(0, Array.IndexOf(sides, Prefs.Get("buttons_side", "auto").ToLowerInvariant())),
                k => { Prefs.Set("buttons_apps", ""); Prefs.Set("buttons_side", sides[k]); }));
            buttons.Add(Choice("Size", null, new[] { "Small", "Medium", "Large" }, Math.Max(0, Array.IndexOf(sizes, Prefs.Get("buttons_size", "medium").ToLowerInvariant())), k => Prefs.Set("buttons_size", sizes[k])));
            buttons.Add(Choice("Color", null, new[] { "Red, yellow, green", "Graphite" }, Prefs.Get("buttons_color", "") == "graphite" ? 1 : 0, k => Prefs.Set("buttons_color", k == 1 ? "graphite" : "")));
            buttons.Add(Toggle("Red at the edge on the right side", "Off: red comes first there too, as on a Mac", Prefs.Get("buttons_order", "") != "mac", on => Prefs.Set("buttons_order", on ? "" : "mac")));
            int own = Prefs.Get("buttons_apps", "").Split(',').Count(x => x.IndexOf(':') > 0);
            buttons.Add(own == 0 ? Fact("Swipe them", "Drag the buttons to the other side of a window")
                : Action("Swiped buttons", own == 1 ? "1 app keeps the side you swiped to" : own + " apps keep the side you swiped to", "Reset", () => Prefs.Set("buttons_apps", "")));
        }
        y = Group(g, a, y, buttons.ToArray());
        y = Section(g, a, y, "Minimizing");
        y = Group(g, a, y, new[] { Choice("Minimize windows using", "Hold Shift for slow motion", new[] { "Genie effect", "Scale effect" }, Prefs.Get("minimize", "genie") == "scale" ? 1 : 0, k => Prefs.Set("minimize", k == 1 ? "scale" : "genie")) });
        y = Section(g, a, y, "Apps, Files and Overview");
        y = Group(g, a, y, new[] {
            Toggle("Windows key opens Apps", "All apps on the whole screen; off: Windows' own Start", !Prefs.Get("win_key", "apps").Equals("start", StringComparison.OrdinalIgnoreCase), on => Prefs.Set("win_key", on ? "apps" : "start")),
            Toggle("Windows+Tab opens Overview", "Every open window side by side; off: Windows' Task View", Prefs.Get("overview_key", "1") != "0", on => Prefs.Set("overview_key", on ? "1" : "0")),
            Toggle("Files instead of File Explorer", "In the Dock, on Windows+E, for Downloads and the Trash", FilesWindow.On, on => Prefs.Set("files", on ? "1" : "0")) });
        y = Section(g, a, y, "Hot Corners");
        var corners = new List<Row>();
        for (int i = 0; i < 4; i++)
        {
            string key = HotCorner.Keys[i];
            corners.Add(Choice(HotCorner.Names[i], null, HotCorner.ActNames, Math.Max(0, Array.IndexOf(HotCorner.Acts, Prefs.Get(key, "").ToLowerInvariant())), k => Prefs.Set(key, HotCorner.Acts[k])));
        }
        y = Group(g, a, y, corners.ToArray());
        y = Group(g, a, y, new[] {
            Info("Desktop", "JanOS Desktop: JanOS's own menu bar and Dock, updated with JanOS"),
            Action("Use the Mac desktop instead", "It stays installed; janos desktop janos comes back", "Switch\u2026", () =>
            {
                if (MessageBox.Show(this, "Switch to the Mac desktop? JanOS Desktop closes and the Mac desktop opens.", "JanOS", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                {
                    Program.RunJanOS("desktop mac");
                }
            }) });
        return y;
    }

    int MenuBarPage(Graphics g, Rectangle a, int y)
    {
        y = Header(g, a, y, Gray, "\uE737", "Menu Bar", "What the bar at the top of the screen shows.");
        y = Group(g, a, y, new[] {
            Toggle("See-through menu bar", "The wallpaper shows through; the text turns dark or light to match it", !Prefs.Get("menubar", "clear").Equals("solid", StringComparison.OrdinalIgnoreCase), on => Prefs.Set("menubar", on ? "clear" : "solid")),
            Toggle("App menus", "File, Edit, View, Window and Help, for the app in front", Prefs.Get("appmenus", "1") != "0", on => Prefs.Set("appmenus", on ? "1" : "0")),
            Toggle("Now Playing", "The song or video playing, with Play/Pause, Next and Previous", Prefs.Get("nowplaying", "1") != "0", on => Prefs.Set("nowplaying", on ? "1" : "0")) });
        y = Section(g, a, y, "Icons");
        y = Group(g, a, y, new[] {
            Toggle("Wi-Fi", null, Prefs.Get("menubar_wifi", "1") != "0", on => Prefs.Set("menubar_wifi", on ? "1" : "0")),
            Toggle("Battery", null, Prefs.Get("menubar_battery", "1") != "0", on => Prefs.Set("menubar_battery", on ? "1" : "0")),
            Toggle("Sound", "Opens the volume and the outputs", Prefs.Get("menubar_sound", "0") == "1", on => Prefs.Set("menubar_sound", on ? "1" : "0")),
            Toggle("Search", "Alt+Space works without it", Prefs.Get("menubar_search", "1") != "0", on => Prefs.Set("menubar_search", on ? "1" : "0")) });
        // the logo at the left of the bar: JanOS's J, or a picture chosen on this PC (it stays on this PC)
        string logo = Prefs.Get("logo", "");
        bool mine = logo.Length > 0 && File.Exists(logo);
        var rows = new List<Row> { Choice("Logo", "At the left of the menu bar; it opens the JanOS menu", new[] { "JanOS J", "My picture\u2026" }, mine ? 1 : 0, k =>
        {
            if (k == 0) { Prefs.Set("logo", ""); } else { PickLogo(); }
        }) };
        if (mine)
        {
            rows.Add(Action("Picture", Path.GetFileName(Prefs.Get("logo_from", logo)), "Change\u2026", PickLogo));
            rows.Add(Toggle("Match the menu bar's color", "Best for a one-color picture with a see-through background", Prefs.Get("logo_tint", "1") != "0", on => Prefs.Set("logo_tint", on ? "1" : "0")));
        }
        y = Group(g, a, y, rows.ToArray());
        return y;
    }

    // a picture becomes the logo: made 64 pixels high (see-through parts kept) and kept in JanOS's own folder
    void PickLogo()
    {
        using (var d = new OpenFileDialog { Title = "Choose a logo picture", Filter = "Pictures|*.png;*.ico;*.bmp;*.gif;*.jpg;*.jpeg|All files|*.*", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) })
        {
            if (d.ShowDialog(this) != DialogResult.OK) { return; }
            try
            {
                string to = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\logo.png");
                using (var img = Image.FromStream(new MemoryStream(File.ReadAllBytes(d.FileName)), false, true))
                {
                    int h = 64, w = Math.Max(1, Math.Min(128, (int)Math.Round(img.Width * 64.0 / Math.Max(1, img.Height))));
                    using (var b = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(b))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            g.DrawImage(img, 0, 0, w, h);
                        }
                        b.Save(to, ImageFormat.Png);
                    }
                }
                Prefs.Set("logo_from", d.FileName);
                Prefs.Set("logo", to);
            }
            catch (Exception ex) { Say("JanOS could not use this picture: " + ex.Message); }
        }
    }

    int SearchPage(Graphics g, Rectangle a, int y)
    {
        y = Header(g, a, y, Blue, "\uE721", "Search or Ask", "Apps, files, settings, sums and timers on this PC, and questions for the web.");
        y = Group(g, a, y, new[] {
            Toggle("Alt+Space opens Search or Ask", "The magnifier in the menu bar always does", !Prefs.Get("search_key", "alt+space").Equals("off", StringComparison.OrdinalIgnoreCase), on => Prefs.Set("search_key", on ? "alt+space" : "off")) });
        DrawText(g, "Ask sends questions to", title, Ink, new Rectangle(a.X + S(4), y, S(400), S(26)));
        y += S(36);
        string now = SearchBox.AskAddress();
        var rows = AskPlaces.Select(p => Check(p[0], now == p[1], () => Prefs.Set("ask", p[1]))).ToArray();
        y = Group(g, a, y, rows);
        var note = new Rectangle(a.X, y, a.Width, S(46));
        Fill(g, note);
        DrawText(g, "What you type stays on this PC. Only Ask sends it, and only when you choose it.", small, Dim, new Rectangle(note.X + S(18), note.Y, note.Width - S(36), note.Height));
        return note.Bottom + S(16);
    }

    int ProtectPage(Graphics g, Rectangle a, int y)
    {
        y = Header(g, a, y, Green, "\uEA18", "JanOS Protect", "A light malware shield that works with Microsoft Defender.");
        Shield.Read();
        bool on = Program.StateHas("Protect", "true");
        y = Group(g, a, y, new[] {
            Toggle("JanOS Protect", on && !Shield.Running ? "On, but not running now" : Shield.CanCheck ? "Downloads, Desktop, sign-in programs, web addresses, USB drives" : "Watches Downloads, the Desktop and sign-in programs", on, v => Program.RunHidden("protect " + (v ? "on" : "off"), (code, text) => { Shield.Forget(); Ui(Invalidate); })),
            Fact("Last scan", Program.StateValue("ProtectLastScan") ?? "Not yet"),
            Fact("Blocked files", Shield.Blocked.ToString(CultureInfo.CurrentCulture)) });
        y = Section(g, a, y, "Check");
        y = Group(g, a, y, new[] {
            Link(Green, "\uE721", "Scan Now", Doing("scan"), () => ProtectSheet.Run(this, scale, "scan")),
            Link(Blue, "\uEA18", "Windows Security Scan", Doing("defender"), () => ProtectSheet.Run(this, scale, "defender")),
            Link(Blue, "\uE896", "Update Signatures", Doing("update"), () => ProtectSheet.Run(this, scale, "update")),
            Link(Green, "\uE73E", "Test the Shield", Doing("test"), () => ProtectSheet.Run(this, scale, "test")),
            Link(Gray, "\uE946", "Status", Doing("status"), () => ProtectSheet.Run(this, scale, "status")) });
        y = Section(g, a, y, "Monthly Security Update");
        string month = DateTime.Now.ToString("MMMM yyyy", CultureInfo.CurrentCulture), done = Program.StateValue("ProtectMonthlyLast");
        y = Group(g, a, y, new[] {
            Toggle("Update every month by itself", "On the 15th, after Microsoft's monthly security updates; later if the PC was off", on && !Program.StateHas("ProtectMonthlyOff", "true"), v => Program.RunHidden("protect schedule " + (v ? "on" : "off"), (code, text) => Ui(Invalidate))),
            Action(month + " Security Update", done == null ? "JanOS's list, Microsoft Defender, and a look at Windows' updates" : "Last done " + done, "Update Now", () => ProtectSheet.Run(this, scale, "monthly")) });
        var kept = Quarantine.List();
        if (kept.Count > 0)
        {
            y = Section(g, a, y, "Quarantine");
            y = Group(g, a, y, kept.Take(20).Select(q => Action(Short(q.Name), q.Reason, "Choose\u2026", () => Decide(q))).ToArray());
            y = Note(g, a, y, "These files cannot run. Put one back only when you are sure about it; JanOS Protect then leaves it alone.");
        }
        if (Shield.Last.Count > 0)
        {
            y = Section(g, a, y, "Found Lately");
            y = Group(g, a, y, Shield.Last.Select(x => Entry(x[0] == "B" ? Red : Orange, x[0] == "B" ? "\uEA39" : "\uE7BA", x[2], x[3], x[1], () => Apps.Open("notepad.exe", "\"" + Shield.LogFile + "\""))).ToArray());
        }
        y = Group(g, a, y, new[] { Link(Gray, "\uE8A7", "Open Windows Security", "Windows", () => Apps.Open("windowsdefender:")) });
        return y;
    }

    static string Doing(string job) { var j = ProtectJob.Now; return j != null && j.Running && j.Name == job ? "Working\u2026" : null; }

    // a file in the quarantine: back, or gone for good (that is asked twice)
    void Decide(Quarantine.Kept q)
    {
        var m = new ContextMenuStrip();
        m.Items.Add("Put Back\u2026", null, (s, e) =>
        {
            if (!Sure("Put \u201C" + Short(q.Name) + "\u201D back?", "JanOS Protect found: " + q.Reason + ". Put it back only if you are sure it is safe. It goes to " + Path.GetDirectoryName(q.From) + " and is allowed from now on.", "Put Back")) { return; }
            Program.RunHidden("protect quarantine restore " + q.Id, (code, text) => Ui(() => { if (code != 0) { Say("It was not put back. " + text.Trim()); } Invalidate(); }));
        });
        m.Items.Add("Delete for Good\u2026", null, (s, e) =>
        {
            if (!Sure("Delete \u201C" + Short(q.Name) + "\u201D for good?", "This cannot be undone.", "Delete")) { return; }
            Program.RunHidden("protect quarantine delete " + q.Id, (code, text) => Ui(() => { if (code != 0) { Say("It was not deleted. " + text.Trim()); } Invalidate(); }));
        });
        m.Show(Cursor.Position);
    }

    // ---- rows: (kind, draw) are built here and drawn by Group
    class Row
    {
        public int Kind;          // 0 link, 1 toggle, 2 action button, 3 info, 4 check, 5 choice, 6 slider, 7 item
        public string Glyph, Title, Sub, Value, Key, Low, High;
        public Color Tile;
        public bool On;
        public Action Act;
        public Action<bool> Set;
        public string[] Options;
        public int Selected, Num, Min, Max, Count;   // Count: a red number
        public Action<int> Pick, Live, Done;
    }

    Row Link(Color tile, string glyph, string t, string value, Action act) { return new Row { Kind = 0, Tile = tile, Glyph = glyph, Title = t, Value = value, Act = act }; }
    Row Toggle(string t, string sub, bool on, Action<bool> set) { return new Row { Kind = 1, Title = t, Sub = sub, On = on, Set = set }; }
    Row Action(string t, string sub, string button, Action act) { return new Row { Kind = 2, Title = t, Sub = sub, Value = button, Act = act }; }
    Row Info(string t, string sub) { return new Row { Kind = 3, Title = t, Sub = sub }; }
    Row Fact(string t, string value) { return new Row { Kind = 3, Title = t, Value = value }; }
    Row Check(string t, bool on, Action act) { return new Row { Kind = 4, Title = t, On = on, Act = act }; }
    Row Choice(string t, string sub, string[] options, int selected, Action<int> pick)
    {
        return new Row { Kind = 5, Title = t, Sub = sub, Options = options, Selected = selected, Pick = pick, Value = selected >= 0 && selected < options.Length ? options[selected] : "" };
    }
    Row Slider(string key, string t, int value, int min, int max, Action<int> live, Action<int> done, string low = null, string high = null)
    {
        return new Row { Kind = 6, Key = key, Title = t, Num = value, Min = min, Max = max, Live = live, Done = done, Low = low, High = high };
    }
    Row Entry(Color tile, string glyph, string t, string sub, string value, Action act) { return new Row { Kind = 7, Tile = tile, Glyph = glyph, Title = t, Sub = sub, Value = value, Act = act }; }
    static Row Counted(Row r, int count) { r.Count = count; return r; }
    static Row Tiled(Row r, Color tile, string glyph) { r.Tile = tile; r.Glyph = glyph; return r; }

    // sliders: where each is this time, and the one being dragged
    class Slide { public string Key; public Rectangle Track; public int Min, Max; public Action<int> Live, Done; }
    readonly List<Slide> slides = new List<Slide>();
    Slide sliding;
    int slideValue;
    DateTime slideLast;
    Rectangle LastRow;

    int SlideAt(Slide s, int x)
    {
        double f = Math.Max(0, Math.Min(1, (x - s.Track.X) / (double)Math.Max(1, s.Track.Width)));
        return s.Min + (int)Math.Round(f * (s.Max - s.Min));
    }

    void SlideLive(bool force)
    {
        if (sliding == null || sliding.Live == null || (!force && (DateTime.Now - slideLast).TotalMilliseconds < 45)) { return; }
        slideLast = DateTime.Now;
        try { sliding.Live(slideValue); } catch (Exception ex) { Log.Write("settings slider: " + ex.Message); }
    }

    int Group(Graphics g, Rectangle a, int y, Row[] rows)
    {
        if (rows.Length == 0) { return y; }
        int rh = S(56);
        var card = new Rectangle(a.X, y, a.Width, rows.Length * rh);
        Fill(g, card);
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var r = new Rectangle(card.X, card.Y + i * rh, card.Width, rh);
            LastRow = r;
            if (flashText != null && row.Title != null && row.Title.IndexOf(flashText, StringComparison.CurrentCultureIgnoreCase) >= 0)
            {
                if (flashScroll) { flashScroll = false; ScrollTo(pageScroll + (r.Y - Content.Y) - Content.Height / 3, sideGoal); }
                double fv = Motions["flash"].Value;
                if (fv > 0.01) { using (var path = Theme.Round(Rectangle.Inflate(r, -S(4), -S(3)), S(9))) using (var b = new SolidBrush(Color.FromArgb((int)(90 * fv), Theme.Accent))) { g.FillPath(b, path); } }
                else { flashText = null; }
            }
            if (i > 0) { using (var p = new Pen(Sep)) { g.DrawLine(p, r.X + (row.Glyph != null ? S(60) : S(18)), r.Y, r.Right - S(18), r.Y); } }
            bool clickable = row.Kind != 3 && row.Kind != 6 && !(row.Kind == 7 && row.Act == null);
            if (clickable && Over(r) && row.Kind != 2)
            {
                using (var path = Theme.Round(Rectangle.Inflate(r, -S(4), -S(3)), S(9)))
                using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(14, 255, 255, 255) : Color.FromArgb(10, 0, 0, 0))) { g.FillPath(b, path); }
            }
            int tx = r.X + S(18);
            if (row.Glyph != null) { Glyphs.Tile(g, new Rectangle(r.X + S(16), r.Y + S(13), S(30), S(30)), row.Tile, row.Glyph); tx = r.X + S(60); }
            int right = r.Right - S(18);
            if (row.Kind == 0)
            {
                Glyphs.Chevron(g, new Rectangle(right - S(16), r.Y + S(18), S(16), S(20)), Dim, scale * 0.8f, false);
                right -= S(26);
                if (row.Value != null)
                {
                    int vw = TextRenderer.MeasureText(row.Value, font).Width;
                    DrawText(g, row.Value, font, Dim, new Rectangle(right - vw, r.Y, vw, rh));
                    right -= vw + S(10);
                }
                int used = (int)Badges.Draw(g, row.Count, S(22), w => new PointF(right - w, r.Y + (rh - S(22)) / 2));
                if (used > 0) { right -= used + S(10); }
                Hot(r, row.Act);
            }
            else if (row.Kind == 1)
            {
                var sw = new Rectangle(right - S(44), r.Y + (rh - S(26)) / 2, S(44), S(26));
                DrawSwitch(g, sw, row.On, row.Title);
                right = sw.X - S(12);
                var set = row.Set;
                bool on = row.On;
                Hot(r, () => set(!on));
            }
            else if (row.Kind == 2)
            {
                var br = Button(g, right, r.Y + (rh - S(32)) / 2, row.Value, true, false);
                right = br.X - S(12);
                Hot(br, row.Act);
            }
            else if (row.Kind == 3 || row.Kind == 7)
            {
                if (row.Value != null)
                {
                    int vw = Math.Min(TextRenderer.MeasureText(row.Value, font).Width + S(2), r.Width * 6 / 10);
                    DrawText(g, row.Value, font, Dim, new Rectangle(right - vw, r.Y, vw, rh));
                    right -= vw + S(14);
                }
                if (row.Kind == 7 && row.Act != null) { Hot(r, row.Act); }
            }
            else if (row.Kind == 4)
            {
                if (row.On) { using (var p = new Pen(Theme.Accent, S(2.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLines(p, new[] { new Point(right - S(16), r.Y + S(28)), new Point(right - S(10), r.Y + S(34)), new Point(right, r.Y + S(21)) }); } }
                right -= S(26);
                Hot(r, row.Act);
            }
            else if (row.Kind == 5)
            {
                // the value and up-down marks, like a pop-up button
                using (var p = new Pen(Dim, S(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    int mx = right - S(6), my = r.Y + rh / 2;
                    g.DrawLines(p, new[] { new Point(mx - S(4), my - S(3)), new Point(mx, my - S(7)), new Point(mx + S(4), my - S(3)) });
                    g.DrawLines(p, new[] { new Point(mx - S(4), my + S(3)), new Point(mx, my + S(7)), new Point(mx + S(4), my + S(3)) });
                }
                right -= S(22);
                int vw = Math.Min(TextRenderer.MeasureText(row.Value ?? "", font).Width + S(2), r.Width / 2);
                DrawText(g, row.Value ?? "", font, Ink, new Rectangle(right - vw, r.Y, vw, rh));
                right -= vw + S(14);
                var rr = r;
                var rw = row;
                Hot(r, () => PopChoice(rw, rr));
            }
            else if (row.Kind == 6)
            {
                int start = r.X + r.Width * 42 / 100;
                int lo = row.Low != null ? S(26) : 0, hi = row.High != null ? S(30) : 0;
                var track = new Rectangle(start + lo, r.Y + (rh - S(24)) / 2, right - start - lo - hi, S(24));
                int v = sliding != null && sliding.Key == row.Key ? slideValue : row.Num;
                if (row.Low != null || row.High != null)
                {
                    using (var f1 = new Font(Glyphs.IconFont, S(12), GraphicsUnit.Pixel))
                    using (var f2 = new Font(Glyphs.IconFont, S(17), GraphicsUnit.Pixel))
                    using (var b = new SolidBrush(Dim))
                    using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        if (row.Low != null) { g.DrawString(row.Low, f1, b, new RectangleF(start, r.Y, S(22), rh), fmt); }
                        if (row.High != null) { g.DrawString(row.High, f2, b, new RectangleF(track.Right + S(6), r.Y, S(24), rh), fmt); }
                    }
                }
                DrawTrack(g, track, (v - row.Min) / (float)Math.Max(1, row.Max - row.Min));
                slides.Add(new Slide { Key = row.Key, Track = track, Min = row.Min, Max = row.Max, Live = row.Live, Done = row.Done });
                right = start - S(12);
            }
            if (row.Sub == null) { DrawText(g, row.Title, big, Ink, new Rectangle(tx, r.Y, right - tx, rh)); }
            else
            {
                DrawText(g, row.Title, big, Ink, new Rectangle(tx, r.Y + S(7), right - tx, S(24)));
                DrawText(g, row.Sub, small, Dim, new Rectangle(tx, r.Y + S(29), right - tx, S(20)));
            }
        }
        return card.Bottom + S(16);
    }

    void DrawTrack(Graphics g, Rectangle r, float frac)
    {
        frac = Math.Max(0, Math.Min(1, frac));
        float cy = r.Y + r.Height / 2f;
        using (var path = Theme.Round(new RectangleF(r.X, cy - S(3), r.Width, S(6)), S(3))) using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(80, 80, 86) : Color.FromArgb(214, 214, 218))) { g.FillPath(b, path); }
        float kx = r.X + r.Width * frac;
        using (var path = Theme.Round(new RectangleF(r.X, cy - S(3), Math.Max(S(6), kx - r.X), S(6)), S(3))) using (var b = new SolidBrush(Theme.Accent)) { g.FillPath(b, path); }
        var knob = new RectangleF(kx - S(10), cy - S(10), S(20), S(20));
        using (var sb = new SolidBrush(Color.FromArgb(55, 0, 0, 0))) { g.FillEllipse(sb, knob.X, knob.Y + S(1), knob.Width, knob.Height); }
        g.FillEllipse(Brushes.White, knob);
    }

    // ---- data that takes time to read (Wi-Fi networks, devices, WMI): read in the background, then drawn
    readonly Dictionary<string, object> cache = new Dictionary<string, object>();

    // ---- motion: pages slide in, the sidebar's highlight glides, switches slide, scrolling glides, loading rows shimmer
    Anims motion;
    Anims Motions { get { if (motion == null) { motion = new Anims(Invalidate); motion.Extra = MoreFrames; } return motion; } }
    float pageGoal, sideGoal;
    int pageDir = 1;
    bool shimmer;
    Bitmap pageBmp;
    string flashText;
    bool flashScroll;

    bool MoreFrames()
    {
        bool more = shimmer && !Motion.Reduced;
        if (Math.Abs(pageGoal - pageScroll) >= 1) { pageScroll += (int)Math.Round((pageGoal - pageScroll) * 0.3f); if (Math.Abs(pageGoal - pageScroll) < 2) { pageScroll = (int)pageGoal; } more = true; }
        if (Math.Abs(sideGoal - sideScroll) >= 1) { sideScroll += (int)Math.Round((sideGoal - sideScroll) * 0.3f); if (Math.Abs(sideGoal - sideScroll) < 2) { sideScroll = (int)sideGoal; } more = true; }
        return more;
    }

    void ScrollTo(float page, float sideTo)
    {
        pageGoal = Math.Max(0, Math.Min(Math.Max(0, pageHeight - Content.Height), page));
        sideGoal = Math.Max(0, Math.Min(Math.Max(0, sideHeight), sideTo));
        if (Motion.Reduced) { pageScroll = (int)pageGoal; sideScroll = (int)sideGoal; Invalidate(); return; }
        Motions.Wake();
    }

    // a page shown: it slides in from the side it comes from, and fades in
    void Arrive(int dir)
    {
        pageScroll = 0;
        pageGoal = 0;
        pageDir = dir;
        Motions["page"].Set(0);
        if (Motions.To("page", 1, 210) < 1 && !Motions["page"].Moving) { Motions["page"].Set(1); }
        CountNew();
    }

    // settings found by Search that live inside a page: words people look for, and the page
    static readonly string[][] Index = {
        new[] { "Brightness", "displays" }, new[] { "Night Shift", "displays" }, new[] { "Color temperature", "displays" }, new[] { "Resolution", "displays" },
        new[] { "Refresh rate", "displays" }, new[] { "Scale", "displays" }, new[] { "Output volume", "sound" }, new[] { "Input volume", "sound" },
        new[] { "Mute microphone", "sound" }, new[] { "Play sound for notifications", "sound" }, new[] { "Known Networks", "wifi" }, new[] { "Forget This Network", "wifi" },
        new[] { "Power Mode", "battery" }, new[] { "Energy Saver", "battery" }, new[] { "Sleep", "battery" }, new[] { "Turn display off", "battery" },
        new[] { "Zoom", "accessibility" }, new[] { "Screen reader (Narrator)", "accessibility" }, new[] { "Increase contrast", "accessibility" },
        new[] { "Reduce motion", "accessibility" }, new[] { "Sticky Keys", "accessibility" }, new[] { "On-screen keyboard", "accessibility" },
        new[] { "Show pointer location with Ctrl", "accessibility" }, new[] { "Key repeat rate", "keyboard" }, new[] { "Delay until repeat", "keyboard" },
        new[] { "Keyboard Shortcuts", "keyboard" }, new[] { "Tracking speed", "mouse" }, new[] { "Tap to click", "trackpad" }, new[] { "Secondary click", "trackpad" }, new[] { "Natural scrolling", "trackpad" }, new[] { "Right-click on the desktop", "menus" }, new[] { "Control-click", "menus" }, new[] { "Quick Actions", "menus" }, new[] { "Convert Image", "menus" }, new[] { "Double-click speed", "mouse" }, new[] { "Scrolling speed", "mouse" },
        new[] { "Use the right button as the main button", "mouse" }, new[] { "Location Services", "privacy" }, new[] { "Camera", "privacy" },
        new[] { "Microphone", "privacy" }, new[] { "Firewall", "privacy" }, new[] { "Microsoft Defender", "privacy" }, new[] { "Start Screen Saver when inactive", "lockscreen" },
        new[] { "Require password", "lockscreen" }, new[] { "Lock Screen", "lockscreen" }, new[] { "Trash", "storage" }, new[] { "Temporary files", "storage" },
        new[] { "Downloads", "storage" }, new[] { "Time zone", "datetime" }, new[] { "24-hour time", "datetime" }, new[] { "First day of week", "datetime" },
        new[] { "Formats", "language" }, new[] { "Region", "language" }, new[] { "Input Sources", "language" }, new[] { "Open at Login", "loginitems" },
        new[] { "Do Not Disturb", "focus" }, new[] { "Allow notifications", "notifications" }, new[] { "Show on the lock screen", "notifications" },
        new[] { "Fill Screen", "wallpaper" }, new[] { "Colors", "wallpaper" }, new[] { "Pictures", "wallpaper" }, new[] { "Proxy", "network" },
        new[] { "Processor", "about" }, new[] { "Memory", "about" }, new[] { "Serial number", "about" }, new[] { "Animations", "appearance" },
        new[] { "Logo", "menubar" }, new[] { "Other Users on This PC", "users" }, new[] { "Widgets", "notifications" }, new[] { "Weather", "notifications" },
        new[] { "Windows Update", "winupdate" }, new[] { "Update history", "winupdate" }, new[] { "Restart Now", "winupdate" }, new[] { "Uninstall", "apps" },
        new[] { "Red, yellow and green buttons", "dock" }, new[] { "Window Buttons", "dock" }, new[] { "Minimize windows using", "dock" }, new[] { "Genie effect", "dock" }, new[] { "Windows key opens Apps", "dock" }, new[] { "Hot Corners", "dock" }, new[] { "Files instead of File Explorer", "dock" },
        new[] { "Overview", "dock" }, new[] { "Icons", "dock" }, new[] { "Add the usual apps", "dock" }, new[] { "Magnification", "dock" },
        new[] { "Installed apps", "apps" }, new[] { "Default apps", "apps" }, new[] { "Open JanOS Settings instead of Windows Settings", "general" } };

    IEnumerable<string[]> Found()
    {
        string q = find.Text.Trim();
        if (q.Length < 2) { return Enumerable.Empty<string[]>(); }
        return Index.Where(i => i[0].IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).Take(8);
    }

    void OpenFound(string[] f)
    {
        find.Set("");
        flashText = f[0];
        flashScroll = true;
        Motions["flash"].Set(1);
        if (page == f[1]) { Invalidate(); } else { Go(f[1]); }
        Motions.To("flash", 0, 1800);
    }

    // the shimmer of rows still loading
    void Shimmer(Graphics g, Rectangle r)
    {
        shimmer = true;
        if (Motion.Reduced) { return; }
        Motions.Wake();
        int band = Math.Max(S(120), r.Width / 3);
        int x = r.X - band + (int)((Environment.TickCount / 2) % (r.Width + band * 2));
        var br = new Rectangle(x, r.Y, band, r.Height);
        var clip = g.Clip;
        using (var path = Theme.Round(r, S(12))) { g.SetClip(path, CombineMode.Intersect); }
        using (var b = new LinearGradientBrush(new Rectangle(br.X - 1, br.Y, br.Width + 2, br.Height), Color.Transparent, Color.Transparent, LinearGradientMode.Horizontal))
        {
            var blend = new ColorBlend { Positions = new[] { 0f, 0.5f, 1f }, Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(Theme.Dark ? 30 : 120, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) } };
            b.InterpolationColors = blend;
            g.FillRectangle(b, br);
        }
        g.Clip = clip;
    }
    readonly HashSet<string> loading = new HashSet<string>();
    readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer { Interval = 5000 };
    string working;              // what runs now ("Joining ..."), shown in the toolbar

    object Data(string key, Func<object> load)
    {
        lock (cache)
        {
            object v;
            if (cache.TryGetValue(key, out v)) { return v; }
            if (!loading.Add(key)) { return null; }
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            object v = null;
            try { v = load(); } catch (Exception ex) { Log.Write("settings " + key + ": " + ex.Message); }
            lock (cache) { cache[key] = v; loading.Remove(key); }
            Ui(Invalidate);
        });
        return null;
    }

    bool Loaded(string key) { lock (cache) { return cache.ContainsKey(key); } }
    void Forget(params string[] keys) { lock (cache) { foreach (string k in keys) { cache.Remove(k); } } Invalidate(); }
    void Ui(Action a) { try { if (IsHandleCreated && !IsDisposed) { BeginInvoke(a); } } catch (Exception) { } }

    // runs a change in the background; job returns null when it worked, else what to tell
    void Work(string what, Func<string> job, params string[] reread)
    {
        working = what;
        Invalidate();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string err;
            try { err = job(); } catch (Exception ex) { err = ex.Message; }
            Ui(() =>
            {
                working = null;
                Forget(reread);
                if (err != null) { Say(err); }
                Invalidate();
            });
        });
    }

    void Say(string text) { AskBox.Run(this, scale, Orange, "\uE7BA", "JanOS Settings", text, "OK", null, 0); }
    bool Sure(string head, string text, string ok) { return AskBox.Run(this, scale, Orange, "\uE7BA", head, text, ok, "Cancel", 0) != null; }

    int Wait(Graphics g, Rectangle a, int y, string text)
    {
        var card = new Rectangle(a.X, y, a.Width, S(56));
        Fill(g, card);
        // while it loads: a placeholder line, with a light passing over it ("No other accounts" is an answer, not a wait)
        if (text.EndsWith("\u2026"))
        {
            using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(12, 0, 0, 0)))
            using (var path = Theme.Round(new Rectangle(card.Right - S(160), card.Y + S(22), S(130), S(12)), S(6))) { g.FillPath(b, path); }
            Shimmer(g, card);
        }
        DrawText(g, text, font, Dim, new Rectangle(card.X + S(18), card.Y, card.Width - S(36), card.Height));
        return card.Bottom + S(16);
    }

    int Section(Graphics g, Rectangle a, int y, string t)
    {
        DrawText(g, t, title, Ink, new Rectangle(a.X + S(4), y, a.Width - S(8), S(26)));
        return y + S(34);
    }

    int Note(Graphics g, Rectangle a, int y, string text)
    {
        int h = TextRenderer.MeasureText(g, text, small, new Size(a.Width - S(36), 1000), TextFormatFlags.WordBreak).Height + S(24);
        var r = new Rectangle(a.X, y, a.Width, h);
        Fill(g, r);
        TextRenderer.DrawText(g, text, small, new Rectangle(r.X + S(18), r.Y + S(12), r.Width - S(36), h - S(20)), Dim, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
        return r.Bottom + S(16);
    }

    void Pop(Rectangle at, params object[] pairs)   // "text", Action, "text", Action ...; a "-" draws a line
    {
        var m = Menus.New();
        for (int i = 0; i < pairs.Length; i++)
        {
            string t = (string)pairs[i];
            if (t == "-") { Menus.Line(m); continue; }
            var act = (Action)pairs[++i];
            Menus.Add(m, t, () => { act(); Invalidate(); });
        }
        m.Closed += (s, e) => Invalidate();
        m.Show(this, new Point(Math.Max(at.X, at.Right - S(240)), at.Bottom - S(8)));
    }

    void PopChoice(Row row, Rectangle at)
    {
        var m = Menus.New();
        m.ShowCheckMargin = true;
        for (int i = 0; i < row.Options.Length; i++)
        {
            int k = i;
            var it = Menus.Add(m, row.Options[i], () => { row.Pick(k); Invalidate(); });
            it.Checked = i == row.Selected;
        }
        m.Closed += (s, e) => Invalidate();
        m.Show(this, new Point(Math.Max(at.X, at.Right - S(260)), at.Bottom - S(8)));
    }

    static string WifiGlyph(int signal) { return signal >= 75 ? "\uE701" : signal >= 50 ? "\uE874" : signal >= 25 ? "\uE873" : "\uE872"; }

    static readonly int[] Waits = { 60, 120, 180, 300, 600, 900, 1200, 1800, 2700, 3600, 7200, 10800, 0 };
    static string WaitText(int s)
    {
        if (s <= 0) { return "Never"; }
        if (s < 3600) { return s / 60 + (s == 60 ? " minute" : " minutes"); }
        return s / 3600 + (s == 3600 ? " hour" : " hours");
    }

    Row Timer(string t, Guid group, Guid setting, bool battery)
    {
        int cur = Power.Read(group, setting, battery);
        var opts = Waits.ToList();
        if (cur > 0 && !opts.Contains(cur)) { opts.Insert(opts.Count - 1, cur); opts = opts.Where(v => v > 0).OrderBy(v => v).Concat(new[] { 0 }).ToList(); }
        int sel = Math.Max(0, opts.IndexOf(Math.Max(0, cur)));
        return Choice(t, null, opts.Select(WaitText).ToArray(), sel, i =>
        {
            if (!Power.Write(group, setting, battery, opts[i])) { Say("Windows did not change \"" + t + "\". It may be set by your organization."); }
        });
    }

    // ---- Wi-Fi
    int WifiPage(Graphics g, Rectangle a, int y)
    {
        bool scan = !Loaded("wifi-scanned");   // a fresh look around once each time the page opens
        var w = Data("wifi", () => Wifi.Read(scan)) as Wifi.Info;
        lock (cache) { cache["wifi-scanned"] = true; }
        if (w == null) { return Wait(g, a, y, "Looking for Wi-Fi\u2026"); }
        if (!w.Present)
        {
            y = Group(g, a, y, new[] { Tiled(Info("Wi-Fi", "This PC has no Wi-Fi. Network shows the cable connection."), Blue, "\uE701") });
            return Group(g, a, y, new[] { Link(Blue, "\uE774", "Network", null, () => Go("network")) });
        }
        y = Group(g, a, y, new[] { Tiled(Toggle("Wi-Fi", w.HardwareOff ? "Turned off with the PC's Wi-Fi switch or key" : null, w.On, on =>
            Work(on ? "Turning Wi-Fi on\u2026" : "Turning Wi-Fi off\u2026", () => Wifi.SetOn(on) ? null : "Windows did not turn Wi-Fi " + (on ? "on." : "off."), "wifi")), Blue, "\uE701") });
        if (!w.On) { return y; }
        var joined = w.Networks.FirstOrDefault(n => n.Connected);
        if (joined != null)
        {
            var j = joined;
            y = Group(g, a, y, new[] { Entry(Blue, WifiGlyph(w.Signal), j.Ssid, "Connected" + (w.Speed > 0 ? ", " + w.Speed + " Mbit/s" : ""), "Details\u2026", null) });
            var r = LastRow;
            Hot(r, () => Pop(r, "Details\u2026", (Action)(() => Go("network")), "Disconnect", (Action)(() => Work("Disconnecting\u2026", () => { Wifi.Disconnect(); Thread.Sleep(800); return null; }, "wifi")),
                "-", "Forget This Network\u2026", (Action)(() => { if (Sure("Forget \"" + j.Ssid + "\"?", "This PC stops joining it by itself. You need its password to join again.", "Forget")) { Work("Forgetting\u2026", () => Wifi.Forget(j.Profile) ? null : "Windows did not forget it.", "wifi"); } })));
        }
        var known = w.Networks.Where(n => n.Saved && !n.Connected).ToList();
        if (known.Count > 0)
        {
            y = Section(g, a, y, "Known Networks");
            y = Group(g, a, y, known.Select(n => NetRow(n)).ToArray());
        }
        var others = w.Networks.Where(n => !n.Saved && !n.Connected).ToList();
        y = Section(g, a, y, "Other Networks");
        if (others.Count == 0) { y = Wait(g, a, y, "No other networks found nearby"); }
        else { y = Group(g, a, y, others.Select(n => NetRow(n)).ToArray()); }
        var away = w.Known.Where(p => !w.Networks.Any(n => n.Profile == p)).ToList();
        if (away.Count > 0)
        {
            y = Section(g, a, y, "Saved, Not Nearby");
            y = Group(g, a, y, away.Select(p => Entry(Gray, "\uE701", p, null, "Forget\u2026", () =>
            {
                if (Sure("Forget \"" + p + "\"?", "This PC stops joining it by itself.", "Forget")) { Work("Forgetting\u2026", () => Wifi.Forget(p) ? null : "Windows did not forget it.", "wifi"); }
            })).ToArray());
        }
        return y;
    }

    Row NetRow(Wifi.Network n)
    {
        return Entry(n.Saved ? Blue : Gray, WifiGlyph(n.Signal), n.Ssid, Wifi.Security(n) + (n.Saved ? ", saved" : ""), null, () => JoinWifi(n));
    }

    void JoinWifi(Wifi.Network n)
    {
        if (n.Enterprise) { Say("\"" + n.Ssid + "\" needs a company sign-in (user name and certificate), which JanOS cannot set up."); return; }
        string key = null;
        if (Wifi.NeedsPassword(n))
        {
            key = AskBox.Run(this, scale, Blue, "\uE701", "Join \"" + n.Ssid + "\"", "This Wi-Fi network needs a password.", "Join", "Cancel", 2);
            if (key == null) { return; }
        }
        Work("Joining \"" + n.Ssid + "\"\u2026", () => Wifi.Join(n, key), "wifi");
    }

    // ---- Bluetooth
    int BluetoothPage(Graphics g, Rectangle a, int y)
    {
        if (!Loaded("bt")) { Data("bt", () => (object)Bluetooth.On()); return Wait(g, a, y, "Asking Bluetooth\u2026"); }
        object o;
        lock (cache) { o = cache["bt"]; }
        if (o == null)
        {
            return Group(g, a, y, new[] { Tiled(Info("Bluetooth", "This PC has no Bluetooth, or it is turned off in the PC's own setup (BIOS)."), Blue, "\uE702") });
        }
        bool on = (bool)o;
        y = Group(g, a, y, new[] { Tiled(Toggle("Bluetooth", on ? "Devices you connected before join by themselves" : null, on, v =>
            Work(v ? "Turning Bluetooth on\u2026" : "Turning Bluetooth off\u2026", () => Bluetooth.SetOn(v) ? null : "Windows did not turn Bluetooth " + (v ? "on." : "off."), "bt", "bt-mine")), Blue, "\uE702") });
        if (!on) { return y; }
        var mine = Data("bt-mine", () => Bluetooth.Paired()) as List<Bluetooth.Device>;
        y = Section(g, a, y, "My Devices");
        if (mine == null) { y = Wait(g, a, y, "Looking\u2026"); }
        else if (mine.Count == 0) { y = Wait(g, a, y, "No devices yet. Find one below."); }
        else
        {
            y = Group(g, a, y, mine.Select(d => Entry(d.Connected ? Blue : Gray, Bluetooth.Glyph(d), d.Name, null, d.Connected ? "Connected" : "Not Connected", () =>
            {
                var r = new Rectangle(mouse.X, mouse.Y, 1, S(10));
                Pop(r, "Remove\u2026", (Action)(() =>
                {
                    if (Sure("Remove \"" + d.Name + "\"?", "It is no longer connected to this PC. To use it again, connect it from Nearby Devices.", "Remove")) { Work("Removing " + d.Name + "\u2026", () => Bluetooth.Forget(d), "bt-mine"); }
                }));
            })).ToArray());
        }
        y = Section(g, a, y, "Nearby Devices");
        var near = Loaded("bt-near") ? Data("bt-near", null) as List<Bluetooth.Device> : null;
        if (near == null)
        {
            y = Group(g, a, y, new[] { Action("Find devices", "Put the device in pairing mode first", "Search", () =>
            {
                lock (cache) { cache.Remove("bt-near"); }
                Work("Looking for devices\u2026", () => { var l = Bluetooth.Nearby(10); lock (cache) { cache["bt-near"] = l; } return null; });
            }) });
        }
        else if (near.Count == 0) { y = Group(g, a, y, new[] { Action("No devices found", "Put the device in pairing mode, then search again", "Search", () => Forget("bt-near")) }); }
        else
        {
            y = Group(g, a, y, near.Select(d => Entry(Gray, Bluetooth.Glyph(d), d.Name, null, "Connect", () =>
                Work("Connecting to " + d.Name + "\u2026", () => Bluetooth.Pair(d, (kind, pin) => (string)Invoke(new Func<string>(() =>
                    kind == "enter" ? AskBox.Run(this, scale, Blue, "\uE702", "Connect " + d.Name, "Type the PIN for " + d.Name + ".", "Connect", "Cancel", 1)
                    : AskBox.Run(this, scale, Blue, "\uE702", "Connect " + d.Name, (kind == "match" ? "Does " + d.Name + " show this PIN?\n\n" : "Type this PIN on " + d.Name + ":\n\n") + pin, kind == "match" ? "Connect" : "OK", kind == "match" ? "Cancel" : null, 0)))),
                    "bt-mine", "bt-near"))).ToArray());
        }
        return y;
    }

    // ---- Network
    class Adapter { public string Name, Kind, Status, Ip, Gateway, Dns, Mac; public long Speed; public bool Up, Wifi; }

    static List<Adapter> Adapters()
    {
        var list = new List<Adapter>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) { continue; }
            string d = (ni.Description + " " + ni.Name).ToLowerInvariant();
            if (d.Contains("hyper-v") || d.Contains("vethernet") || d.Contains("wsl") || d.Contains("pseudo") || d.Contains("kernel debug") || d.Contains("wi-fi direct")) { continue; }
            var ad = new Adapter { Name = ni.Name, Up = ni.OperationalStatus == OperationalStatus.Up, Speed = ni.Speed, Wifi = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 };
            ad.Kind = ad.Wifi ? "Wi-Fi" : d.Contains("bluetooth") ? "Bluetooth" : (d.Contains("vpn") || d.Contains("tap-") || d.Contains("wireguard") || d.Contains("tailscale") || d.Contains("zerotier")) ? "VPN" : d.Contains("virtualbox") ? "VirtualBox" : d.Contains("vmware") ? "VMware" : "Ethernet";
            ad.Status = ad.Up ? "Connected" : "Not Connected";
            try
            {
                var ip = ni.GetIPProperties();
                ad.Ip = string.Join(", ", ip.UnicastAddresses.Where(u => u.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(u => u.Address.ToString()).ToArray());
                ad.Gateway = string.Join(", ", ip.GatewayAddresses.Select(x => x.Address.ToString()).Where(x => x != "0.0.0.0").ToArray());
                ad.Dns = string.Join(", ", ip.DnsAddresses.Where(x => x.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(x => x.ToString()).ToArray());
                var mac = ni.GetPhysicalAddress().GetAddressBytes();
                ad.Mac = string.Join(":", mac.Select(b => b.ToString("X2")).ToArray());
            }
            catch (Exception) { }
            list.Add(ad);
        }
        return list.OrderByDescending(x => x.Up).ThenBy(x => x.Kind == "Wi-Fi" ? 0 : x.Kind == "Ethernet" ? 1 : 2).ToList();
    }

    int NetworkPage(Graphics g, Rectangle a, int y)
    {
        var list = Data("net", () => Adapters()) as List<Adapter>;
        if (list == null) { return Wait(g, a, y, "Reading the network\u2026"); }
        y = Group(g, a, y, list.Select(n => Entry(n.Up ? (n.Kind == "VPN" ? Indigo : Green) : Gray, n.Wifi ? "\uE701" : n.Kind == "VPN" ? "\uE705" : n.Kind == "Bluetooth" ? "\uE702" : "\uE839",
            n.Kind == n.Name ? n.Name : n.Kind + " (" + n.Name + ")", n.Status, n.Up ? n.Ip : null, () =>
            {
                var text = "Status: " + n.Status + (n.Ip != null && n.Ip.Length > 0 ? "\nIP address: " + n.Ip : "") + (n.Gateway != null && n.Gateway.Length > 0 ? "\nRouter: " + n.Gateway : "")
                    + (n.Dns != null && n.Dns.Length > 0 ? "\nDNS: " + n.Dns : "") + (n.Speed > 0 && n.Up ? "\nSpeed: " + (n.Speed / 1000000) + " Mbit/s" : "") + (n.Mac != null && n.Mac.Length > 0 ? "\nHardware address: " + n.Mac : "");
                if (n.Wifi) { if (AskBox.Run(this, scale, Blue, "\uE701", n.Name, text, "Wi-Fi Networks\u2026", "Close", 0) != null) { Go("wifi"); } }
                else { AskBox.Run(this, scale, Green, "\uE839", n.Name, text, "OK", null, 0); }
            })).ToArray());
        bool proxy = Reg.GetInt(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", "ProxyEnable", 0) != 0;
        y = Group(g, a, y, new[] {
            Tiled(Fact("Firewall", Privacy.FirewallOn() ? "On" : "Off"), Red, "\uE72E"),
            Tiled(Fact("Proxy", proxy ? Convert.ToString(Reg.Get(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", "ProxyServer", "On")) : "Off"), Gray, "\uE774") });
        return y;
    }

    // ---- Battery
    int BatteryPage(Graphics g, Rectangle a, int y)
    {
        var ps = SystemInformation.PowerStatus;
        if (Power.HasBattery)
        {
            var card = new Rectangle(a.X, y, a.Width, S(110));
            Fill(g, card);
            int pct = (int)Math.Round(ps.BatteryLifePercent * 100);
            bool plugged = ps.PowerLineStatus == PowerLineStatus.Online;
            var body = new Rectangle(card.X + S(22), card.Y + S(32), S(84), S(44));
            using (var p = new Pen(Dim, S(2.5f))) using (var path = Theme.Round(body, S(10))) { g.DrawPath(p, path); }
            using (var b = new SolidBrush(Dim)) { g.FillRectangle(b, body.Right + S(3), body.Y + S(14), S(5), S(16)); }
            var fillR = new Rectangle(body.X + S(5), body.Y + S(5), Math.Max(S(4), (body.Width - S(10)) * pct / 100), body.Height - S(10));
            using (var b = new SolidBrush(pct <= 20 && !plugged ? Red : Green)) using (var path = Theme.Round(fillR, S(6))) { g.FillPath(b, path); }
            DrawText(g, pct + "%", head, Ink, new Rectangle(body.Right + S(26), card.Y + S(20), S(200), S(40)));
            string left = Power.TimeLeft();
            string state = plugged ? (pct >= 99 ? "Fully charged" : "Charging, on power adapter") : (left != null ? left + " left on battery" : "On battery");
            DrawText(g, state, font, Dim, new Rectangle(body.Right + S(28), card.Y + S(62), card.Width - S(200), S(24)));
            y = card.Bottom + S(16);
        }
        else { y = Group(g, a, y, new[] { Tiled(Info("Power", "This PC has no battery: it runs on its power adapter."), Green, "\uE83F") }); }
        string[] modes = { "Low Power", "Automatic", "High Power" };
        Guid[] ids = { Power.Efficiency, Power.Balanced, Power.Performance };
        Guid mode = Power.Mode();
        int sel = Array.IndexOf(ids, mode);
        var rows = new List<Row> { Choice("Power Mode", Power.OnBalancedPlan ? "Low Power saves battery; High Power is fastest" : "Windows uses this only with its Balanced power plan", modes, sel < 0 ? 1 : sel, i =>
        {
            if (!Power.SetMode(ids[i])) { Say("Windows did not change the power mode."); }
        }) };
        if (Power.HasBattery)
        {
            int at = Power.Read(Power.SaverGroup, Power.SaverAt, true);
            int[] levels = { 0, 10, 20, 30, 50, 100 };
            string[] names = { "Never", "At 10% battery", "At 20% battery", "At 30% battery", "At 50% battery", "Always on battery" };
            int i0 = Array.IndexOf(levels, at);
            rows.Add(Choice("Energy Saver", "Fewer background tasks and a dimmer screen", names, i0 < 0 ? 2 : i0, i =>
            {
                if (!Power.Write(Power.SaverGroup, Power.SaverAt, true, levels[i])) { Say("Windows did not change Energy Saver."); }
            }));
        }
        y = Group(g, a, y, rows.ToArray());
        y = Section(g, a, y, "Speed and Memory");
        bool tuned = Program.StateHas("Optimize", "true");
        string then = Program.StateValue("OptimizeStart");
        y = Group(g, a, y, new[] {
            Toggle("Optimize this PC", then != null && tuned ? "Before: " + then : "Quicker menus and sign-in, fewer things in the background; off puts everything back", tuned, on => Program.RunHidden("optimize " + (on ? "on" : "off"), (code, text) => Ui(Invalidate))),
            Toggle("App Nap", AppNap.Count > 0 ? "Apps napping now: " + AppNap.Count : "Minimized apps that play no sound use less processor and memory", AppNap.On, on => { Prefs.Set("app_nap", on ? "1" : "0"); AppNap.Follow(); }),
            Link(Gray, "\uE7E8", "Apps that open at sign-in", null, () => Go("loginitems")) });
        y = Section(g, a, y, "When Inactive");
        var t = new List<Row>();
        if (Power.HasBattery)
        {
            t.Add(Timer("Turn display off on battery after", Power.Video, Power.VideoIdle, true));
            t.Add(Timer("Sleep on battery after", Power.SleepGroup, Power.SleepIdle, true));
        }
        t.Add(Timer(Power.HasBattery ? "Turn display off on power adapter after" : "Turn display off after", Power.Video, Power.VideoIdle, false));
        t.Add(Timer(Power.HasBattery ? "Sleep on power adapter after" : "Sleep after", Power.SleepGroup, Power.SleepIdle, false));
        return Group(g, a, y, t.ToArray());
    }

    // ---- Sound
    int SoundPage(Graphics g, Rectangle a, int y)
    {
        int vol = Sound.Volume(true);
        bool muted = Sound.Muted(true);
        if (vol >= 0)
        {
            y = Section(g, a, y, "Output");
            y = Group(g, a, y, new[] {
                Slider("out", "Output volume", muted ? 0 : vol, 0, 100, v => Sound.SetVolume(true, v), null, "\uE992", "\uE995"),
                Toggle("Mute", null, muted, m => Sound.SetMuted(true, m)) });
        }
        var outs = Data("sound-out", () => Sound.Devices(true)) as List<Sound.Device>;
        if (outs != null && outs.Count > 0) { y = Group(g, a, y, outs.Select(d => Check(d.Name, d.Default, () => Work("Switching\u2026", () => Sound.SetDefault(d.Id) ? null : "Windows did not switch to " + d.Name + ".", "sound-out"))).ToArray()); }
        else if (vol < 0) { y = Wait(g, a, y, outs == null ? "Looking for speakers\u2026" : "No speakers or headphones found"); }
        int inVol = Sound.Volume(false);
        y = Section(g, a, y, "Input");
        if (inVol >= 0)
        {
            bool inMuted = Sound.Muted(false);
            y = Group(g, a, y, new[] {
                Slider("in", "Input volume", inVol, 0, 100, v => Sound.SetVolume(false, v), null, "\uE720", "\uE720"),
                Toggle("Mute microphone", null, inMuted, m => Sound.SetMuted(false, m)) });
        }
        var ins = Data("sound-in", () => Sound.Devices(false)) as List<Sound.Device>;
        if (ins != null && ins.Count > 0) { y = Group(g, a, y, ins.Select(d => Check(d.Name, d.Default, () => Work("Switching\u2026", () => Sound.SetDefault(d.Id) ? null : "Windows did not switch to " + d.Name + ".", "sound-in"))).ToArray()); }
        else if (inVol < 0) { y = Wait(g, a, y, ins == null ? "Looking for microphones\u2026" : "No microphone found"); }
        y = Section(g, a, y, "Sound Effects");
        return Group(g, a, y, new[] {
            Toggle("Play sound for notifications", null, Notify.Global("NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND"), on => Notify.SetGlobal("NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND", on)) });
    }

    // ---- Displays
    int displayShown;
    int DisplaysPage(Graphics g, Rectangle a, int y)
    {
        var screens = Screen.AllScreens.OrderByDescending(s => s.Primary).ToArray();
        var card = new Rectangle(a.X, y, a.Width, S(190));
        Fill(g, card);
        int each = Math.Min(S(220), (card.Width - S(40)) / screens.Length);
        for (int i = 0; i < screens.Length; i++)
        {
            var sc = screens[i];
            var mode = Screens.Current(sc.DeviceName);
            int mw = each - S(30), mh = mw * Math.Max(1, mode.dmPelsHeight) / Math.Max(1, mode.dmPelsWidth);
            var mon = new Rectangle(card.X + (card.Width - each * screens.Length) / 2 + i * each + S(15), card.Y + S(20), mw, Math.Min(mh, S(110)));
            using (var path = Theme.Round(mon, S(8))) using (var b = new LinearGradientBrush(mon, Color.FromArgb(70, 130, 230), Color.FromArgb(160, 110, 220), LinearGradientMode.ForwardDiagonal)) { g.FillPath(b, path); }
            using (var p = new Pen(Theme.Dark ? Color.FromArgb(90, 90, 96) : Color.FromArgb(40, 40, 44), S(4))) using (var path = Theme.Round(mon, S(8))) { g.DrawPath(p, path); }
            DrawText(g, (sc.Primary ? "Main display" : "Display " + (i + 1)), bold, Ink, new Rectangle(mon.X - S(10), mon.Bottom + S(10), mon.Width + S(20), S(22)), true);
            DrawText(g, mode.dmPelsWidth + " \u00D7 " + mode.dmPelsHeight + ", " + Screens.ScalePercent(sc) + "%", small, Dim, new Rectangle(mon.X - S(20), mon.Bottom + S(32), mon.Width + S(40), S(20)), true);
        }
        y = card.Bottom + S(16);
        if (!Loaded("bright")) { Data("bright", () => (object)Screens.Brightness()); }
        object bo;
        lock (cache) { cache.TryGetValue("bright", out bo); }
        int bright = bo == null ? -1 : (int)bo;
        if (bright >= 0)
        {
            y = Group(g, a, y, new[] { Slider("bright", "Brightness", bright, 0, 100, v => Screens.SetBrightnessSoon(v), v => { lock (cache) { cache["bright"] = v; } }, "\uE706", "\uE706") });
        }
        if (screens.Length > 1 || Displays.Pretending)
        {
            y = Group(g, a, y, new[] {
                Tiled(Choice("Use the displays to", "Mirror shows the same on all of them", new[] { "Extend the desktop", "Mirror" }, Displays.Arrangement() == 2 ? 1 : 0, k => { if (!Displays.Arrange(k == 1)) { Say("Windows did not change the displays."); } }), Blue, "\uE7F4"),
                Toggle("Menu bar on every display", null, Prefs.Get("menubar_all", "1") != "0", v => Prefs.Set("menubar_all", v ? "1" : "0")),
                Toggle("Dock moves to the display you use", "Hold the pointer at the edge of a display for a moment", Prefs.Get("dock_follow", "1") != "0", v => Prefs.Set("dock_follow", v ? "1" : "0")),
                Link(Gray, "\uE8CB", "Order and main display", "Windows", () => Apps.Open("ms-settings:display")) });
        }
        else if (Displays.Arrangement() == 2) { y = Group(g, a, y, new[] { Tiled(Action("The displays show the same", null, "Extend the desktop", () => { if (!Displays.Arrange(false)) { Say("Windows did not change the displays."); } }), Blue, "\uE7F4") }); }
        // resolution and refresh rate of the display chosen here (the main one at first)
        displayShown = Math.Min(displayShown, screens.Length - 1);
        var main = screens[displayShown];
        var cur = Screens.Current(main.DeviceName);
        var modes = Data("modes", () => Screens.Modes(main.DeviceName)) as List<Screens.DEVMODE>;
        var rows = new List<Row>();
        if (screens.Length > 1) { rows.Add(Choice("Display", null, screens.Select((s, k) => s.Primary ? "Main display" : "Display " + (k + 1)).ToArray(), displayShown, k => { displayShown = k; Forget("modes"); })); }
        if (modes != null && modes.Count > 0)
        {
            var sizes = modes.Select(m => new Size(m.dmPelsWidth, m.dmPelsHeight)).Distinct().OrderByDescending(s => s.Width * s.Height).ToList();
            int si = sizes.IndexOf(new Size(cur.dmPelsWidth, cur.dmPelsHeight));
            rows.Add(Choice("Resolution", sizes.Count > 0 && si == 0 ? "The display's own resolution: the sharpest" : "Lower is larger, and less sharp",
                sizes.Select((s, k) => s.Width + " \u00D7 " + s.Height + (k == 0 ? " (best)" : "")).ToArray(), si, k =>
                {
                    var pick = modes.Where(m => m.dmPelsWidth == sizes[k].Width && m.dmPelsHeight == sizes[k].Height).OrderByDescending(m => m.dmDisplayFrequency == cur.dmDisplayFrequency).ThenByDescending(m => m.dmDisplayFrequency).First();
                    ChangeMode(main.DeviceName, cur, pick);
                }));
            var rates = modes.Where(m => m.dmPelsWidth == cur.dmPelsWidth && m.dmPelsHeight == cur.dmPelsHeight).Select(m => m.dmDisplayFrequency).Distinct().OrderByDescending(f => f).ToList();
            if (rates.Count > 1)
            {
                rows.Add(Choice("Refresh rate", null, rates.Select(f => f + " Hz").ToArray(), rates.IndexOf(cur.dmDisplayFrequency), k =>
                {
                    var pick = modes.First(m => m.dmPelsWidth == cur.dmPelsWidth && m.dmPelsHeight == cur.dmPelsHeight && m.dmDisplayFrequency == rates[k]);
                    ChangeMode(main.DeviceName, cur, pick);
                }));
            }
        }
        rows.Add(Fact("Scale", Screens.ScalePercent(main) + "%"));
        y = Group(g, a, y, rows.ToArray());
        // Night Shift
        y = Section(g, a, y, "Night Shift");
        string ns = Prefs.Get("nightshift", "off").ToLowerInvariant();
        string[] nsNames = { "Off", "On", "From 10 PM to 7 AM" };
        string[] nsValues = { "off", "on", "schedule" };
        int nsi = Math.Max(0, Array.IndexOf(nsValues, ns));
        y = Group(g, a, y, new[] {
            Tiled(Choice("Night Shift", "Warmer colors at night are easier on the eyes", nsNames, nsi, k => Prefs.Set("nightshift", nsValues[k])), Indigo, "\uE708"),
            Slider("warmth", "Color temperature", Prefs.GetInt("nightshift_warmth", 50, 0, 100), 0, 100, v => Screens.Warm(v), v =>
            {
                Prefs.Set("nightshift_warmth", v.ToString(CultureInfo.InvariantCulture));
                Screens.Warm(Screens.NightShiftNow() ? v : 0);
            }, "\uE706", "\uE708") });
        return Note(g, a, y, "Dragging Color temperature shows it for a moment. JanOS Desktop keeps Night Shift on while it runs. Scale (text and app size) is changed by Windows only after you sign out, so JanOS shows it here without changing it.");
    }

    void ChangeMode(string device, Screens.DEVMODE was, Screens.DEVMODE to)
    {
        int r = Screens.Apply(device, to);
        if (r != 0) { Say(r == 1 ? "Windows changes this after a restart." : "The display did not take this setting (" + r + ")."); Forget("modes"); return; }
        Forget("modes");
        if (AskBox.Run(this, scale, Blue, "\uE7F8", "Keep this display setting?", "It goes back by itself if you do not answer.", "Keep", "Go Back", 0, 15) == null)
        {
            Screens.Apply(device, was);
            Forget("modes");
        }
    }

    // ---- Wallpaper
    static readonly string[] FitNames = { "Fill Screen", "Fit to Screen", "Stretch to Fill Screen", "Center" };
    static readonly string[] FitValues = { "10", "6", "2", "0" };
    static readonly Color[] Plain = { Color.FromArgb(28, 28, 30), Color.FromArgb(60, 60, 67), Color.FromArgb(0, 95, 184), Color.FromArgb(48, 120, 110), Color.FromArgb(120, 80, 170), Color.FromArgb(190, 70, 90), Color.FromArgb(200, 130, 60), Color.FromArgb(230, 230, 235) };

    int WallpaperPage(Graphics g, Rectangle a, int y)
    {
        string cur = Backdrop.Current();
        string style = Backdrop.Style();
        var card = new Rectangle(a.X, y, a.Width, S(170));
        Fill(g, card);
        var pv = new Rectangle(card.X + S(18), card.Y + S(18), S(214), S(134));
        var tb = cur.Length > 0 && File.Exists(cur) ? Backdrop.Thumb(cur, () => Ui(Invalidate)) : null;
        using (var path = Theme.Round(pv, S(10)))
        {
            var clip = g.Clip;
            g.SetClip(path, CombineMode.Intersect);
            if (tb != null) { g.DrawImage(tb, pv); }
            else { using (var b = new SolidBrush(ColorTranslator.FromWin32(Native.GetSysColor(1)))) { g.FillRectangle(b, pv); } }
            g.Clip = clip;
        }
        DrawText(g, cur.Length > 0 ? Path.GetFileNameWithoutExtension(cur) : "Color", bold, Ink, new Rectangle(pv.Right + S(20), card.Y + S(22), card.Width - pv.Width - S(60), S(24)));
        DrawText(g, cur.Length > 0 ? Path.GetDirectoryName(cur) : "A plain color", small, Dim, new Rectangle(pv.Right + S(20), card.Y + S(46), card.Width - pv.Width - S(60), S(20)));
        int fi = Math.Max(0, Array.IndexOf(FitValues, style));
        var fitBtn = Button(g, card.Right - S(18), card.Y + S(84), FitNames[fi] + "  \u2195", cur.Length > 0, false);
        if (cur.Length > 0)
        {
            var row = new Row { Kind = 5, Options = FitNames, Selected = fi, Pick = k => Work("Changing the wallpaper\u2026", () => Backdrop.Set(cur, FitValues[k]) ? null : "Windows did not change the wallpaper.") };
            Hot(fitBtn, () => PopChoice(row, fitBtn));
        }
        var add = Button(g, card.Right - S(18), card.Y + S(124), "Add Photo\u2026", true, true);
        Hot(add, () =>
        {
            using (var d = new OpenFileDialog { Title = "Choose a wallpaper", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.heic;*.avif|All files|*.*", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) })
            {
                if (d.ShowDialog(this) == DialogResult.OK) { string f = d.FileName; Work("Changing the wallpaper\u2026", () => Backdrop.Set(f, style) ? null : "Windows did not take this picture."); }
            }
        });
        y = card.Bottom + S(16);
        y = Section(g, a, y, "Colors");
        var cc = new Rectangle(a.X, y, a.Width, S(70));
        Fill(g, cc);
        for (int i = 0; i < Plain.Length; i++)
        {
            var dot = new Rectangle(cc.X + S(20) + i * S(52), cc.Y + S(17), S(36), S(36));
            using (var b = new SolidBrush(Plain[i])) { g.FillEllipse(b, dot); }
            using (var p = new Pen(Color.FromArgb(40, 0, 0, 0))) { g.DrawEllipse(p, dot); }
            var c = Plain[i];
            Hot(dot, () => Work("Changing the wallpaper\u2026", () => Backdrop.SetColor(c) ? null : "Windows did not change the color."));
        }
        y = cc.Bottom + S(16);
        var pics = Data("pics", () => Backdrop.Pictures()) as List<string>;
        y = Section(g, a, y, "Pictures");
        if (pics == null) { return Wait(g, a, y, "Finding pictures\u2026"); }
        if (pics.Count == 0) { return Wait(g, a, y, "No pictures found. Use Add Photo."); }
        int cols = 4, gap = S(14);
        int tw = (a.Width - gap * (cols - 1)) / cols, th = tw * 10 / 16;
        for (int i = 0; i < pics.Count; i++)
        {
            var r = new Rectangle(a.X + (i % cols) * (tw + gap), y + (i / cols) * (th + gap), tw, th);
            if (r.Bottom < -S(200) || r.Top > ClientSize.Height + S(200)) { continue; }
            var t = Backdrop.Thumb(pics[i], () => Ui(Invalidate));
            using (var path = Theme.Round(r, S(10)))
            {
                if (t != null) { var clip = g.Clip; g.SetClip(path, CombineMode.Intersect); g.DrawImage(t, r); g.Clip = clip; }
                else { using (var b = new SolidBrush(Card)) { g.FillPath(b, path); } }
                bool sel = pics[i].Equals(cur, StringComparison.OrdinalIgnoreCase);
                if (sel || Over(r)) { using (var p = new Pen(sel ? Theme.Accent : Color.FromArgb(120, Theme.Accent), S(3))) { g.DrawPath(p, path); } }
            }
            string f = pics[i];
            Hot(r, () => Work("Changing the wallpaper\u2026", () => Backdrop.Set(f, style) ? null : "Windows did not take this picture."));
        }
        return y + ((pics.Count + cols - 1) / cols) * (th + gap) + S(4);
    }

    // ---- Notifications and Focus
    int NotificationsPage(Graphics g, Rectangle a, int y)
    {
        y = Group(g, a, y, new[] {
            Tiled(Toggle("Allow notifications", Notify.FocusOn ? "Focus is on: notifications come back when it ends" : "Banners from apps and Windows", Notify.Allowed || Notify.FocusOn, on =>
            {
                if (Notify.FocusOn) { Notify.EndFocus(); }
                Notify.Allow(on);
            }), Red, "\uEA8F"),
            Toggle("JanOS banners like on a Mac", "JanOS's own notices slide in at the top right; off: Windows shows them", Banner.On, on => Prefs.Set("banners", on ? "1" : "0")),
            Toggle("Show on the lock screen", null, Notify.Global("NOC_GLOBAL_SETTING_ALLOW_TOASTS_ABOVE_LOCK"), on => Notify.SetGlobal("NOC_GLOBAL_SETTING_ALLOW_TOASTS_ABOVE_LOCK", on)),
            Toggle("Play sound for notifications", null, Notify.Global("NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND"), on => Notify.SetGlobal("NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND", on)) });
        y = Section(g, a, y, "Application Notifications");
        var apps = Data("notify-apps", () =>
        {
            if (AppIndex.Apps.Count == 0) { var done = new ManualResetEvent(false); Action ok = () => done.Set(); AppIndex.Loaded += ok; AppIndex.Refresh(); done.WaitOne(15000); AppIndex.Loaded -= ok; }
            return Notify.List();
        }) as List<Notify.App>;
        if (apps == null) { y = Wait(g, a, y, "Reading the apps\u2026"); }
        else if (apps.Count == 0) { y = Wait(g, a, y, "No app has shown a notification yet"); }
        else { y = Group(g, a, y, apps.Select(p => Toggle(p.Name, null, p.On, on => { Notify.SetApp(p.Id, on); Forget("notify-apps"); })).ToArray()); }

        // Notification Center's widgets
        y = Section(g, a, y, "Widgets");
        var shown = NotificationCenter.Widgets();
        var rows = new List<Row>();
        for (int i = 0; i < NotificationCenter.WidgetKeys.Length; i++)
        {
            string key = NotificationCenter.WidgetKeys[i];
            rows.Add(Toggle(NotificationCenter.WidgetNames[i], null, shown.Contains(key), on =>
            {
                var now = NotificationCenter.Widgets();
                now.Remove(key);
                if (on) { now.Add(key); }
                Prefs.Set("widgets", now.Count == 0 ? "none" : string.Join(",", now));
            }));
        }
        y = Group(g, a, y, rows.ToArray());
        string place = Weather.Place;
        y = Group(g, a, y, new[] {
            Entry(Blue, "\uE706", "Weather city", "For the Weather widget", place ?? "None", () =>
            {
                string city = AskBox.Run(this, scale, Blue, "\uE706", "Weather city", "Type a city. JanOS sends its name once to Open-Meteo to find it, then only its coordinates.", "Find", "Cancel", 1);
                if (city == null) { return; }
                if (city.Trim().Length == 0) { Prefs.Set("weather_place", ""); return; }
                Work("Finding " + city.Trim() + "\u2026", () =>
                {
                    string found = Weather.Find(city);
                    if (found == null) { return "Open-Meteo knows no city called \u201C" + city.Trim() + "\u201D."; }
                    Ui(() => Prefs.Set("weather_place", found));
                    return null;
                });
            }) });
        return Note(g, a, y, "Notification Center opens from the clock in the menu bar. It keeps JanOS's own notices (timers, JanOS Protect, updates). Windows lets only Store apps read other apps' notifications, so those stay in Windows' list (Windows+N). Weather comes from Open-Meteo, only when a city is set.");
    }

    static readonly string[] FocusModes = { "Do Not Disturb", "Sleep", "Work", "Personal", "Gaming" };
    static readonly string[] FocusGlyphs = { "\uE708", "\uE708", "\uE821", "\uE77B", "\uE7FC" };
    static readonly Color[] FocusTiles = { Color.FromArgb(88, 86, 214), Color.FromArgb(48, 176, 199), Color.FromArgb(0, 122, 255), Color.FromArgb(175, 82, 222), Color.FromArgb(52, 199, 89) };

    int FocusPage(Graphics g, Rectangle a, int y)
    {
        y = Header(g, a, y, Indigo, "\uE708", "Focus", "Silences notification banners and their sounds while you work, sleep or play. They wait in Windows' notification list.");
        string now = Prefs.Get("focus_mode", "Do Not Disturb");
        bool on = Notify.FocusOn;
        DateTime until = Notify.FocusUntil();
        var rows = new List<Row>();
        for (int i = 0; i < FocusModes.Length; i++)
        {
            string m = FocusModes[i];
            bool thisOn = on && now == m;
            rows.Add(Tiled(Toggle(m, thisOn ? (until == DateTime.MaxValue ? "On" : "On until " + until.ToString("t", CultureInfo.CurrentCulture)) : null, thisOn, v =>
            {
                if (v) { Prefs.Set("focus_mode", m); Notify.StartFocus(null); } else { Notify.EndFocus(); }
            }), FocusTiles[i], FocusGlyphs[i]));
        }
        y = Group(g, a, y, rows.ToArray());
        y = Section(g, a, y, "Turn On For");
        DateTime evening = DateTime.Today.AddHours(19), morning = DateTime.Today.AddDays(DateTime.Now.Hour < 7 ? 0 : 1).AddHours(7);
        y = Group(g, a, y, new[] {
            Entry(Indigo, "\uE823", "1 hour", null, null, () => Notify.StartFocus(TimeSpan.FromHours(1))),
            Entry(Indigo, "\uE823", DateTime.Now < evening ? "Until this evening" : "Until tomorrow morning", (DateTime.Now < evening ? evening : morning).ToString("t", CultureInfo.CurrentCulture), null, () => Notify.StartFocus((DateTime.Now < evening ? evening : morning) - DateTime.Now)),
            Entry(Indigo, "\uE823", "Until I turn it off", null, null, () => Notify.StartFocus(null)) });
        y = Section(g, a, y, "Schedule");
        return Group(g, a, y, new[] {
            Tiled(Toggle("Sleep from 10 PM to 7 AM", "Sleep Focus turns on and off by itself", Prefs.Get("focus_sleep", "0") == "1", v => Prefs.Set("focus_sleep", v ? "1" : "0")), FocusTiles[1], "\uE708") });
    }

    // ---- Privacy & Security
    static readonly string[][] Senses = { new[] { "location", "Location Services", "\uE81D" }, new[] { "webcam", "Camera", "\uE722" }, new[] { "microphone", "Microphone", "\uE720" } };

    int PrivacyPage(Graphics g, Rectangle a, int y)
    {
        foreach (var s in Senses)
        {
            string what = s[0], name = s[1];
            bool device = Privacy.DeviceOff(what);
            var uses = Data("priv-" + what, () => Privacy.Recent(what)) as List<Privacy.Use>;
            string sub = device ? "Off for every account on this PC (an administrator turned it off)" : (uses != null && uses.Any(u => u.Now) ? "In use now by " + string.Join(", ", uses.Where(u => u.Now).Select(u => u.Name).ToArray()) : "Apps ask before they use it");
            var rows = new List<Row> { Tiled(Toggle(name, sub, !device && Privacy.Allowed(what), v => { if (!device) { Privacy.Allow(what, v); Forget("priv-" + what); } }), Blue, s[2]) };
            if (uses != null) { rows.AddRange(uses.Take(4).Select(u => Fact("    " + u.Name, u.Now ? "Now" : Ago(u.When)))); }
            y = Group(g, a, y, rows.ToArray());
        }
        y = Section(g, a, y, "Security");
        var def = Data("defender", () => Privacy.Defender()) as Dictionary<string, object>;
        var sec = new List<Row>();
        if (def != null)
        {
            bool rt = def.ContainsKey("RealTimeProtectionEnabled") && true.Equals(def["RealTimeProtectionEnabled"]);
            sec.Add(Tiled(Fact("Microsoft Defender", rt ? "Real-time protection on" : "Real-time protection OFF"), rt ? Green : Red, "\uEA18"));
            object up;
            if (def.TryGetValue("AntivirusSignatureLastUpdated", out up) && up != null) { sec.Add(Fact("    Security intelligence", WmiDate(up))); }
        }
        else if (!Loaded("defender")) { sec.Add(Fact("Microsoft Defender", "Asking\u2026")); }
        else { sec.Add(Fact("Microsoft Defender", "Windows did not say (another antivirus may be in charge)")); }
        bool fw = Privacy.FirewallOn();
        sec.Add(Tiled(Fact("Firewall", fw ? "On" : "Off"), fw ? Green : Red, "\uE72E"));
        sec.Add(Link(Green, "\uEA18", "JanOS Protect", null, () => Go("protect")));
        sec.Add(Link(Gray, "\uE72E", "Lock Screen", null, () => Go("lockscreen")));
        return Group(g, a, y, sec.ToArray());
    }

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) { return "Just now"; }
        if (d.TotalHours < 1) { return (int)d.TotalMinutes + " min ago"; }
        if (t.Date == DateTime.Today) { return "Today, " + t.ToString("t", CultureInfo.CurrentCulture); }
        if (t.Date == DateTime.Today.AddDays(-1)) { return "Yesterday"; }
        return t.ToString("d", CultureInfo.CurrentCulture);
    }

    static string WmiDate(object v)
    {
        try { var t = System.Management.ManagementDateTimeConverter.ToDateTime(Convert.ToString(v)); return Ago(t); } catch (Exception) { return Convert.ToString(v); }
    }

    // ---- Lock Screen
    bool KnowsPin()
    {
        if (!LockData.HasPin) { return true; }
        string p = AskBox.Run(this, scale, Blue, "\uE785", "Enter your PIN", "The PIN of JanOS's lock screen.", "Continue", "Cancel", 2);
        if (p == null) { return false; }
        if (LockData.Check(p.Trim())) { return true; }
        Say("That is not the PIN.");
        return false;
    }

    bool NewPin()
    {
        string p = AskBox.Run(this, scale, Blue, "\uE785", "Choose a PIN", "4 to 12 digits, for JanOS's lock screen. Do not use your bank card's or Windows PIN.", "Continue", "Cancel", 2);
        if (p == null) { return false; }
        string weak = LockData.Weak(p.Trim());
        if (weak != null) { Say(weak); return false; }
        string again = AskBox.Run(this, scale, Blue, "\uE785", "Enter it again", "To be sure it is the one you meant.", "Save PIN", "Cancel", 2);
        if (again == null) { return false; }
        if (again.Trim() != p.Trim()) { Say("The two PINs are not the same."); return false; }
        if (!LockData.SetPin(p.Trim())) { Say("The PIN could not be saved."); return false; }
        Locker.Choices();
        Invalidate();
        return true;
    }

    void SetUpFace()
    {
        if (!KnowsPin()) { return; }
        if (FaceModel.Has) { if (FaceSheet.Run(this, scale)) { Prefs.Set("lock_face", "1"); } Invalidate(); return; }
        if (AskBox.Run(this, scale, Blue, "\uE722", "Download what recognizes faces?", "Two files of the OpenCV project from GitHub, " + FaceModel.SizeText + ", once. They run on this PC only; your pictures are not sent anywhere or kept.", "Download", "Cancel", 0) == null) { return; }
        string err = null;
        Work("Downloading\u2026", () => { err = FaceModel.Download(n => { working = "Downloading\u2026 " + n + "%"; Ui(Invalidate); }); if (err == null) { Ui(() => { if (FaceSheet.Run(this, scale)) { Prefs.Set("lock_face", "1"); } Invalidate(); }); } return err; });
    }

    int LockPage(Graphics g, Rectangle a, int y)
    {
        y = Group(g, a, y, new[] { Tiled(Action("Lock Screen", Locker.Ready ? "JanOS's lock screen; Windows+L is Windows' own" : "Windows+L does it too", "Lock Now", Locker.Now), Gray, "\uE72E") });
        // JanOS's own lock screen
        y = Section(g, a, y, "JanOS Lock Screen");
        LockData.Load();
        var own = new List<Row> { Tiled(Toggle("Lock with a PIN, fingerprint or your face", "The Lock buttons, menu and hot corners then show JanOS's lock screen", Locker.Ready, v =>
        {
            if (v && !LockData.HasPin && !NewPin()) { return; }
            if (!v && !KnowsPin()) { return; }
            Prefs.Set("lock_janos", v ? "1" : "0");
        }), Blue, "\uE785") };
        if (LockData.HasPin)
        {
            own.Add(Action("PIN", LockData.Digits + " digits. Forgotten? Sign in to Windows and it is removed", "Change\u2026", () => { if (KnowsPin()) { NewPin(); } }));
            own.Add(Action("Forgot the PIN", "Locks Windows; after you sign in, the PIN and face are removed", "Reset\u2026", () =>
            {
                if (AskBox.Run(this, scale, Blue, "\uE785", "Remove the PIN and face?", "Windows locks now. When you sign in, JanOS's PIN and face are removed and its lock screen is off.", "Lock and Reset", "Cancel", 0) != null) { Locker.Forget(); }
            }));
            var hello = Data("lockreaders", () => new[] { Finger.Reader(), Finger.Added(), FaceEngine.Built && FaceCamera.There() }) as bool[];
            if (hello == null) { own.Add(Fact("Fingerprint and camera", "Looking\u2026")); }
            else
            {
                if (!hello[0]) { own.Add(Fact("Fingerprint", "No reader")); }
                else if (hello[1]) { own.Add(Toggle("Fingerprint", "The fingers added in Windows' sign-in options", Locker.UseFinger, v => Prefs.Set("lock_finger", v ? "1" : "0"))); }
                else { own.Add(Action("Fingerprint", "Add a finger in Windows first; JanOS uses the same ones", "Add\u2026", () => { Apps.Open("ms-settings:signinoptions"); LockWindow.Forget(); Forget("lockreaders"); })); }
                if (!hello[2]) { own.Add(Fact("Face", "No camera")); }
                else if (!LockData.HasFace || !FaceModel.Has) { own.Add(Action("Face", "The camera learns your face; no picture is kept", "Set Up\u2026", SetUpFace)); }
                else
                {
                    own.Add(Toggle("Face", null, Locker.UseFace, v => Prefs.Set("lock_face", v ? "1" : "0")));
                    own.Add(Toggle("Turn your head to unlock", "Keeps a photo of you from opening it", Locker.TurnHead, v => { if (v || KnowsPin()) { Prefs.Set("lock_turn", v ? "1" : "0"); } }));
                    own.Add(Action("Your face", null, "Remove", () => { LockData.SetFaces(new List<float[]>(), 0.5f, 1); FaceModel.Remove(); Invalidate(); }));
                }
            }
            if (Locker.Ready)
            {
                int[] waits = { 0, 1, 2, 3, 5, 10, 15, 30, 60 };
                own.Add(Choice("Lock when inactive", "Not while a video or call is on", waits.Select(m => m == 0 ? "Never" : m == 60 ? "1 hour" : m + (m == 1 ? " minute" : " minutes")).ToArray(), Math.Max(0, Array.IndexOf(waits, Locker.Minutes)), k => { Prefs.Set("lock_idle", waits[k].ToString(CultureInfo.InvariantCulture)); Locker.Choices(); }));
            }
        }
        y = Group(g, a, y, own.ToArray());
        y = Note(g, a, y, "This keeps others off your desktop while you are away for a moment. It is not as strong as Windows' lock: use Windows+L where strangers can reach the PC. After five wrong PINs, or if anything interferes, Windows' own lock takes over, so your Windows account needs a password or PIN of its own. A normal camera is easier to fool than an infrared one.");
        int[] saver = { 0, 60, 120, 300, 600, 1200, 1800, 3600 };
        bool active = Access.ScreenSaverOn;
        int secs = active ? Access.ScreenSaverWait : 0;
        int si = Array.IndexOf(saver, secs);
        var rows = new List<Row> { Choice("Start Screen Saver when inactive", null, saver.Select(WaitText).ToArray(), si < 0 ? 0 : si, k => { if (!Access.SetScreenSaver(saver[k])) { Say("Windows did not change the screen saver."); } }) };
        if (active) { rows.Add(Toggle("Require password when the screen saver starts", null, Access.ScreenSaverSecure, v => Access.SetScreenSaverSecure(v))); }
        if (Power.HasBattery) { rows.Add(Timer("Turn display off on battery when inactive", Power.Video, Power.VideoIdle, true)); }
        rows.Add(Timer(Power.HasBattery ? "Turn display off on power adapter when inactive" : "Turn display off when inactive", Power.Video, Power.VideoIdle, false));
        int lockAc = Power.Read(Power.NoGroup, Power.LockOnWake, false);
        if (lockAc >= 0)
        {
            rows.Add(Choice("Require password after waking", null, new[] { "Immediately", "Never" }, lockAc == 0 ? 1 : 0, k =>
            {
                bool ok = Power.Write(Power.NoGroup, Power.LockOnWake, false, k == 0 ? 1 : 0) && (!Power.HasBattery || Power.Write(Power.NoGroup, Power.LockOnWake, true, k == 0 ? 1 : 0));
                if (!ok) { Say("Windows lets only an administrator change this. Use Windows' sign-in options."); }
            }));
        }
        y = Group(g, a, y, rows.ToArray());
        y = Section(g, a, y, "Password");
        y = Group(g, a, y, new[] { Link(Gray, "\uE8D7", "Password, PIN, face and fingerprint", "Windows", () => Apps.Open("ms-settings:signinoptions")) });
        return Note(g, a, y, "Windows' own password, PIN and Windows Hello stay in Windows' secure screens. JanOS never sees or keeps them.");
    }

    // ---- Users & Accounts
    int UsersPage(Graphics g, Rectangle a, int y)
    {
        var card = new Rectangle(a.X, y, a.Width, S(110));
        Fill(g, card);
        var av = new Rectangle(card.X + S(22), card.Y + S(19), S(72), S(72));
        DrawAvatar(g, av);
        DrawText(g, ThisPC.FullName(), head, Ink, new Rectangle(av.Right + S(20), card.Y + S(22), card.Width - S(140), S(36)));
        DrawText(g, (ThisPC.IsAdmin() ? "Administrator" : "Standard user") + ", signed in as " + Environment.UserDomainName + "\\" + Environment.UserName, font, Dim, new Rectangle(av.Right + S(20), card.Y + S(62), card.Width - S(140), S(24)));
        y = card.Bottom + S(16);
        y = Group(g, a, y, new[] {
            Link(Blue, "\uE77B", "Name, picture and account", "Windows", () => Apps.Open("ms-settings:yourinfo")),
            Link(Gray, "\uE8D7", "Password, PIN, face and fingerprint", "Windows", () => Apps.Open("ms-settings:signinoptions")),
            Link(Gray, "\uE72E", "Lock Screen", null, () => Go("lockscreen")) });
        y = Section(g, a, y, "Other Users on This PC");
        var others = Data("users", () => ThisPC.OtherUsers()) as List<string>;
        if (others == null) { y = Wait(g, a, y, "Reading the accounts\u2026"); }
        else if (others.Count == 0) { y = Wait(g, a, y, "No other accounts"); }
        else { y = Group(g, a, y, others.Select(o => Tiled(Info(o, null), Gray, "\uE77B")).ToArray()); }
        y = Group(g, a, y, new[] { Link(Gray, "\uE710", "Add or remove users", "Windows", () => Apps.Open("ms-settings:otherusers")) });
        return Note(g, a, y, "Accounts and passwords are changed in Windows' own screens, which need your password or an administrator.");
    }

    void DrawAvatar(Graphics g, Rectangle av)
    {
        var pic = ThisPC.PictureImage();
        if (pic != null)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(av);
                var clip = g.Clip;
                g.SetClip(path, CombineMode.Intersect);
                g.DrawImage(pic, av);
                g.Clip = clip;
            }
            return;
        }
        string name = Environment.UserName;
        using (var b = new LinearGradientBrush(av, Color.FromArgb(120, 170, 255), Color.FromArgb(40, 100, 220), LinearGradientMode.ForwardDiagonal)) { g.FillEllipse(b, av); }
        using (var f = new Font("Segoe UI Semibold", av.Height * 0.42f, GraphicsUnit.Pixel))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.DrawString(name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "J", f, Brushes.White, av, fmt);
        }
    }

    // ---- General's pages: About, Storage, Date & Time, Language & Region, Login Items
    int AboutPage(Graphics g, Rectangle a, int y)
    {
        var card = new Rectangle(a.X, y, a.Width, S(200));
        Fill(g, card);
        var pc = new Rectangle(card.X + (card.Width - S(150)) / 2, card.Y + S(26), S(150), S(92));
        using (var path = Theme.Round(pc, S(10))) using (var b = new LinearGradientBrush(pc, Color.FromArgb(80, 140, 240), Color.FromArgb(190, 120, 220), LinearGradientMode.ForwardDiagonal)) { g.FillPath(b, path); }
        using (var p = new Pen(Theme.Dark ? Color.FromArgb(110, 110, 116) : Color.FromArgb(50, 50, 54), S(5))) using (var path = Theme.Round(pc, S(10))) { g.DrawPath(p, path); }
        using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(110, 110, 116) : Color.FromArgb(70, 70, 74))) { g.FillRectangle(b, pc.X - S(14), pc.Bottom + S(2), pc.Width + S(28), S(7)); }
        string model = ThisPC.Model().Length > 0 ? ThisPC.Model() : Environment.MachineName;
        DrawText(g, model, model.Length > 34 ? title : head, Ink, new Rectangle(card.X, pc.Bottom + S(18), card.Width, S(40)), true);
        DrawText(g, ThisPC.WindowsName() + " with JanOS " + Program.JanOSVersion() + " Golden Gate", font, Dim, new Rectangle(card.X, pc.Bottom + S(56), card.Width, S(22)), true);
        y = card.Bottom + S(16);
        string gpu = Data("gpu", () => ThisPC.Wmi("Win32_VideoController", "Name")) as string;
        string serial = Data("serial", () => ThisPC.Wmi("Win32_BIOS", "SerialNumber")) as string;
        y = Group(g, a, y, new[] {
            Fact("Name", Environment.MachineName),
            Fact("Processor", ThisPC.Processor()),
            Fact("Graphics", gpu ?? "\u2026"),
            Fact("Memory", ThisPC.Installed() + ", " + ThisPC.MemoryLoad() + "% in use"),
            Fact("Serial number", serial ?? "\u2026"),
            Fact("Windows", ThisPC.Version()),
            Fact("Up since", (DateTime.Now - ThisPC.Uptime()).ToString("g", CultureInfo.CurrentCulture)) });
        return Group(g, a, y, new[] { Link(Gray, "\uEDA2", "Storage", null, () => Go("storage")), Link(Gray, "\uE895", "Software Update", null, () => Go("update")) });
    }

    class Usage { public long Trash, Downloads, Temp; }

    static long FolderSize(string dir, int max)
    {
        long n = 0;
        int seen = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try { n += f.Length; } catch (Exception) { }
                if (++seen > max) { break; }
            }
        }
        catch (Exception) { }
        return n;
    }

    static long TrashBytes()
    {
        string root = Path.GetPathRoot(Environment.SystemDirectory);
        if (IntPtr.Size == 8) { var i = new Native.RBINFO64 { cbSize = Marshal.SizeOf(typeof(Native.RBINFO64)) }; return Native.SHQueryRecycleBin64(null, ref i) == 0 ? i.Size : 0; }
        var j = new Native.RBINFO32 { cbSize = Marshal.SizeOf(typeof(Native.RBINFO32)) };
        return Native.SHQueryRecycleBin32(null, ref j) == 0 ? j.Size : 0;
    }

    int StoragePage(Graphics g, Rectangle a, int y)
    {
        foreach (var d in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed || x.DriveType == DriveType.Removable))
        {
            long total, free;
            string label;
            try { if (!d.IsReady) { continue; } total = d.TotalSize; free = d.AvailableFreeSpace; label = d.VolumeLabel; } catch (Exception) { continue; }
            var card = new Rectangle(a.X, y, a.Width, S(104));
            Fill(g, card);
            string name = (label.Length > 0 ? label : (d.DriveType == DriveType.Removable ? "USB drive" : "Local Disk")) + " (" + d.Name.TrimEnd('\\') + ")";
            DrawText(g, name, bold, Ink, new Rectangle(card.X + S(18), card.Y + S(14), card.Width / 2, S(24)));
            DrawText(g, ThisPC.Size(free) + " free of " + ThisPC.Size(total), font, Dim, new Rectangle(card.X + card.Width / 2, card.Y + S(14), card.Width / 2 - S(18), S(24)));
            var bar = new Rectangle(card.X + S(18), card.Y + S(50), card.Width - S(36), S(22));
            using (var path = Theme.Round(bar, S(6))) using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(70, 70, 76) : Color.FromArgb(222, 222, 228))) { g.FillPath(b, path); }
            int used = (int)Math.Round((total - free) * (double)bar.Width / Math.Max(1, total));
            double share = (total - free) / (double)Math.Max(1, total);
            using (var path = Theme.Round(new Rectangle(bar.X, bar.Y, Math.Max(S(8), used), bar.Height), S(6))) using (var b = new SolidBrush(share > 0.9 ? Red : share > 0.75 ? Orange : Blue)) { g.FillPath(b, path); }
            DrawText(g, Math.Round(share * 100) + "% used", small, Dim, new Rectangle(bar.X, bar.Bottom + S(4), bar.Width, S(20)));
            y = card.Bottom + S(16);
        }
        y = Section(g, a, y, "Recommendations");
        var u = Data("usage", () => new Usage
        {
            Trash = TrashBytes(),
            Downloads = FolderSize(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), 200000),
            Temp = FolderSize(Path.GetTempPath(), 200000)
        }) as Usage;
        if (u == null) { return Wait(g, a, y, "Measuring\u2026"); }
        return Group(g, a, y, new[] {
            Tiled(Action("Trash", ThisPC.Size(u.Trash) + ". Deleted files wait here until it is emptied", "Empty Trash\u2026", () =>
            {
                if (Sure("Empty the Trash?", "Its files are deleted for good. This cannot be undone.", "Empty Trash")) { Work("Emptying the Trash\u2026", () => { Native.SHEmptyRecycleBin(Handle, null, 7); return null; }, "usage"); }
            }), Gray, "\uE74D"),
            Tiled(Action("Temporary files", ThisPC.Size(u.Temp) + " in your temporary folder", "Clean Up\u2026", () =>
            {
                if (Sure("Clean up temporary files?", "Files apps left in your temporary folder more than a day ago are deleted. Files in use stay.", "Clean Up")) { Work("Cleaning up\u2026", () => CleanTemp(), "usage"); }
            }), Orange, "\uE7C3"),
            Tiled(Action("Downloads", ThisPC.Size(u.Downloads) + ". Look for old installers and files you do not need", "Open", () => Apps.Open(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"))), Blue, "\uE896") });
    }

    static string CleanTemp()
    {
        long freed = 0;
        int files = 0;
        var cut = DateTime.Now.AddDays(-1);
        var dir = new DirectoryInfo(Path.GetTempPath());
        foreach (var f in dir.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            try { if (f.LastWriteTime < cut) { long n = f.Length; f.Delete(); freed += n; files++; } } catch (Exception) { }
        }
        foreach (var d in dir.EnumerateDirectories("*", SearchOption.AllDirectories).OrderByDescending(x => x.FullName.Length))
        {
            try { if (!d.EnumerateFileSystemInfos().Any()) { d.Delete(); } } catch (Exception) { }
        }
        Log.Write("temporary files: " + files + " deleted, " + freed + " bytes");
        return "Deleted " + files + " old temporary files: " + ThisPC.Size(freed) + " freed.";
    }

    static readonly string[] Days = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };

    int DateTimePage(Graphics g, Rectangle a, int y)
    {
        var now = DateTime.Now;
        y = Group(g, a, y, new[] { Tiled(Fact("Date and time", now.ToString("D", CultureInfo.CurrentCulture) + ", " + now.ToString("t", CultureInfo.CurrentCulture)), Blue, "\uEC92") });
        var zones = TimeZoneInfo.GetSystemTimeZones().ToList();
        var local = TimeZoneInfo.Local;
        int zi = zones.FindIndex(z => z.Id == local.Id);
        bool auto = Convert.ToString(Reg.Machine(@"SYSTEM\CurrentControlSet\Services\W32Time\Parameters", "Type", "")).Equals("NTP", StringComparison.OrdinalIgnoreCase);
        y = Group(g, a, y, new[] {
            Fact("Set time automatically", auto ? "On (from the internet)" : "Off"),
            Choice("Time zone", null, zones.Select(z => z.DisplayName).ToArray(), zi, k =>
            {
                string id = zones[k].Id;
                Work("Changing the time zone\u2026", () =>
                {
                    var p = Process.Start(new ProcessStartInfo("tzutil.exe", "/s \"" + id + "\"") { CreateNoWindow = true, UseShellExecute = false });
                    p.WaitForExit(10000);
                    TimeZoneInfo.ClearCachedData();
                    return p.ExitCode == 0 ? null : "Windows did not change the time zone.";
                });
            }),
            Toggle("24-hour time", "In the menu bar and in apps", ThisPC.Clock24, v => { ThisPC.SetClock24(v); Program.LocaleChanged(); }),
            Choice("First day of week", null, Days, ThisPC.FirstDay, k => { ThisPC.SetFirstDay(k); Program.LocaleChanged(); }) });
        return y;
    }

    int LanguagePage(Graphics g, Rectangle a, int y)
    {
        var ui = CultureInfo.CurrentUICulture;
        var fmt = CultureInfo.CurrentCulture;
        string region = "";
        try { region = new RegionInfo(fmt.Name).DisplayName; } catch (Exception) { }
        y = Group(g, a, y, new[] {
            Tiled(Fact("Language of Windows", ui.NativeName), Blue, "\uE774"),
            Fact("Region", region),
            Fact("Formats", fmt.NativeName),
            Fact("Example", DateTime.Now.ToString("D", fmt) + ", " + DateTime.Now.ToString("t", fmt) + ", " + 1234567.89.ToString("N2", fmt)) });
        y = Section(g, a, y, "Input Sources");
        y = Group(g, a, y, InputLanguage.InstalledInputLanguages.Cast<InputLanguage>().Select(l => Fact(l.Culture.NativeName, l.LayoutName)).ToArray());
        y = Group(g, a, y, new[] { Link(Blue, "\uE774", "Add a language", "Windows", () => Apps.Open("ms-settings:regionlanguage")) });
        return Note(g, a, y, "New languages are downloaded and installed by Windows.");
    }

    int LoginItemsPage(Graphics g, Rectangle a, int y)
    {
        var items = Data("login", () => ThisPC.LoginItems()) as List<ThisPC.Startup>;
        y = Section(g, a, y, "Open at Login");
        if (items == null) { return Wait(g, a, y, "Reading\u2026"); }
        if (items.Count == 0) { y = Wait(g, a, y, "Nothing opens at login"); }
        else
        {
            y = Group(g, a, y, items.Select(s => s.Mine ? Toggle(s.Name, Short(s.Command), s.On, v => { ThisPC.SetLoginItem(s, v); Forget("login"); })
                : Fact(s.Name, (s.On ? "On" : "Off") + ", for every account")).ToArray());
        }
        y = Group(g, a, y, new[] { Action("Add an app", "It opens each time you sign in", "Add\u2026", () =>
        {
            using (var d = new OpenFileDialog { Title = "Choose an app to open at login", Filter = "Apps and shortcuts|*.exe;*.lnk|All files|*.*", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                if (d.ShowDialog(this) != DialogResult.OK) { return; }
                Reg.Set(@"Software\Microsoft\Windows\CurrentVersion\Run", Path.GetFileNameWithoutExtension(d.FileName), "\"" + d.FileName + "\"", RegistryValueKind.String);
                Forget("login");
            }
        }) });
        return Note(g, a, y, "Turning an app off here stops it from opening at login, the way Task Manager does; the app stays installed. Items for every account need an administrator to change.");
    }

    static string Short(string s) { s = (s ?? "").Trim(); return s.Length > 70 ? s.Substring(0, 67) + "\u2026" : s; }

    // ---- Accessibility, Keyboard, Mouse
    int AccessibilityPage(Graphics g, Rectangle a, int y)
    {
        y = Section(g, a, y, "Vision");
        y = Group(g, a, y, new[] {
            Tiled(Toggle("Zoom", "Windows+Plus zooms in, Windows+Esc stops", Access.Running("Magnify"), v => { if (v) { Apps.Open("magnify.exe"); } else { Apps.Keys(0x5B, 0x1B); } Thread.Sleep(400); }), Blue, "\uE71E"),
            Tiled(Toggle("Screen reader (Narrator)", "Reads what is on the screen aloud; Windows+Ctrl+Enter", Access.Running("Narrator"), v => { Apps.Keys(0x5B, 0x11, 0x0D); Thread.Sleep(600); }), Blue, "\uE7F5"),
            Tiled(Toggle("Increase contrast", "Windows' high-contrast colors", Access.HighContrast, v => { if (!Access.SetHighContrast(v)) { Say("Windows did not change the contrast."); } }), Black, "\uE793"),
            Tiled(Toggle("Reduce motion", "Fewer animations in windows and menus", Access.ReduceMotion, v => Access.SetReduceMotion(v)), Gray, "\uE7B3") });
        y = Section(g, a, y, "Motor");
        y = Group(g, a, y, new[] {
            Tiled(Toggle("Sticky Keys", "Press Shift, Ctrl, Alt or Windows one at a time for shortcuts", Access.StickyKeys, v => Access.SetStickyKeys(v)), Blue, "\uE765"),
            Tiled(Toggle("On-screen keyboard", null, Access.Running("osk"), v =>
            {
                if (v) { Apps.Open("osk.exe"); }
                else { foreach (var p in Process.GetProcessesByName("osk")) { try { p.CloseMainWindow(); } catch (Exception) { } } }
                Thread.Sleep(500);
            }), Blue, "\uE765"),
            Tiled(Toggle("Show pointer location with Ctrl", "Press Ctrl to see where the pointer is", Access.PointerFinder, v => Access.SetPointerFinder(v)), Blue, "\uE7C9") });
        y = Section(g, a, y, "Pointer Control");
        return Group(g, a, y, new[] {
            Toggle("Control-click opens the right-click menu", "In every app, as on a Mac", Desk.CtrlClick, v => Prefs.Set("ctrl_click", v ? "1" : "0")),
            Link(Gray, "\uEFA5", "Trackpad", null, () => Go("trackpad")), Link(Gray, "\uE962", "Mouse", null, () => Go("mouse")), Link(Gray, "\uE765", "Keyboard", null, () => Go("keyboard")) });
    }

    int KeyboardPage(Graphics g, Rectangle a, int y)
    {
        y = Group(g, a, y, new[] {
            Slider("repeat", "Key repeat rate", Access.KeyRepeat, 0, 31, null, v => Access.SetKeyRepeat(v), "\uE916", "\uE916"),
            Slider("delay", "Delay until repeat", 3 - Access.KeyDelay, 0, 3, null, v => Access.SetKeyDelay(3 - v), "\uE916", "\uE916"),
            Toggle("Sticky Keys", null, Access.StickyKeys, v => Access.SetStickyKeys(v)) });
        y = Section(g, a, y, "Keyboard Shortcuts");
        y = Group(g, a, y, new[] {
            Fact("Apps", "Windows"), Fact("Overview", "Windows+Tab"), Fact("Files", "Windows+E"),
            Fact("Search or Ask", "Alt+Space"), Fact("Lock screen", "Windows+L"), Fact("Screenshot", "Windows+Shift+S"),
            Fact("Show the desktop", "Windows+D"), Fact("Switch apps", "Alt+Tab"), Fact("Close a window", "Alt+F4") });
        return Group(g, a, y, new[] { Link(Blue, "\uE774", "Input sources", null, () => Go("language")) });
    }

    int MousePage(Graphics g, Rectangle a, int y)
    {
        int[] lines = { 1, 2, 3, 5, 7, 10 };
        int li = Array.IndexOf(lines, Access.ScrollLines);
        return Group(g, a, y, new[] {
            Slider("mouse", "Tracking speed", Access.MouseSpeed, 1, 20, null, v => Access.SetMouseSpeed(v), "\uE962", "\uE962"),
            Slider("dbl", "Double-click speed", 900 - Access.DoubleClick, 0, 700, null, v => Access.SetDoubleClick(900 - v), "\uE962", "\uE962"),
            Choice("Scrolling speed", "Lines moved by each notch of the wheel", lines.Select(n => n + (n == 1 ? " line" : " lines")).ToArray(), li < 0 ? 2 : li, k => Access.SetScrollLines(lines[k])),
            Toggle("Use the right button as the main button", null, Access.SwapButtons, v => Access.SetSwapButtons(v)),
            Toggle("Show pointer location with Ctrl", null, Access.PointerFinder, v => Access.SetPointerFinder(v)) });
    }

    int TrackpadPage(Graphics g, Rectangle a, int y)
    {
        if (!Touchpad.There)
        {
            y = Group(g, a, y, new[] { Link(Gray, "\uEFA5", "Touchpad in Windows Settings", null, () => Apps.Open("ms-settings:devices-touchpad")) });
            return Note(g, a, y, "Windows did not tell JanOS about a precision touchpad here. It does on Windows 11 24H2 and newer.");
        }
        bool two = Touchpad.Get(Touchpad.TwoFingerTap), corner = Touchpad.Get(Touchpad.Corner);
        y = Section(g, a, y, "Point & Click");
        y = Group(g, a, y, new[] {
            Slider("tpspeed", "Tracking speed", Touchpad.Speed, 1, 20, null, v => Touchpad.Speed = v, "\uE962", "\uE962"),
            Choice("Touch", "How light a touch counts", new[] { "Lightest", "Light", "Medium", "Firm" }, Touchpad.Touch, k => Touchpad.Touch = k),
            Choice("Secondary click", "Opens the right-click menu", new[] { "Off", "Tap with Two Fingers", "Click in Bottom Right Corner", "Both" }, (two ? 1 : 0) + (corner ? 2 : 0),
                k => { Touchpad.Set(Touchpad.TwoFingerTap, (k & 1) != 0); Touchpad.Set(Touchpad.Corner, (k & 2) != 0); }),
            Toggle("Tap to click", "Tap with one finger", Touchpad.Get(Touchpad.Taps), v => Touchpad.Set(Touchpad.Taps, v)),
            Toggle("Tap twice and drag", "To select or move things", Touchpad.Get(Touchpad.TapDrag), v => Touchpad.Set(Touchpad.TapDrag, v)) });
        y = Section(g, a, y, "Scroll & Zoom");
        y = Group(g, a, y, new[] {
            Toggle("Scroll with two fingers", null, Touchpad.Get(Touchpad.Scroll), v => Touchpad.Set(Touchpad.Scroll, v)),
            Toggle("Natural scrolling", "What is on the screen follows your fingers", !Touchpad.Get(Touchpad.Reversed), v => Touchpad.Set(Touchpad.Reversed, !v)),
            Toggle("Zoom in or out", "Pinch with two fingers", Touchpad.Get(Touchpad.Zoom), v => Touchpad.Set(Touchpad.Zoom, v)) });
        y = Section(g, a, y, "Pointer Control");
        return Group(g, a, y, new[] {
            Toggle("Keep the trackpad on with a mouse", null, Touchpad.Get(Touchpad.WithMouse), v => Touchpad.Set(Touchpad.WithMouse, v)),
            Link(Gray, "\uEFA5", "More Gestures", "Windows Settings", () => Apps.Open("ms-settings:devices-touchpad")),
            Link(Black, "\uE8FD", "Right-Click Menus", null, () => Go("menus")) });
    }

    int MenusPage(Graphics g, Rectangle a, int y)
    {
        y = Section(g, a, y, "Opening Them");
        y = Group(g, a, y, new[] {
            Toggle("JanOS menu on the desktop", "Shift with a right click shows Windows' own menu", Desk.On, v => Prefs.Set("desk_menu", v ? "1" : "0")),
            Toggle("Control-click opens the menu", "In every app. Control-click then no longer chooses several files", Desk.CtrlClick, v => Prefs.Set("ctrl_click", v ? "1" : "0")),
            Fact("With the keyboard", "Shift+F10, or the Menu key"),
            Link(Gray, "\uEFA5", "Secondary click on the trackpad", null, () => Go("trackpad")) });
        Func<string, string, string, Row> T = (t, sub, part) => Toggle(t, sub, FileMenu.Shows(part), v => FileMenu.Show(part, v));
        y = Section(g, a, y, "Show in the Menu");
        y = Group(g, a, y, new[] {
#if !NOMEDIA
            T("Share", "Windows' share sheet: mail, nearby PCs, apps", "share"),
#endif
            T("Tags", "Seven colors, also in the sidebar of Files", "tags"),
            T("Copy To and Move To", null, "copyto"),
            T("Common", "Copy Path, Cut, Hide, Delete Immediately", "common"),
            T("Launch With", "Terminal, Notepad, code editors", "launch"),
            T("Screen Capture", "On the desktop", "capture") });
        y = Section(g, a, y, "Quick Actions");
        return Group(g, a, y, new[] {
            T("Rotate Left and Right", "Pictures; the file itself is turned", "rotate"),
            T("Markup", "Opens the picture in Paint", "markup"),
            T("Create PDF", "From one picture or several", "pdf"),
            T("Convert Image", "To JPEG, PNG or TIFF", "convert") });
    }

    int Header(Graphics g, Rectangle a, int y, Color tile, string glyph, string t, string text)
    {
        var card = new Rectangle(a.X, y, a.Width, S(232));
        Fill(g, card);
        Glyphs.Tile(g, new Rectangle(card.X + (card.Width - S(84)) / 2, card.Y + S(28), S(84), S(84)), tile, glyph);
        DrawText(g, t, head, Ink, new Rectangle(card.X, card.Y + S(124), card.Width, S(40)), true);
        TextRenderer.DrawText(g, text, big, new Rectangle(card.X + S(40), card.Y + S(168), card.Width - S(80), S(48)), Dim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
        return card.Bottom + S(16);
    }

    void Fill(Graphics g, Rectangle r)
    {
        using (var path = Theme.Round(r, S(14)))
        using (var b = new SolidBrush(Card))
        using (var p = new Pen(Theme.Dark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(10, 0, 0, 0)))
        {
            g.FillPath(b, path);
            g.DrawPath(p, path);
        }
    }

    void DrawText(Graphics g, string t, Font f, Color c, Rectangle r, bool center = false)
    {
        TextRenderer.DrawText(g, t, f, r, c, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | (center ? TextFormatFlags.HorizontalCenter : 0));
    }

    // a rounded button, its right edge at x; the button's rectangle
    Rectangle Button(Graphics g, int right, int y, string t, bool on, bool primary)
    {
        int w = TextRenderer.MeasureText(t, font).Width + S(32);
        var r = new Rectangle(right - w, y, w, S(34));
        Color back = primary ? Theme.Accent : (Theme.Dark ? Color.FromArgb(70, 70, 76) : Color.FromArgb(226, 226, 230));
        if (Over(r) && on) { back = primary ? Glyphs.Lighter(back, 0.12f) : (Theme.Dark ? Color.FromArgb(84, 84, 90) : Color.FromArgb(214, 214, 220)); }
        using (var path = Theme.Round(r, S(9))) using (var b = new SolidBrush(back)) { g.FillPath(b, path); }
        DrawText(g, t, font, primary ? Color.White : (on ? Ink : Dim), r, true);
        return r;
    }

    void DrawSwitch(Graphics g, Rectangle r, bool on, string key = null)
    {
        double v = key == null ? (on ? 1 : 0) : Motions.To("sw:" + page + ":" + key, on ? 1 : 0, 170);
        Color offC = Theme.Dark ? Color.FromArgb(80, 80, 86) : Color.FromArgb(214, 214, 218);
        using (var path = Theme.Round(r, r.Height / 2f))
        using (var b = new SolidBrush(Motion.Blend(offC, Color.FromArgb(52, 199, 89), v))) { g.FillPath(b, path); }
        int k = r.Height - S(4);
        float kx = Motion.Lerp(r.X + S(2), r.Right - k - S(2), v);
        using (var sb = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) { g.FillEllipse(sb, kx, r.Y + S(3), k, k); }
        g.FillEllipse(Brushes.White, kx, r.Y + S(2), k, k);
    }

    void DrawSlider(Graphics g, Rectangle r, int value)
    {
        float cy = r.Y + r.Height / 2f;
        var track = new RectangleF(r.X, cy - S(3), r.Width, S(6));
        using (var path = Theme.Round(track, S(3))) using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(80, 80, 86) : Color.FromArgb(214, 214, 218))) { g.FillPath(b, path); }
        float kx = r.X + r.Width * value / 100f;
        using (var path = Theme.Round(new RectangleF(r.X, cy - S(3), Math.Max(S(6), kx - r.X), S(6)), S(3))) using (var b = new SolidBrush(Theme.Accent)) { g.FillPath(b, path); }
        var knob = new RectangleF(kx - S(14), cy - S(11), S(28), S(22));
        using (var path = Theme.Round(new RectangleF(knob.X, knob.Y + S(1), knob.Width, knob.Height), S(11))) using (var sb = new SolidBrush(Color.FromArgb(50, 0, 0, 0))) { g.FillPath(sb, path); }
        using (var path = Theme.Round(knob, S(11))) { g.FillPath(Brushes.White, path); }
        // the ends: clear and tinted
        using (var p = new Pen(Dim, S(1.4f)))
        {
            g.DrawRectangle(p, r.X - S(30), cy - S(7), S(18), S(14));
        }
        using (var b = new SolidBrush(Dim)) { g.FillRectangle(b, r.Right + S(12), cy - S(7), S(18), S(14)); }
        Hot(new Rectangle(r.X - S(30), r.Y, r.Width + S(60), r.Height), () => { });
    }

    // a picture of a window on a sky, light, dark or half of each (JanOS's own drawing)
    void DrawModeThumb(Graphics g, Rectangle t, int which)
    {
        using (var path = Theme.Round(t, S(9)))
        {
            var clip = g.Clip;
            g.SetClip(path, CombineMode.Intersect);
            for (int half = 0; half < 2; half++)
            {
                bool dark = which == 1 || (which == 2 && half == 1);
                var part = which == 2 ? new Rectangle(t.X + half * t.Width / 2, t.Y, t.Width / 2 + 1, t.Height) : t;
                if (which != 2 && half == 1) { break; }
                using (var sky = new LinearGradientBrush(t, dark ? Color.FromArgb(28, 36, 90) : Color.FromArgb(120, 170, 240), dark ? Color.FromArgb(70, 50, 140) : Color.FromArgb(200, 220, 250), LinearGradientMode.ForwardDiagonal))
                {
                    g.FillRectangle(sky, part);
                }
                var win = new Rectangle(t.X + S(26), t.Y + S(30), t.Width - S(36), t.Height - S(36));
                var winPart = Rectangle.Intersect(win, part);
                using (var b = new SolidBrush(dark ? Color.FromArgb(40, 40, 44) : Color.White)) { g.FillRectangle(b, winPart); }
                using (var b = new SolidBrush(dark ? Color.FromArgb(70, 90, 200) : Color.FromArgb(90, 140, 230))) { g.FillRectangle(b, Rectangle.Intersect(new Rectangle(t.X + S(10), t.Y + S(10), t.Width - S(40), S(10)), part)); }
            }
            Color[] dots = { Color.FromArgb(255, 95, 87), Color.FromArgb(254, 188, 46), Color.FromArgb(40, 200, 64) };
            for (int i = 0; i < 3; i++) { using (var b = new SolidBrush(dots[i])) { g.FillEllipse(b, t.X + S(34) + i * S(11), t.Bottom - S(20), S(7), S(7)); } }
            g.Clip = clip;
        }
        using (var p = new Pen(Color.FromArgb(40, 0, 0, 0))) using (var path = Theme.Round(t, S(9))) { g.DrawPath(p, path); }
    }

    // the glass preview: a landscape drawn by JanOS, with a glass toolbar on it as clear or tinted as the slider says
    void DrawGlassPreview(Graphics g, Rectangle r, int value)
    {
        using (var path = Theme.Round(r, S(14)))
        {
            var clip = g.Clip;
            g.SetClip(path, CombineMode.Intersect);
            using (var sky = new LinearGradientBrush(r, Color.FromArgb(255, 170, 110), Color.FromArgb(110, 140, 220), LinearGradientMode.Vertical)) { g.FillRectangle(sky, r); }
            using (var sun = new SolidBrush(Color.FromArgb(255, 236, 180))) { g.FillEllipse(sun, r.X + r.Width * 0.62f, r.Y + r.Height * 0.36f, S(46), S(46)); }
            using (var hills = new GraphicsPath())
            {
                hills.AddBezier(r.X, r.Y + r.Height * 0.62f, r.X + r.Width * 0.3f, r.Y + r.Height * 0.42f, r.X + r.Width * 0.6f, r.Y + r.Height * 0.8f, r.Right, r.Y + r.Height * 0.55f);
                hills.AddLine(r.Right, r.Y + r.Height * 0.55f, r.Right, r.Bottom);
                hills.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
                hills.CloseFigure();
                using (var b = new LinearGradientBrush(r, Color.FromArgb(60, 110, 90), Color.FromArgb(30, 60, 50), LinearGradientMode.Vertical)) { g.FillPath(b, hills); }
            }
            using (var sea = new SolidBrush(Color.FromArgb(120, 40, 80, 140))) { g.FillRectangle(sea, r.X, r.Y + r.Height * 0.8f, r.Width, r.Height * 0.2f); }
            // the glass toolbar
            int alpha = 50 + value * 190 / 100;
            Color glassColor = Theme.Dark ? Color.FromArgb(alpha, 40, 40, 44) : Color.FromArgb(alpha, 250, 250, 252);
            Color mark = Theme.Dark || value < 35 ? Color.White : Color.FromArgb(40, 40, 44);
            var pills = new[] { new Rectangle(r.X + S(14), r.Y + S(14), S(108), S(44)), new Rectangle(r.X + S(130), r.Y + S(14), S(44), S(44)), new Rectangle(r.X + S(182), r.Y + S(14), r.Width - S(196), S(44)) };
            foreach (var pr in pills)
            {
                using (var pp = Theme.Round(pr, S(22)))
                using (var b = new SolidBrush(glassColor))
                using (var p = new Pen(Color.FromArgb(140, 255, 255, 255)))
                {
                    g.FillPath(b, pp);
                    g.DrawPath(p, pp);
                }
            }
            using (var f = new Font(Glyphs.IconFont, S(17), GraphicsUnit.Pixel))
            using (var b = new SolidBrush(mark))
            {
                g.DrawString("\uE72D", f, b, pills[0].X + S(16), pills[0].Y + S(12));
                g.DrawString("\uE712", f, b, pills[0].X + S(64), pills[0].Y + S(12));
                g.DrawString("\uE8C8", f, b, pills[1].X + S(13), pills[1].Y + S(12));
                g.DrawString("\uE721", f, b, pills[2].X + S(16), pills[2].Y + S(12));
            }
            using (var b = new SolidBrush(mark)) { g.DrawString("Search", big, b, pills[2].X + S(42), pills[2].Y + S(11)); }
            // a caption card
            var cap = new Rectangle(r.X, r.Bottom - S(70), r.Width, S(70));
            using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 220 : 230, Card))) { g.FillRectangle(b, cap); }
            using (var b = new SolidBrush(Ink)) { g.DrawString("Welcome to JanOS", bold, b, cap.X + S(18), cap.Y + S(12)); }
            using (var b = new SolidBrush(Dim)) { g.DrawString("The glass follows the slider below", small, b, cap.X + S(18), cap.Y + S(38)); }
            g.Clip = clip;
        }
    }

    void DrawMulticolor(Graphics g, Rectangle r)
    {
        Color[] cs = { Color.FromArgb(0, 122, 255), Color.FromArgb(175, 82, 222), Color.FromArgb(255, 45, 85), Color.FromArgb(255, 149, 0), Color.FromArgb(255, 204, 0), Color.FromArgb(52, 199, 89) };
        for (int i = 0; i < cs.Length; i++) { using (var b = new SolidBrush(cs[i])) { g.FillPie(b, r, -90 + i * 60, 61); } }
    }

    // runs a janos command without a window, then reads the choices again
    void RunJanOS(string args)
    {
        if (busy.Length > 0) { return; }
        busy = args;
        Cursor = Cursors.WaitCursor;
        Program.RunHidden(args, (code, output) => BeginInvoke(new Action(() =>
        {
            busy = "";
            Cursor = Cursors.Default;
            if (code != 0) { Log.Write("settings: janos " + args + " ended with " + code + ": " + output.Trim()); }
            Theme.Load();
            Invalidate();
        })));
    }
}

// A small JanOS dialog: a message with one or two buttons, a text or password field, or a countdown that answers
// "no" by itself (for display changes). Run returns the text typed (or "" without a field) for OK, null otherwise.
class AskBox : Form
{
    readonly float scale;
    readonly Color tile;
    readonly string glyph, head, text, ok, cancel;
    readonly int input;
    readonly TextBox box;
    readonly Font font, bold, small;
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 1000 };
    Rectangle okRect, cancelRect, showRect;
    int left, textHeight;
    Point mouse = new Point(-1, -1);

    public static string Run(IWin32Window owner, float scale, Color tile, string glyph, string head, string text, string ok, string cancel, int input, int seconds = 0)
    {
        using (var f = new AskBox(scale, tile, glyph, head, text, ok, cancel, input, seconds))
        {
            var r = f.ShowDialog(owner);
            return r == DialogResult.OK ? (f.box != null ? f.box.Text : "") : null;
        }
    }

    int S(float v) { return (int)Math.Round(v * scale); }
    Color Back { get { return Theme.Dark ? Color.FromArgb(44, 44, 48) : Color.FromArgb(246, 246, 248); } }
    Color Ink { get { return Theme.Dark ? Color.FromArgb(240, 240, 242) : Color.FromArgb(28, 28, 30); } }
    Color Dim { get { return Theme.Dark ? Color.FromArgb(160, 160, 166) : Color.FromArgb(110, 110, 116); } }

    AskBox(float scale, Color tile, string glyph, string head, string text, string ok, string cancel, int input, int seconds)
    {
        this.scale = scale; this.tile = tile; this.glyph = glyph; this.head = head; this.text = text; this.ok = ok; this.cancel = cancel; this.input = input;
        left = seconds;
        Text = head;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = Back;
        font = new Font("Segoe UI", S(14), GraphicsUnit.Pixel);
        bold = new Font("Segoe UI Semibold", S(16), GraphicsUnit.Pixel);
        small = new Font("Segoe UI", S(13), GraphicsUnit.Pixel);
        int w = S(420);
        textHeight = TextRenderer.MeasureText(text ?? "", font, new Size(w - S(56), 1000), TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        // the text begins at 110; under it 16 free, the buttons (34) and 20 to the edge
        int h = S(180) + textHeight + (input > 0 ? S(54) : 0) + (input == 2 ? S(30) : 0) + (seconds > 0 ? S(22) : 0);
        ClientSize = new Size(w, h);
        if (input > 0)
        {
            box = new TextBox { BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", S(15), GraphicsUnit.Pixel), UseSystemPasswordChar = input == 2 };
            box.BackColor = Theme.Dark ? Color.FromArgb(30, 30, 33) : Color.White;
            box.ForeColor = Ink;
            box.Bounds = new Rectangle(S(40), S(108) + textHeight + S(12), w - S(80), S(24));
            Controls.Add(box);
        }
        if (seconds > 0)
        {
            tick.Tick += (s, e) => { left--; if (left <= 0) { tick.Stop(); DialogResult = DialogResult.Cancel; } Invalidate(); };
            tick.Start();
        }
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2;
        Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
        int dark = Theme.Dark ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (box != null) { box.Focus(); }
        Native.SetForegroundWindow(Handle);
        // like a sheet: it drops in from a little higher
        if (Owner is SettingsWindow && !Motion.Reduced)
        {
            var end = Location;
            var drop = new Anim(end.Y - S(26));
            drop.Go(end.Y, 200);
            Location = new Point(end.X, end.Y - S(26));
            Motion.Run(() => { if (IsDisposed) { return false; } Location = new Point(end.X, (int)drop.Value); return drop.Moving; });
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && cancel != null) { DialogResult = DialogResult.Cancel; return true; }
        if (keyData == Keys.Enter) { Done(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void Done()
    {
        if (box != null && box.Text.Length == 0) { return; }
        DialogResult = DialogResult.OK;
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); mouse = e.Location; Cursor = okRect.Contains(mouse) || cancelRect.Contains(mouse) || showRect.Contains(mouse) ? Cursors.Hand : Cursors.Default; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) { return; }
        if (okRect.Contains(e.Location)) { Done(); }
        else if (cancelRect.Contains(e.Location)) { DialogResult = DialogResult.Cancel; }
        else if (showRect.Contains(e.Location) && box != null) { box.UseSystemPasswordChar = !box.UseSystemPasswordChar; Invalidate(); }
        else if (e.Y < S(40)) { Native.ReleaseCapture(); Native.SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero); }   // drag by the top
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        int w = ClientSize.Width;
        Glyphs.Tile(g, new Rectangle((w - S(56)) / 2, S(22), S(56), S(56)), tile, glyph);
        TextRenderer.DrawText(g, head, bold, new Rectangle(S(20), S(84), w - S(40), S(24)), Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, text ?? "", font, new Rectangle(S(28), S(110), w - S(56), textHeight), Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        int y = S(110) + textHeight + S(8);
        if (box != null)
        {
            var field = new Rectangle(S(28), y, w - S(56), S(34));
            using (var path = Theme.Round(field, S(8)))
            using (var b = new SolidBrush(box.BackColor))
            using (var p = new Pen(Theme.Accent, S(2)))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            y = field.Bottom + S(10);
            if (input == 2)
            {
                showRect = new Rectangle(S(28), y, S(200), S(22));
                var cb = new Rectangle(showRect.X, showRect.Y + S(3), S(16), S(16));
                bool shown = !box.UseSystemPasswordChar;
                using (var path = Theme.Round(cb, S(4))) using (var b = new SolidBrush(shown ? Theme.Accent : (Theme.Dark ? Color.FromArgb(70, 70, 76) : Color.White))) using (var p = new Pen(Color.FromArgb(70, 0, 0, 0))) { g.FillPath(b, path); g.DrawPath(p, path); }
                if (shown) { using (var p = new Pen(Color.White, S(2))) { g.DrawLines(p, new[] { new Point(cb.X + S(4), cb.Y + S(8)), new Point(cb.X + S(7), cb.Y + S(11)), new Point(cb.X + S(12), cb.Y + S(5)) }); } }
                TextRenderer.DrawText(g, "Show password", small, new Rectangle(cb.Right + S(8), showRect.Y, S(170), showRect.Height), Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                y = showRect.Bottom + S(8);
            }
        }
        if (left > 0)
        {
            TextRenderer.DrawText(g, "Going back in " + left + (left == 1 ? " second" : " seconds"), small, new Rectangle(0, y, w, S(20)), Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            y += S(22);
        }
        int bh = S(34), gap = S(12);
        int bw = cancel != null ? (w - S(56) - gap) / 2 : w - S(56);
        int by = ClientSize.Height - bh - S(20);
        cancelRect = cancel != null ? new Rectangle(S(28), by, bw, bh) : Rectangle.Empty;
        okRect = new Rectangle(cancel != null ? cancelRect.Right + gap : S(28), by, bw, bh);
        if (cancel != null) { Btn(g, cancelRect, cancel, false); }
        Btn(g, okRect, ok, true);
        using (var p = new Pen(Theme.Dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0))) { g.DrawRectangle(p, 0, 0, w - 1, ClientSize.Height - 1); }
    }

    void Btn(Graphics g, Rectangle r, string t, bool primary)
    {
        Color c = primary ? Theme.Accent : (Theme.Dark ? Color.FromArgb(70, 70, 76) : Color.FromArgb(226, 226, 230));
        if (r.Contains(mouse)) { c = Glyphs.Lighter(c, 0.1f); }
        using (var path = Theme.Round(r, S(9))) using (var b = new SolidBrush(c)) { g.FillPath(b, path); }
        TextRenderer.DrawText(g, t, font, r, primary ? Color.White : Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

// ---------------------------------------------------------------- App Nap
// An app whose windows have all been minimized for a minute, and that plays or records no sound, naps: Windows runs it
// on the processor's low-power settings and takes memory from it first when memory runs short. It wakes at once when one
// of its windows comes back. Nothing is closed and no priority is lowered, so downloads and messages go on.
// Left alone: terminals, code and build tools, virtual machines, AI assistants, File Explorer, recorders - work goes on
// there while they are minimized - and apps that manage this themselves. app_nap=0 turns it off.
static class AppNap
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessInformation(IntPtr h, int kind, int[] value, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessInformation(IntPtr h, int kind, int[] value, int size);
    const int MemoryPriority = 0, PowerThrottling = 4;

    static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "explorer", "WindowsTerminal", "OpenConsole", "conhost", "cmd", "powershell", "pwsh", "wsl", "mintty", "alacritty", "putty", "WinSCP", "FileZilla",
        "Code", "Cursor", "devenv", "MSBuild", "rider64", "idea64", "pycharm64", "studio64", "eclipse", "Unity", "UnrealEditor", "blender",
        "VirtualBox", "VirtualBoxVM", "vmware", "vmware-vmx", "vmconnect", "mstsc", "Docker Desktop", "claude", "ChatGPT", "ollama app",
        "obs64", "HandBrake", "CapCut", "Resolve", "Adobe Premiere Pro", "AfterFX", "Zoom", "ms-teams", "Discord", "Taskmgr" };

    class Nap { public string Exe; public Dictionary<uint, int> Was = new Dictionary<uint, int>(); }      // process -> its memory priority from before
    static readonly Dictionary<string, Nap> naps = new Dictionary<string, Nap>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<IntPtr, DateTime> down = new Dictionary<IntPtr, DateTime>();              // minimized windows, and since when
    static readonly Native.WinEventProc proc = OnEvent;
    static readonly List<IntPtr> hooks = new List<IntPtr>();
    static System.Windows.Forms.Timer clock;
    static int wait = 60;
    static string only;                                  // a test touches just this program

    public static bool On { get { return Prefs.Get("app_nap", "1") != "0"; } }
    public static int Count { get { return naps.Count; } }

    // on JanOS Desktop's thread; again when the settings changed
    public static void Follow()
    {
        if (!On) { Stop(); return; }
        if (hooks.Count > 0) { return; }
        clock = new System.Windows.Forms.Timer { Interval = 15000 };
        clock.Tick += (s, e) => { try { Look(); } catch (Exception ex) { Log.Write("app nap: " + ex.Message); } };
        hooks.Add(Native.SetWinEventHook(0x16, 0x17, IntPtr.Zero, proc, 0, 0, 2));
        hooks.Add(Native.SetWinEventHook(3, 3, IntPtr.Zero, proc, 0, 0, 2));
        Native.EnumWindows((h, l) => { if (Native.IsIconic(h) && Native.IsWindowVisible(h)) { down[h] = DateTime.UtcNow; } return true; }, IntPtr.Zero);
        if (down.Count > 0) { clock.Start(); }
    }

    public static void Stop()
    {
        foreach (var h in hooks) { Native.UnhookWinEvent(h); }
        hooks.Clear();
        if (clock != null) { clock.Dispose(); clock = null; }
        foreach (string exe in naps.Keys.ToList()) { Wake(exe); }
        down.Clear();
    }

    static void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        if (h == IntPtr.Zero || clock == null) { return; }
        if (ev == 0x16) { down[h] = DateTime.UtcNow; clock.Start(); return; }
        down.Remove(h);
        if (naps.Count == 0) { return; }
        uint pid;
        Native.GetWindowThreadProcessId(h, out pid);
        string exe = Apps.ExeOfPid(pid);
        if (exe != null) { Wake(exe); }
    }

    static void Look()
    {
        foreach (var h in down.Keys.Where(x => !Native.IsIconic(x)).ToList()) { down.Remove(h); }
        if (down.Count == 0 && naps.Count == 0) { clock.Stop(); return; }
        var due = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in down)
        {
            if ((DateTime.UtcNow - d.Value).TotalSeconds < wait) { continue; }
            uint pid;
            Native.GetWindowThreadProcessId(d.Key, out pid);
            string exe = pid == 0 || pid == Apps.Self ? null : Apps.ExeOfPid(pid);
            if (exe != null && !naps.ContainsKey(exe) && Fits(exe)) { due.Add(exe); }
        }
        if (due.Count == 0 && naps.Count == 0) { return; }
        // an app with another window open is in use
        Native.EnumWindows((h, l) =>
        {
            if (due.Count == 0 || Native.IsIconic(h) || !Apps.IsAppWindow(h)) { return true; }
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            string exe = Apps.ExeOfPid(pid);
            if (exe != null) { due.Remove(exe); }
            return true;
        }, IntPtr.Zero);
        var loud = Sound.Users();
        if (loud == null) { return; }                    // Windows does not say who plays: nobody naps now
        var names = new HashSet<string>(loud.Select(p => Apps.ExeOfPid(p)).Where(x => x != null), StringComparer.OrdinalIgnoreCase);
        foreach (string exe in naps.Keys.Where(names.Contains).ToList()) { Wake(exe); }
        foreach (string exe in due) { if (!names.Contains(exe)) { Sleep(exe); } }
    }

    static bool Fits(string exe)
    {
        // Windows' own parts, and Store apps (Windows puts those to sleep itself)
        if (only != null) { return string.Equals(Path.GetFileNameWithoutExtension(exe), only, StringComparison.OrdinalIgnoreCase); }
        return !Never.Contains(Path.GetFileNameWithoutExtension(exe)) && !exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)
            && exe.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0;
    }

    static void Sleep(string exe)
    {
        var n = new Nap { Exe = exe };
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            using (p)
            {
                uint pid = (uint)p.Id;
                if (!string.Equals(Apps.ExeOfPid(pid), exe, StringComparison.OrdinalIgnoreCase)) { continue; }
                IntPtr h = OpenProcess(0x1200, false, pid);                // set and limited query information
                if (h == IntPtr.Zero) { continue; }
                try
                {
                    var power = new[] { 1, 0, 0 };
                    var memory = new[] { 5 };
                    // one that sets its own (browsers do, for their background pages) is left as it is
                    if (GetProcessInformation(h, PowerThrottling, power, 12) && power[1] != 0) { continue; }
                    if (!GetProcessInformation(h, MemoryPriority, memory, 4)) { memory[0] = 5; }
                    if (!SetProcessInformation(h, PowerThrottling, new[] { 1, 1, 1 }, 12)) { continue; }
                    SetProcessInformation(h, MemoryPriority, new[] { Math.Min(memory[0], 2) }, 4);
                    n.Was[pid] = memory[0];
                }
                finally { CloseHandle(h); }
            }
        }
        naps[exe] = n;                                   // also when it had nothing to set, so it is not asked again and again
        if (n.Was.Count > 0) { Log.Write("app nap: " + Path.GetFileName(exe) + " (" + n.Was.Count + ")"); }
    }

    static void Wake(string exe)
    {
        Nap n;
        if (!naps.TryGetValue(exe, out n)) { return; }
        naps.Remove(exe);
        foreach (var w in n.Was)
        {
            if (!string.Equals(Apps.ExeOfPid(w.Key), exe, StringComparison.OrdinalIgnoreCase)) { continue; }     // gone, and its number belongs to another
            IntPtr h = OpenProcess(0x1200, false, w.Key);
            if (h == IntPtr.Zero) { continue; }
            SetProcessInformation(h, PowerThrottling, new[] { 1, 0, 0 }, 12);
            SetProcessInformation(h, MemoryPriority, new[] { w.Value }, 4);
            CloseHandle(h);
        }
        if (n.Was.Count > 0) { Log.Write("app nap: " + Path.GetFileName(exe) + " is awake"); }
    }

    // a preview with -nap <program>, for tests
    public static void Test(string program) { only = program; wait = 2; Follow(); if (clock != null) { clock.Interval = 1000; } }
}

// ---------------------------------------------------------------- JanOS Protect at work
// A job of JanOS Protect (scan, defender, update, monthly, test, status), run by "janos protect <job> -Progress" with no
// window. It writes lines that begin with @ (protect.ps1, Write-ProtectLine); ProtectJob keeps what they say, and
// ProtectSheet draws it. The job goes on when its window is hidden; a notice says how it ended.
class ProtectJob
{
    public class Item { public string Kind, Title, Text; }
    public static ProtectJob Now;
    public readonly string Name;
    public string Phase = "", Title, Detail = "", Kind = "", Text = "";
    public int Percent = -1, Checked, Bad, Odd;
    public bool Running = true, Stopped;
    public readonly DateTime Began = DateTime.Now;
    readonly List<Item> items = new List<Item>();
    Process process;
    public event Action Changed;            // on a pool thread

    public ProtectJob(string name) { Name = name; Title = Starting(name); }

    static string Starting(string job)
    {
        switch (job)
        {
            case "scan": return "Checking your files";
            case "defender": return "Windows Security quick scan";
            case "update": return "Updating signatures";
            case "monthly": return "Monthly security update";
            case "test": return "Testing the shield";
            default: return "Checking every part";
        }
    }

    public List<Item> Items { get { lock (items) { return items.ToList(); } } }

    public static ProtectJob Start(string name)
    {
        if (Now != null && Now.Running) { return Now; }
        var j = Now = new ProtectJob(name);
        ThreadPool.QueueUserWorkItem(_ => j.Run());
        return j;
    }

    void Run()
    {
        string last = "";
        try
        {
            using (var p = new Process { StartInfo = Program.JanOSCommand("protect " + Name + " -Progress") })
            {
                p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) { last = e.Data; } };
                p.Start();
                process = p;
                p.BeginErrorReadLine();
                string line;
                while (!Stopped && (line = p.StandardOutput.ReadLine()) != null) { if (line.StartsWith("@")) { Read(line.Substring(1).Split('\t')); } else if (line.StartsWith("janos:")) { last = line.Substring(6).Trim(); } }
                if (!Stopped) { p.WaitForExit(); }
                process = null;
            }
        }
        catch (Exception ex) { last = ex.Message; Log.Write("protect " + Name + ": " + ex.Message); }
        if (Stopped) { return; }                    // Stop() said so already
        Running = false;
        if (Kind.Length == 0) { Kind = "warn"; Title = "It did not finish"; Text = last.Length > 0 ? last : "Try again, or see protect.log"; }
        Shield.Forget();
        Tell();
        if (!ProtectSheet.Showing) { NoticeBoard.Add("JanOS Protect", Title, Text.Length > 0 ? Text : "Done", "settings:protect"); }
    }

    public void Read(string[] a)
    {
        int n;
        Func<int, string> at = i => i < a.Length ? a[i] : "";
        switch (a[0])
        {
            case "phase": Phase = at(1); Title = at(2); Detail = ""; Percent = -1; break;
            case "p": if (int.TryParse(at(1), out n)) { Percent = Math.Min(100, n); } Detail = at(2); break;
            case "n": if (int.TryParse(at(1), out n)) { Checked = n; } if (int.TryParse(at(2), out n)) { Bad = n; } if (int.TryParse(at(3), out n)) { Odd = n; } break;
            case "item": lock (items) { if (items.Count < 200) { items.Add(new Item { Kind = at(1), Title = at(2), Text = at(3) }); } } break;
            case "done": Kind = at(1); Title = at(2); Text = at(3); Percent = 100; break;
            default: return;
        }
        Tell();
    }

    public void Tell() { var c = Changed; if (c != null) { try { c(); } catch (Exception) { } } }

    public void Stop()
    {
        if (!Running) { return; }
        Stopped = true;
        bool defender = Phase == "defender" && (Name == "scan" || Name == "defender");
        // what it started goes with it (Defender's scanner command keeps the output open, so nobody waits for that)
        try
        {
            var p = process;
            if (p != null)
            {
                int id = p.Id;
                DateTime since = p.StartTime;
                p.Kill();
                foreach (var c in Process.GetProcessesByName("MpCmdRun")) { using (c) { try { if (ParentOf(c.Handle) == id && c.StartTime >= since) { c.Kill(); } } catch (Exception) { } } }
            }
        }
        catch (Exception ex) { Log.Write("protect stop: " + ex.Message); }
        // Defender scans in its own service: it is asked to stop too
        if (defender)
        {
            try
            {
                var i = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe"), "-Scan -Cancel") { UseShellExecute = false, CreateNoWindow = true };
                using (Process.Start(i)) { }
            }
            catch (Exception ex) { Log.Write("protect stop: " + ex.Message); }
        }
        Running = false;
        Kind = "info"; Title = "Stopped"; Text = "What was done before that stays as it is";
        Tell();
    }

    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int kind, IntPtr[] info, int size, out int used);

    static int ParentOf(IntPtr process)
    {
        var info = new IntPtr[6];
        int used;
        return NtQueryInformationProcess(process, 0, info, IntPtr.Size * 6, out used) == 0 ? info[5].ToInt32() : 0;
    }

    // for pictures of a preview: every state without running anything
    public static void Sample(string name)
    {
        var j = Now = new ProtectJob(name.Split('-')[0]);
        if (name.EndsWith("-done") || name.EndsWith("-bad"))
        {
            bool bad = name.EndsWith("-bad");
            if (j.Name == "status") { foreach (string s in new[] { "Shield", "Signatures", "Signed updates", "Monthly update", "Last scan", "Microsoft Defender", "Behavior monitor", "Defender updates", "Firewall", "Quarantine", "Allowed by you", "Audit log" }) { j.Read(new[] { "item", s == "Signed updates" ? "info" : "ok", s, "On, and a longer text to see where it ends" }); } }
            else { j.Read(new[] { "item", bad ? "bad" : "ok", bad ? "invoice.pdf.exe" : "Your files", bad ? "Sample, moved to the quarantine" : "Checked 2253 programs in your folders: 0 known malware, 0 suspicious, 32 from the internet without a signature" }); j.Read(new[] { "item", "ok", "Microsoft Defender", "No threats" }); }
            j.Read(new[] { "done", bad ? "bad" : "ok", bad ? "Threats were found" : "No threats found", bad ? "1 moved to the quarantine" : "2253 programs checked" });
            j.Running = false;
        }
        else { j.Read(new[] { "phase", "files", j.Title }); j.Read(new[] { "p", "42", "a-program-with-a-rather-long-name-that-does-not-fit-here-1.2.3-setup.exe" }); j.Read(new[] { "n", "946", "0", "1" }); }
    }
}

// The window of the job: a shield in a ring that fills, what is being looked at, and what was found.
class ProtectSheet : Form
{
    static ProtectSheet open;
    static readonly Color Green = Color.FromArgb(52, 199, 89), Red = Color.FromArgb(255, 59, 48), Orange = Color.FromArgb(255, 149, 0), Gray = Color.FromArgb(142, 142, 147);
    readonly float scale;
    readonly ProtectJob job;
    readonly Font font, bold, small;
    readonly Anim ring = new Anim(0), tall = new Anim(), pop = new Anim(0);
    readonly Func<bool> step;
    readonly int began = Environment.TickCount;
    Rectangle first, second, listArea;
    int listHeight, scroll;
    bool ended;
    Point mouse = new Point(-1, -1);

    public static bool Showing { get { var o = open; return o != null && !o.IsDisposed && o.Visible; } }

    public static void Run(Form owner, float scale, string name)
    {
        var j = ProtectJob.Now;
        if (Showing) { if (open.job.Running) { open.Activate(); return; } open.Close(); }
        if (j == null || !j.Running) { j = ProtectJob.Start(name); }        // one that is still at work comes back instead
        open = new ProtectSheet(j, scale);
        open.Show(owner);
    }

    public static bool Picture(string file, string sample, float scale)
    {
        ProtectJob.Sample(sample);
        using (var f = new ProtectSheet(ProtectJob.Now, scale))
        {
            f.ring.Set(ProtectJob.Now.Percent); f.pop.Set(ProtectJob.Now.Running ? 0 : 1);
            f.Measure(true);
            using (var img = new Bitmap(f.ClientSize.Width, f.ClientSize.Height)) using (var g = Graphics.FromImage(img)) { f.Draw(g); img.Save(file, ImageFormat.Png); }
        }
        return true;
    }

    ProtectSheet(ProtectJob job, float scale)
    {
        this.job = job; this.scale = scale;
        Text = "JanOS Protect";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = Back;
        font = new Font("Segoe UI", S(14), GraphicsUnit.Pixel);
        bold = new Font("Segoe UI Semibold", S(19), GraphicsUnit.Pixel);
        small = new Font("Segoe UI", S(12.5f), GraphicsUnit.Pixel);
        ended = !job.Running;
        Measure(true);
        job.Changed += OnJob;
        step = () =>
        {
            if (IsDisposed || !Visible) { return false; }
            if (tall.Moving || ClientSize.Height != (int)tall.Value) { Resize2((int)tall.Value); }
            Invalidate();
            return job.Running && !Motion.Reduced || ring.Moving || tall.Moving || pop.Moving;
        };
    }

    int S(float v) { return (int)Math.Round(v * scale); }
    static Color Back { get { return Theme.Dark ? Color.FromArgb(40, 40, 44) : Color.FromArgb(246, 246, 248); } }
    static Color Ink { get { return Theme.Dark ? Color.FromArgb(240, 240, 242) : Color.FromArgb(28, 28, 30); } }
    static Color Dim { get { return Theme.Dark ? Color.FromArgb(160, 160, 166) : Color.FromArgb(110, 110, 116); } }
    static Color Soft { get { return Theme.Dark ? Color.FromArgb(58, 58, 63) : Color.FromArgb(226, 226, 231); } }

    static Color Of(string kind) { return kind == "ok" ? Green : kind == "bad" ? Red : kind == "warn" ? Orange : Gray; }
    static string Sign(string kind) { return kind == "ok" ? "\uE73E" : kind == "bad" ? "\uE711" : kind == "warn" ? "\uE7BA" : "\uE946"; }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2, dark = Theme.Dark ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
        Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); OnJob(); Motion.Run(step); }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        job.Changed -= OnJob;
        if (open == this) { open = null; }
        base.OnFormClosed(e);
        foreach (var f in new[] { font, bold, small }) { f.Dispose(); }
        if (Owner != null && !Owner.IsDisposed) { Owner.Invalidate(); Owner.Activate(); }
    }

    void OnJob()
    {
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) { return; }
                ring.Go(Math.Max(0, job.Percent), 350);
                if (!job.Running && !ended) { ended = true; pop.Set(0); pop.Go(1, 520, true); }
                Measure(false);
                Motion.Run(step);
            }));
        }
        catch (Exception) { }                // the window is not there yet, or gone
    }

    // ---- sizes
    int ItemHeight(ProtectJob.Item it, int w)
    {
        if (job.Name == "status") { return S(32); }
        int t = it.Text.Length == 0 ? 0 : TextRenderer.MeasureText(it.Text, small, new Size(w - S(58), 1000), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        return S(32) + t;
    }

    void Measure(bool now)
    {
        int w = S(460);
        listHeight = 0;
        foreach (var it in job.Items) { listHeight += ItemHeight(it, w - S(48)); }
        int room = Math.Max(S(120), (int)(Displays.Free(Displays.Here).Height * 0.86) - S(330));
        int list = Math.Min(listHeight, room);
        int h = S(236) + (list > 0 ? list + S(28) : 0) + S(64);
        if (now || Motion.Reduced) { tall.Set(h); Resize2(h); ClientSize = new Size(w, h); } else { tall.Go(h, 260); }
    }

    // it grows from its middle, and stays on the screen
    void Resize2(int h)
    {
        int d = h - ClientSize.Height;
        if (d == 0) { return; }
        var area = Screen.FromPoint(Location).WorkingArea;
        int y = Visible ? Math.Max(area.Top + S(8), Math.Min(area.Bottom - h - S(8), Top - d / 2)) : Top;
        SetBounds(Left, y, Width, h);
    }

    // ---- the keyboard and the pointer
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape || keyData == Keys.Enter) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); mouse = e.Location; Cursor = first.Contains(mouse) || second.Contains(mouse) ? Cursors.Hand : Cursors.Default; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        scroll = Math.Max(0, Math.Min(Math.Max(0, listHeight - listArea.Height), scroll - e.Delta / 2));
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) { return; }
        if (first.Contains(e.Location)) { Close(); }
        else if (second.Contains(e.Location)) { if (job.Running) { job.Stop(); } else { Close(); Apps.Open("windowsdefender:"); } }
        else if (e.Y < S(200)) { Native.ReleaseCapture(); Native.SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero); }
    }

    // ---- drawing
    protected override void OnPaint(PaintEventArgs e) { Draw(e.Graphics); }

    void Draw(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        int w = ClientSize.Width, h = ClientSize.Height;
        g.Clear(Back);
        DrawShield(g, new RectangleF((w - S(112)) / 2f, S(26), S(112), S(112)));
        var mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, job.Running ? job.Title + "\u2026" : job.Title, bold, new Rectangle(S(24), S(150), w - S(48), S(28)), Ink, mid);
        string detail = job.Running ? job.Detail : job.Text;
        TextRenderer.DrawText(g, detail, small, new Rectangle(S(30), S(180), w - S(60), S(20)), Dim, mid | (job.Running ? TextFormatFlags.PathEllipsis : 0));
        if (job.Running)
        {
            int secs = (int)(DateTime.Now - job.Began).TotalSeconds;
            string time = secs / 60 + ":" + (secs % 60).ToString("00", CultureInfo.InvariantCulture);
            string line = job.Checked > 0 && job.Phase == "files" ? job.Checked.ToString("N0", CultureInfo.CurrentCulture) + " checked  \u00B7  " + job.Bad + " bad  \u00B7  " + job.Odd + " unusual  \u00B7  " + time : time;
            TextRenderer.DrawText(g, line, small, new Rectangle(S(30), S(204), w - S(60), S(20)), Dim, mid);
        }
        int bottom = h - S(64);
        listArea = new Rectangle(S(24), S(236), w - S(48), Math.Max(0, bottom - S(236) - S(12)));
        if (listHeight > 0 && listArea.Height > S(20)) { DrawList(g); }
        int bh = S(34), gap = S(12);
        bool two = job.Running || job.Name == "defender" || job.Name == "status" || job.Kind == "bad";
        int bw = two ? (w - S(48) - gap) / 2 : S(200);
        second = two ? new Rectangle(S(24), h - bh - S(18), bw, bh) : Rectangle.Empty;
        first = new Rectangle(two ? second.Right + gap : (w - bw) / 2, h - bh - S(18), bw, bh);
        if (two) { Btn(g, second, job.Running ? "Stop" : "Open Windows Security", false); }
        Btn(g, first, job.Running ? "Hide" : "Done", !job.Running);
        using (var p = new Pen(Theme.Dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0))) { g.DrawRectangle(p, 0, 0, w - 1, h - 1); }
    }

    void DrawList(Graphics g)
    {
        var card = new Rectangle(listArea.X, listArea.Y, listArea.Width, Math.Min(listArea.Height, listHeight + S(8)));
        using (var path = Theme.Round(card, S(12))) using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(52, 52, 57) : Color.White)) { g.FillPath(b, path); }
        var old = g.Clip;
        g.SetClip(new Rectangle(card.X, card.Y + S(3), card.Width, card.Height - S(6)));
        scroll = Math.Max(0, Math.Min(scroll, Math.Max(0, listHeight + S(8) - card.Height)));
        int y = card.Y + S(4) - scroll;
        bool rows = job.Name == "status";
        foreach (var it in job.Items)
        {
            int ih = ItemHeight(it, listArea.Width);
            if (y + ih > card.Y && y < card.Bottom)
            {
                var dot = new RectangleF(card.X + S(14), y + S(7), S(18), S(18));
                using (var b = new SolidBrush(Of(it.Kind))) { g.FillEllipse(b, dot); }
                Mark(g, Sign(it.Kind), S(10), Color.White, dot);
                var clip = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPrefix;
                int tx = card.X + S(42);
                if (rows)
                {
                    TextRenderer.DrawText(g, it.Title, font, new Rectangle(tx, y, S(140), ih), Ink, clip | TextFormatFlags.VerticalCenter);
                    TextRenderer.DrawText(g, it.Text, small, new Rectangle(tx + S(140), y, card.Right - S(12) - tx - S(140), ih), Dim, clip | TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
                }
                else
                {
                    TextRenderer.DrawText(g, it.Title, font, new Rectangle(tx, y + S(5), card.Right - S(12) - tx, S(22)), Ink, clip | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, it.Text, small, new Rectangle(tx, y + S(25), listArea.Width - S(58), ih - S(26)), Dim, clip | TextFormatFlags.WordBreak);
                }
            }
            y += ih;
        }
        g.Clip = old;
    }

    static void Mark(Graphics g, string sign, float size, Color c, RectangleF r)
    {
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using (var f = new Font(Glyphs.IconFont, size, GraphicsUnit.Pixel)) using (var b = new SolidBrush(c))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) { g.DrawString(sign, f, b, new RectangleF(r.X, r.Y + size * 0.04f, r.Width, r.Height), fmt); }
        g.TextRenderingHint = hint;
    }

    // the ring: filled as far as the job is, or a part that goes round when nobody knows how long it takes
    void DrawShield(Graphics g, RectangleF r)
    {
        double t = (Environment.TickCount - began) / 1000.0;
        bool still = Motion.Reduced;
        Color c = job.Running ? Theme.Accent : Of(job.Kind);
        float thick = S(6);
        var ro = RectangleF.Inflate(r, -thick / 2, -thick / 2);
        using (var p = new Pen(Soft, thick)) { g.DrawEllipse(p, ro); }
        using (var p = new Pen(c, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            if (!job.Running) { g.DrawEllipse(p, ro); }
            else if (job.Percent >= 0) { g.DrawArc(p, ro, -90, Math.Max(2, 3.6f * ring.Value)); }
            else { g.DrawArc(p, ro, still ? -90 : (float)(t * 250 % 360), still ? 90 : (float)(70 + 45 * Math.Sin(t * 2.4))); }
        }
        // the shield, softly breathing while it works
        float k = job.Running && !still ? 1 + 0.025f * (float)Math.Sin(t * 3) : 1;
        if (!job.Running) { k = 0.8f + 0.2f * pop.Value; }
        float sw = r.Width * 0.46f * k, sh = r.Height * 0.54f * k;
        var s = new RectangleF(r.X + (r.Width - sw) / 2, r.Y + (r.Height - sh) / 2 + S(1), sw, sh);
        using (var path = ShieldPath(s))
        {
            using (var b = new LinearGradientBrush(RectangleF.Inflate(s, 1, 1), Glyphs.Lighter(c, 0.28f), c, LinearGradientMode.Vertical)) { g.FillPath(b, path); }
            if (job.Running && !still)
            {
                var old = g.Clip;
                g.SetClip(path, CombineMode.Intersect);
                bool down = job.Name == "update" || job.Name == "monthly";
                if (down)
                {
                    // an arrow that comes down again and again
                    float a = (float)(t * 0.9 % 1), y = s.Y - s.Height * 0.55f + a * s.Height * 1.35f;
                    Mark(g, "\uE74B", s.Width * 0.6f, Color.White, new RectangleF(s.X, y, s.Width, s.Height * 0.8f));
                }
                else
                {
                    // a light that goes over it, up and down
                    float a = (float)(0.5 - 0.5 * Math.Cos(t * 2.6)), y = s.Y + a * s.Height, band = s.Height * 0.30f;
                    var lr = new RectangleF(s.X - 1, y - band, s.Width + 2, band * 2);
                    using (var b = new LinearGradientBrush(lr, Color.Transparent, Color.Transparent, LinearGradientMode.Vertical))
                    {
                        b.InterpolationColors = new ColorBlend { Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(150, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) }, Positions = new[] { 0f, 0.5f, 1f } };
                        g.FillRectangle(b, RectangleF.Inflate(lr, 0, -1));
                    }
                    using (var p = new Pen(Color.FromArgb(230, 255, 255, 255), Math.Max(1.5f, S(2)))) { g.DrawLine(p, s.X, y, s.Right, y); }
                }
                g.Clip = old;
            }
            else { Mark(g, job.Running ? "\uE721" : Sign(job.Kind), s.Width * 0.5f, Color.White, new RectangleF(s.X, s.Y - s.Height * 0.04f, s.Width, s.Height)); }
        }
    }

    static GraphicsPath ShieldPath(RectangleF r)
    {
        var p = new GraphicsPath();
        float x = r.X, y = r.Y, w = r.Width, h = r.Height;
        p.AddBezier(x + w * 0.5f, y, x + w * 0.66f, y + h * 0.10f, x + w * 0.82f, y + h * 0.14f, x + w, y + h * 0.15f);
        p.AddBezier(x + w, y + h * 0.15f, x + w * 1.02f, y + h * 0.62f, x + w * 0.86f, y + h * 0.86f, x + w * 0.5f, y + h);
        p.AddBezier(x + w * 0.5f, y + h, x + w * 0.14f, y + h * 0.86f, x - w * 0.02f, y + h * 0.62f, x, y + h * 0.15f);
        p.AddBezier(x, y + h * 0.15f, x + w * 0.18f, y + h * 0.14f, x + w * 0.34f, y + h * 0.10f, x + w * 0.5f, y);
        p.CloseFigure();
        return p;
    }

    void Btn(Graphics g, Rectangle r, string t, bool primary)
    {
        Color c = primary ? Theme.Accent : (Theme.Dark ? Color.FromArgb(70, 70, 76) : Color.FromArgb(226, 226, 230));
        if (r.Contains(mouse)) { c = Glyphs.Lighter(c, 0.1f); }
        using (var path = Theme.Round(r, S(9))) using (var b = new SolidBrush(c)) { g.FillPath(b, path); }
        TextRenderer.DrawText(g, t, font, r, primary ? Color.White : Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

// ---------------------------------------------------------------- banners
// JanOS's own notices slide in at the top right, like on a Mac: a click opens what it is about, a swipe to the right (or
// the cross) puts it away, and it leaves by itself. Every notice also stays in Notification Center. Not shown in a Focus,
// with notifications off, or over a full-screen app or presentation (banners=0: Windows' own banners instead).
class Banner : Form
{
    static readonly List<Banner> shown = new List<Banner>();
    static readonly Queue<NoticeBoard.Item> waiting = new Queue<NoticeBoard.Item>();
    static Control home;
    static float scale;
    static Action<string> settings;
    static DateTime latest = DateTime.Now;
    const int Stay = 6000;

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern bool PlaySound(string name, IntPtr module, uint flags);

    public static bool On { get { return Prefs.Get("banners", "1") != "0"; } }

    public static void Start(Control main, float factor, Action<string> openSettings)
    {
        home = main; scale = factor; settings = openSettings;
        NoticeBoard.Changed += () => { try { home.BeginInvoke(new Action(Look)); } catch (Exception) { } };
    }

    static bool Quiet()
    {
        int state;
        // 2: a full-screen app, 3: a full-screen game, 4: presenting
        return !On || Notify.FocusOn || !Notify.Allowed || (SHQueryUserNotificationState(out state) == 0 && state >= 2 && state <= 4);
    }

    static void Look()
    {
        var news = NoticeBoard.All().Where(i => i.When > latest).OrderBy(i => i.When).ToList();
        if (news.Count == 0) { return; }
        latest = news[news.Count - 1].When;
        if (Quiet()) { return; }
        // the timer and screenshots have a picture of their own already
        foreach (var n in news.Where(i => i.App != "Clock" && i.App != "Screenshot")) { waiting.Enqueue(n); }
        while (waiting.Count > 3) { waiting.Dequeue(); }
        Next(true);
    }

    static void Next(bool sound)
    {
        bool any = false;
        while (waiting.Count > 0 && shown.Count < 3) { var b = new Banner(waiting.Dequeue()); shown.Add(b); b.Place(); b.Appear(); any = true; }
        if (any && sound && Notify.Global("NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND")) { PlaySound("Notification.Default", IntPtr.Zero, 0x10000 | 0x1 | 0x2); }
    }

    readonly NoticeBoard.Item item;
    readonly Anim slide = new Anim(1), row = new Anim();       // 1: outside at the right; 0: in place
    readonly System.Windows.Forms.Timer leave = new System.Windows.Forms.Timer { Interval = Stay };
    readonly Func<bool> step;
    Bitmap picture;
    bool over, down, going;
    int downX, moved, wheel;
    Rectangle card, cross;

    Banner(NoticeBoard.Item item)
    {
        this.item = item;
        Text = "JanOS Notification";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        leave.Tick += (s, e) => { leave.Stop(); if (!over && !down) { Go(); } };
        step = () =>
        {
            if (IsDisposed) { return false; }
            Put();
            if (going && !slide.Moving) { Gone(); return false; }
            return slide.Moving || row.Moving;
        };
        Paint2();
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8; return cp; } }
    protected override bool ShowWithoutActivation { get { return true; } }

    static int S(float v) { return (int)Math.Round(v * scale); }

    public static bool Picture(string file, float factor)
    {
        scale = factor;
        using (var b = new Banner(new NoticeBoard.Item { App = "JanOS Protect", Title = "December 2026 security update", Text = "Done. This PC has the newest protection lists, from JanOS and from Microsoft Defender.", When = DateTime.Now, Open = "" }))
        using (var img = new Bitmap(b.picture.Width, b.picture.Height)) using (var g = Graphics.FromImage(img)) { b.over = true; b.Paint2(); g.Clear(Color.SteelBlue); g.DrawImage(b.picture, 0, 0); img.Save(file, ImageFormat.Png); }
        return true;
    }

    void Paint2()
    {
        bool dark = Theme.Dark;
        Color ink = dark ? Color.FromArgb(242, 242, 244) : Color.FromArgb(28, 28, 30), dim = dark ? Color.FromArgb(178, 178, 184) : Color.FromArgb(92, 92, 98);
        int pad = S(12), w = S(356);
        using (var bold = new Font("Segoe UI Semibold", S(13.5f), GraphicsUnit.Pixel))
        using (var small = new Font("Segoe UI", S(13), GraphicsUnit.Pixel))
        using (var tiny = new Font("Segoe UI", S(11.5f), GraphicsUnit.Pixel))
        using (var fmt = new StringFormat { Trimming = StringTrimming.EllipsisWord })
        using (var one = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
        {
            int th;
            using (var m = Graphics.FromHwnd(IntPtr.Zero)) { th = Math.Min((int)Math.Ceiling(small.GetHeight(m) * 3), (int)Math.Ceiling(m.MeasureString(item.Text, small, w - S(74), fmt).Height)); }
            int h = Math.Max(S(64), S(36) + th + S(8));
            card = new Rectangle(pad, pad, w, h);
            cross = new Rectangle(pad - S(7), pad - S(7), S(22), S(22));
            var b = new Bitmap(w + pad * 2, h + pad * 2 + S(4), PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                for (int i = pad; i > 0; i -= Math.Max(1, S(2)))
                {
                    var r = RectangleF.Inflate(card, i, i); r.Y += S(3);
                    using (var p = Theme.Round(r, S(18) + i)) using (var br = new SolidBrush(Color.FromArgb(7, 0, 0, 0))) { g.FillPath(br, p); }
                }
                using (var p = Theme.Round(card, S(18)))
                {
                    using (var br = new SolidBrush(dark ? Color.FromArgb(246, 48, 48, 52) : Color.FromArgb(246, 250, 250, 252))) { g.FillPath(br, p); }
                    using (var pen = new Pen(dark ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(30, 0, 0, 0))) { g.DrawPath(pen, p); }
                }
                string glyph; Color tile;
                NotificationCenter.AppLook(item, out glyph, out tile);
                Glyphs.Tile(g, new Rectangle(card.X + S(12), card.Y + (h - S(38)) / 2, S(38), S(38)), tile, glyph);
                using (var br = new SolidBrush(ink)) { g.DrawString(item.Title, bold, br, new RectangleF(card.X + S(60), card.Y + S(10), w - S(112), S(22)), one); }
                using (var br = new SolidBrush(dim))
                {
                    g.DrawString("now", tiny, br, new PointF(card.Right - S(38), card.Y + S(12)));
                    g.DrawString(item.Text, small, br, new RectangleF(card.X + S(60), card.Y + S(31), w - S(74), th + S(3)), fmt);
                }
                if (over)
                {
                    using (var br = new SolidBrush(dark ? Color.FromArgb(96, 96, 102) : Color.FromArgb(228, 228, 233))) { g.FillEllipse(br, cross); }
                    using (var pen = new Pen(ink, Math.Max(1.4f, S(1.6f))) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        float cx = cross.X + cross.Width / 2f, cy = cross.Y + cross.Height / 2f, k = S(4);
                        g.DrawLine(pen, cx - k, cy - k, cx + k, cy + k); g.DrawLine(pen, cx + k, cy - k, cx - k, cy + k);
                    }
                }
            }
            if (picture != null) { picture.Dispose(); }
            picture = b;
        }
    }

    // one under the other, below the menu bar
    void Place()
    {
        int y = Displays.Free(Displays.Main).Top + S(2);
        foreach (var b in shown) { if (b == this) { break; } y += b.picture.Height - S(12); }
        row.Go(y, 260);
        if (!Motion.Reduced) { Motion.Run(step); } else if (Visible) { Put(); }
    }

    void Appear() { Put(); Show(); Put(); slide.Go(0, 420, true); Motion.Run(step); leave.Start(); }

    void Put()
    {
        var area = Displays.Free(Displays.Main);
        int x = area.Right - picture.Width - S(2) + (int)((picture.Width + S(10)) * slide.Value) + Math.Max(0, moved);
        Layered.Apply(this, picture, new Point(x, (int)row.Value));
    }

    void Go() { if (going) { return; } going = true; leave.Stop(); slide.Go(1, 260); Motion.Run(step); }

    void Gone()
    {
        shown.Remove(this);
        leave.Dispose();
        if (picture != null) { picture.Dispose(); picture = null; }
        Dispose();
        foreach (var b in shown) { b.Place(); }
        Next(false);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (going) { return; } over = true; leave.Stop(); Paint2(); Put(); }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (going || down) { return; } over = false; Paint2(); Put(); leave.Interval = 2500; leave.Start(); }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; downX = Cursor.Position.X; moved = 0; } }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!down || going) { return; }
        moved = Cursor.Position.X - downX;
        if (moved > S(4)) { Put(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!down || going) { return; }
        down = false;
        int m = moved;
        moved = Math.Max(0, moved);
        if (cross.Contains(e.Location) || m > S(70)) { Go(); return; }
        moved = 0;
        Put();
        if (m > S(6)) { return; }
        string o = item.Open ?? "";
        Go();
        if (o.StartsWith("settings:", StringComparison.OrdinalIgnoreCase)) { if (settings != null) { settings(o.Substring(9)); } return; }   // that page's notices are seen then, the others are not
        NoticeBoard.MarkSeen();
        if (o.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { Apps.Open(o); }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }                // a click does not take the keyboard from the app
        if (m.Msg == 0x20E)                                                     // two fingers to the right
        {
            wheel += (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            if (Math.Abs(wheel) >= 120) { wheel = 0; Go(); }
            m.Result = new IntPtr(1);
            return;
        }
        base.WndProc(ref m);
    }
}

// The files JanOS Protect took away (protect\quarantine, one note each).
static class Quarantine
{
    public class Kept { public string Id, Name, From, Reason, When; }

    static string Field(string json, string name)
    {
        var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
        return m.Success ? Regex.Replace(m.Groups[1].Value, @"\\(u[0-9a-fA-F]{4}|.)", x => { string v = x.Groups[1].Value; return v[0] == 'u' ? ((char)Convert.ToInt32(v.Substring(1), 16)).ToString() : v == "n" || v == "r" || v == "t" ? " " : v; }) : "";
    }

    public static List<Kept> List()
    {
        var l = new List<Kept>();
        string dir = Path.Combine(Path.GetDirectoryName(Prefs.FilePath), @"protect\quarantine");
        try
        {
            if (!Directory.Exists(dir)) { return l; }
            foreach (string f in Directory.GetFiles(dir, "*.json"))
            {
                string id = Path.GetFileNameWithoutExtension(f);
                if (!Regex.IsMatch(id, @"^\d{14}-[0-9a-f]{8}$") || !File.Exists(Path.Combine(dir, id + ".quarantined"))) { continue; }
                string j = File.ReadAllText(f);
                l.Add(new Kept { Id = id, Name = Field(j, "name"), From = Field(j, "from"), Reason = Field(j, "reason"), When = Field(j, "when") });
            }
        }
        catch (Exception ex) { Log.Write("quarantine: " + ex.Message); }
        return l.OrderByDescending(x => x.When).ToList();
    }
}

static class Program
{
    static MenuBar bar;
    static string settingsPage;
    static string controlView = "main";
    static bool noticesTest;
    static string protectTest;
    static string napTest;
    static int dockTo;
    static string plug, lockTest, lockLive;
    // -hidden (with -preview): nothing on the screen and no focus taken; for pictures of JanOS Settings while someone uses the PC
    public static bool Hidden, MotionTest, ButtonsTest, KeysTest;   // KeysTest (-keys): a preview that listens to the Windows key too
    static string appsText, filesPlace, lookAt;
    static bool overviewTest;
    public static bool GenieTest, DeskTest;       // DeskTest (-desk): a preview that shows JanOS's menu on the desktop
    static Point previewClick = new Point(-1, -1);   // a preview's -click x,y: a click in JanOS Settings, then the picture 12 s later

    [STAThread]
    static int Main(string[] args)
    {
        int preview = 0, after = 0;
        string shot = null;
        bool menu = false, controls = false, genie = false;
        string searchText = null;
        int timerSecs = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "-timer" && i + 1 < args.Length) { int.TryParse(args[++i], out timerSecs); continue; }
            if (args[i] == "-search" && i + 1 < args.Length) { searchText = args[++i]; continue; }
            if (args[i] == "-settings" && i + 1 < args.Length) { settingsPage = args[++i]; continue; }
            if (args[i] == "-dockpicture" && i + 1 < args.Length) { DockBar.PictureFile = args[++i]; continue; }
            if (args[i] == "-dockset" && i + 1 < args.Length) { var kv = args[++i].Split(new[] { '=' }, 2); if (kv.Length == 2) { DockBar.TestPrefs[kv[0]] = kv[1]; } continue; }
            if (args[i] == "-dockpointer" && i + 1 < args.Length) { double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out DockBar.TestPointer); continue; }
            if (args[i] == "-click" && i + 1 < args.Length)
            {
                var xy = args[++i].Split(',');
                int cx, cy;
                if (xy.Length == 2 && int.TryParse(xy[0], out cx) && int.TryParse(xy[1], out cy)) { previewClick = new Point(cx, cy); }
                continue;
            }
            if (args[i] == "-preview" && i + 1 < args.Length) { int.TryParse(args[++i], out preview); }
            else if (args[i] == "-after" && i + 1 < args.Length) { int.TryParse(args[++i], out after); }
            else if (args[i] == "-shot" && i + 1 < args.Length) { shot = args[++i]; }
            else if (args[i] == "-menu") { menu = true; }
            else if (args[i] == "-notices") { noticesTest = true; }
            else if (args[i] == "-nap" && i + 1 < args.Length) { napTest = args[++i]; }
            else if (args[i] == "-protect" && i + 1 < args.Length) { protectTest = args[++i]; }     // a picture of a job's window, or "banner"
            else if (args[i] == "-screens" && i + 1 < args.Length) { Displays.Pretend(args[++i]); }      // pretended screens
            else if (args[i] == "-plug" && i + 1 < args.Length) { plug = args[++i]; }        // other pretended screens a moment later
            else if (args[i] == "-dockto" && i + 1 < args.Length) { int.TryParse(args[++i], out dockTo); }
            else if (args[i] == "-keys") { KeysTest = true; }
            else if (args[i] == "-buttons") { ButtonsTest = true; }
            else if (args[i] == "-desk") { DeskTest = true; }
            else if (args[i] == "-strips" && i + 1 < args.Length) { int.TryParse(args[++i], out Genie.StripCount); }
            else if (args[i] == "-overview") { overviewTest = true; }
            else if (args[i] == "-apps") { appsText = i + 1 < args.Length && !args[i + 1].StartsWith("-") ? args[++i] : ""; }
            else if (args[i] == "-files" && i + 1 < args.Length) { filesPlace = args[++i]; }
            else if (args[i] == "-look" && i + 1 < args.Length) { lookAt = args[++i]; }
            else if (args[i] == "-control") { controls = true; if (i + 1 < args.Length && !args[i + 1].StartsWith("-")) { controlView = args[++i]; } }
            else if (args[i] == "-hidden") { Hidden = true; }
            else if (args[i] == "-genie") { genie = GenieTest = true; }
            else if (args[i] == "-motion") { MotionTest = true; }
            else if (args[i] == "-guard" && i + 2 < args.Length) { return Locker.Guard(args[i + 1], args[i + 2], i + 3 < args.Length); }     // while the lock screen is up
            else if (args[i] == "-lock" && i + 1 < args.Length) { lockTest = args[++i]; }      // a picture of the lock screen; nothing is locked
            else if (args[i] == "-pin" && i + 1 < args.Length) { LockData.Pretend(args[++i]); Locker.Testing = true; }      // for a picture of the page with a PIN set
            else if (args[i] == "-locklive" && i + 1 < args.Length) { lockLive = args[++i]; }
            else if (args[i] == "-restore") { ShowTaskbar(true); return 0; }
            else if (args[i] == "-icons" && i + 1 < args.Length) { return DesktopIcons(args[i + 1] == "show"); }
        }
        if (after > 0) { try { Process.GetProcessById(after).WaitForExit(8000); } catch (Exception) { } }

        bool first;
        using (var one = new Mutex(true, preview > 0 ? @"Local\JanOSDesktopPreview" : @"Local\JanOSDesktop", out first))
        {
            if (!first) { return 0; }
            if (preview == 0) { Hidden = false; }
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => Log.Write("error (kept running): " + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                Log.Write("error (stopped): " + e.ExceptionObject);
                if (preview == 0) { ShowTaskbar(true); }
            };
            Prefs.Load();
            Theme.Load();
            float scale;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) { scale = g.DpiY / 96f; }
            FilesWindow.UiScale = scale;
            bar = new MenuBar(preview > 0, scale);
            var dock = new DockBar(preview > 0, scale);
            bar.DockWindow = dock;
            dock.Bar = bar;
            if (preview > 0) { Preview(preview, shot, menu, controls, searchText, dock); if (timerSecs > 0) { bar.StartTimer(TimeSpan.FromSeconds(timerSecs)); } }
            else
            {
                Log.Write("started");
                ShowTaskbar(false);
                Application.ApplicationExit += (s, e) => { ShowTaskbar(true); Screens.Reset(); Log.Write("quit"); };
                Screens.Follow(true);
                Notify.Follow();
                // the apps are read a little after sign-in, when the PC is quieter, so the Apps grid opens at once
                var warm = new System.Windows.Forms.Timer { Interval = 12000 };
                warm.Tick += (s, e) => { warm.Stop(); warm.Dispose(); AppsGrid.Warm(scale); AppIndex.Refresh(); };
                warm.Start();
            }
            // janos sets this event to make it quit cleanly (a preview has its own, for tests)
            var quit = new EventWaitHandle(false, EventResetMode.ManualReset, preview > 0 ? @"Local\JanOSDesktopPreviewQuit" : @"Local\JanOSDesktopQuit");
            quit.Reset();
            // watched only once the menu bar has its window: a quit sent while starting then works at once
            // (BeginInvoke before that throws and would stop the program with an error)
            bool watching = false;
            Action watch = () =>
            {
                if (watching) { return; }
                watching = true;
                ThreadPool.RegisterWaitForSingleObject(quit, (s, timedOut) =>
                {
                    try { bar.BeginInvoke(new Action(Application.Exit)); }
                    catch (InvalidOperationException) { }
                }, null, -1, true);
            };
            if (bar.IsHandleCreated) { watch(); } else { bar.HandleCreated += (s, e) => watch(); }
            if (!Hidden) { dock.Show(); }
            else if (DockBar.PictureFile != null || Displays.Pretending) { dock.TestPicture(); }   // hidden: drawn off-screen for its picture only
            // windows pour into the Dock as they minimize (a preview only with -genie, for tests)
            if (!Hidden && (preview == 0 || genie)) { bar.HandleCreated += (s, e) => Genie.Start(bar, exe => dock.MinimizeTarget(exe)); if (bar.IsHandleCreated) { Genie.Start(bar, exe => dock.MinimizeTarget(exe)); } }
            if (preview == 0) { bar.HandleCreated += (s, e) => AppNap.Follow(); if (bar.IsHandleCreated) { AppNap.Follow(); } Application.ApplicationExit += (s, e) => AppNap.Stop(); }
            else if (napTest != null) { AppNap.Test(napTest); Application.ApplicationExit += (s, e) => AppNap.Stop(); }
            // red, yellow and green buttons on every app's windows (a preview only with -buttons, for tests)
            if (!Hidden && (preview == 0 || ButtonsTest)) { bar.HandleCreated += (s, e) => WindowButtons.Start(bar, scale); if (bar.IsHandleCreated) { WindowButtons.Start(bar, scale); } }
            Application.Run(bar);
            GC.KeepAlive(one);
        }
        return 0;
    }

    static void Preview(int seconds, string shot, bool menu, bool controls, string searchText, DockBar dock)
    {
        var t = new System.Windows.Forms.Timer { Interval = 900 };
        int step = 0;
        // hidden windows are not painted by Windows: with -motion they are painted as often as frames come
        var frames = new System.Windows.Forms.Timer { Interval = 16 };
        frames.Tick += (s, e) => SettingsWindow.PaintHidden();
        if (Hidden && MotionTest) { frames.Start(); }
        t.Tick += (s, e) =>
        {
            step++;
            if (step == 1 && searchText != null) { bar.OpenSearch(searchText); }
            else if (step == 1 && menu) { bar.OpenLogoMenu(); }
            else if (step == 1 && controls) { bar.OpenControl(controlView); }
            else if (step == 1 && noticesTest) { bar.ToggleNotices(); }
            if (step == 1 && lockLive != null) { LockData.Pretend(lockLive); Locker.Testing = true; Locker.Start(bar, bar.UiScale); Locker.Now(); }
            if (step == 1 && dockTo > 0) { dock.MoveTo(Displays.All[dockTo]); }
            if (step == 2 && plug != null) { Displays.Pretend(plug); bar.ScreensChanged(); }
            if (step == 1 && appsText != null) { AppsGrid.Test(appsText, bar.UiScale); }
            if (step == 1 && overviewTest) { OverviewWindow.Toggle(bar.UiScale); }
            if (step == 1 && filesPlace != null) { FilesWindow.Open(filesPlace, bar.UiScale); }
            if (step >= 1 && filesPlace != null && Hidden) { FilesWindow.PaintHidden(); }
            if (step == 3 && lookAt != null) { FilesWindow.TestLook(lookAt); }
            if (step == 1 && settingsPage != null) { SettingsWindow.Show(settingsPage, bar.UiScale); }
            if (step == 2 && previewClick.X >= 0) { SettingsWindow.ClickAt(previewClick); }
            if (Hidden && step >= 2) { SettingsWindow.PaintHidden(); }
            if (MotionTest && step >= 3 && step < 14) { SettingsWindow.TestMotion(step); ControlCenter.TestMotion(step); }
            if (step == (previewClick.X >= 0 ? 16 : filesPlace != null || appsText != null ? 6 : 3) && shot != null) { Shot(shot, dock); }
            if (step * 900 >= seconds * 1000) { t.Stop(); Application.Exit(); }
        };
        t.Start();
    }

    // a picture of JanOS Desktop's own windows only: the menu bar, the open menu and the Dock, one under the other
    static void Shot(string file, DockBar dock)
    {
        try
        {
            if (lockTest == "facesetup") { FaceSheet.Picture(file, bar.UiScale); return; }
            if (lockTest != null)
            {
                using (var lw = new LockWindow(Displays.Main, bar.UiScale, true)) using (var b = new Bitmap(lw.Width, lw.Height)) { lw.Test(lockTest); lw.CreateControl(); lw.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(file, ImageFormat.Png); }
                return;
            }
            // Settings open: its own drawing (other windows may be in front of it)
            if (protectTest != null) { if (protectTest == "banner") { Banner.Picture(file, bar.UiScale); } else { ProtectSheet.Picture(file, protectTest, bar.UiScale); } return; }
            if (Displays.Pretending && settingsPage == null) { Displays.Shot(file, MenuBar.All, dock); return; }
            if (ControlCenter.Picture(file) || NotificationCenter.Picture(file)) { return; }
            if (AppsGrid.Picture(file) || OverviewWindow.Picture(file) || QuickLook.Picture(file) || FilesWindow.Picture(file)) { return; }
            if (bar.SearchBounds.IsEmpty && SettingsWindow.Picture(file)) { return; }
            // Search open: a picture of it alone (it may cover the preview's menu bar)
            IntPtr alone = bar.SearchBounds.IsEmpty ? IntPtr.Zero : bar.SearchHandle;
            Native.RECT wr;
            if (alone != IntPtr.Zero && Native.GetWindowRect(alone, out wr))
            {
                using (var img = new Bitmap(wr.Right - wr.Left, wr.Bottom - wr.Top))
                using (var g = Graphics.FromImage(img))
                {
                    g.CopyFromScreen(wr.Left, wr.Top, 0, 0, img.Size, CopyPixelOperation.SourceCopy);
                    img.Save(file, ImageFormat.Png);
                }
                return;
            }
            var parts = new List<Rectangle> { bar.Bounds };
            if (!bar.LogoMenuBounds.IsEmpty) { parts.Add(bar.LogoMenuBounds); }
            var found = bar.SearchBounds;
            if (!found.IsEmpty) { parts.Add(found); }
            var settings = SettingsWindow.OpenBounds;
            if (!settings.IsEmpty) { parts.Add(settings); }
            parts.Add(dock.BodyBounds);
            int w = parts.Max(r => r.Width), h = parts.Sum(r => r.Height) + 20 * (parts.Count - 1);
            using (var img = new Bitmap(w, h))
            using (var g = Graphics.FromImage(img))
            {
                g.Clear(Color.FromArgb(90, 90, 96));
                int y = 0;
                foreach (var r in parts)
                {
                    int x = r == bar.Bounds ? 0 : (r == dock.BodyBounds || r == found || r == settings ? (w - r.Width) / 2 : r.Left - bar.Left);
                    g.CopyFromScreen(r.Location, new Point(x, y), r.Size, CopyPixelOperation.SourceCopy);
                    y += r.Height + 20;
                }
                img.Save(file, ImageFormat.Png);
            }
        }
        catch (Exception ex) { Log.Write("picture: " + ex.Message); }
    }

    // Hidden: the Windows taskbar is set to hide by itself first (so it keeps no space at the bottom of the screen),
    // and the file taskbar.txt notes that JanOS Desktop did that. Shown: it is set back, and the note removed.
    // -restore does the second, for when JanOS Desktop was stopped without quitting.
    static readonly string taskbarNote = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\taskbar.txt");

    public static void ShowTaskbar(bool show)
    {
        try
        {
            var a = new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)) };
            int state = Native.SHAppBarMessage(4, ref a).ToInt32();          // ABM_GETSTATE: 1 = hides by itself
            if (!show && (state & 1) == 0)
            {
                File.WriteAllText(taskbarNote, state.ToString(CultureInfo.InvariantCulture));
                a.lParam = new IntPtr(state | 1);
                Native.SHAppBarMessage(10, ref a);                            // ABM_SETSTATE
            }
            else if (show && File.Exists(taskbarNote))
            {
                int before;
                if (int.TryParse(File.ReadAllText(taskbarNote).Trim(), out before)) { a.lParam = new IntPtr(before); Native.SHAppBarMessage(10, ref a); }
                File.Delete(taskbarNote);
            }
        }
        catch (Exception ex) { Log.Write("taskbar: " + ex.Message); }
        foreach (string cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            IntPtr h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero) { Native.ShowWindow(h, show ? 5 : 0); }
        }
    }

    // Like right-click on the desktop > View > Show desktop icons: Explorer changes it at once and remembers it.
    public static int DesktopIcons(bool show)
    {
        IntPtr list = DesktopList();
        if (list == IntPtr.Zero) { return 2; }
        if (Native.IsWindowVisible(list) != show) { Native.SendMessage(GetParent(list), 0x111, new IntPtr(0x7402), IntPtr.Zero); }
        return 0;
    }
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);

    public static IntPtr DesktopList()
    {
        IntPtr view = Native.FindWindowEx(Native.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr w = IntPtr.Zero;
        while (view == IntPtr.Zero && (w = Native.FindWindowEx(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
        {
            view = Native.FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
        }
        return view == IntPtr.Zero ? IntPtr.Zero : Native.FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
    }

    // Explorer shows its taskbar again after some changes (its auto-hide setting, a new screen): hidden again here,
    // from the Dock's 4-second check (two window lookups, nothing more)
    public static void KeepTaskbarHidden()
    {
        foreach (string cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            IntPtr h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero) { if (Native.IsWindowVisible(h)) { Native.ShowWindow(h, 0); } }
        }
    }

    public static string Duration(TimeSpan t)
    {
        if (t.TotalSeconds < 60) { return (int)Math.Round(t.TotalSeconds) + " s"; }
        if (t.TotalHours < 1) { return (int)t.TotalMinutes + " min" + (t.Seconds > 0 ? " " + t.Seconds + " s" : ""); }
        return (int)t.TotalHours + " h" + (t.Minutes > 0 ? " " + t.Minutes + " min" : "");
    }

    public static void DrawMagnifier(Graphics g, Rectangle r, Color c, float scale)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float w = Math.Max(1.5f, 1.6f * scale), d = r.Width * 0.68f;
        using (var p = new Pen(c, w))
        {
            g.DrawEllipse(p, r.X, r.Y, d, d);
            p.StartCap = LineCap.Round;
            p.EndCap = LineCap.Round;
            g.DrawLine(p, r.X + d * 0.86f, r.Y + d * 0.86f, r.Right - w / 2, r.Bottom - w / 2);
        }
    }

    public static void DrawStopwatch(Graphics g, Rectangle r, Color c, float scale)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = new Pen(c, Math.Max(1.2f, 1.4f * scale)))
        {
            var face = new RectangleF(r.X, r.Y + r.Height * 0.14f, r.Width, r.Height * 0.86f);
            g.DrawEllipse(p, face);
            float cx = face.X + face.Width / 2, cy = face.Y + face.Height / 2;
            g.DrawLine(p, cx, cy, cx, face.Y + face.Height * 0.24f);
            g.DrawLine(p, cx - r.Width * 0.16f, r.Y, cx + r.Width * 0.16f, r.Y);
        }
    }

    // JanOS's own parts by name: the Dock (janos:apps, janos:calendar), hot corners and Search open them
    public static void Part(string name)
    {
        if (bar == null) { return; }
        switch (name.ToLowerInvariant())
        {
            case "apps": AppsGrid.Toggle(bar.UiScale); break;
            case "overview": OverviewWindow.Toggle(bar.UiScale); break;
            case "files": FilesWindow.Bring(bar.UiScale); break;
            case "calendar": case "notices": bar.ToggleNotices(); break;
            case "search": bar.ToggleSearch(); break;
            case "desktop": ToggleDesktop(); break;
            case "lock": Locker.Now(); break;
            case "display": Native.PostMessage(new IntPtr(0xFFFF), 0x112, new IntPtr(0xF170), new IntPtr(2)); break;   // the display goes off until a key or the mouse
            default: Log.Write("no such part: " + name); break;
        }
    }

    public static void RunJanOS(string args)
    {
        string janos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\app\janos.cmd");
        Apps.Open(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/k \"\"" + janos + "\" " + args + "\"");
    }

    static string AppDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\app"); } }
    static readonly string stateFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\state.json");

    public static ProcessStartInfo JanOSCommand(string args)
    {
        return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(AppDir, @"src\janos.ps1") + "\" " + args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WindowStyle = ProcessWindowStyle.Hidden, StandardOutputEncoding = Encoding.UTF8
        };
    }

    // a janos command with no window; done gets its exit code and what it wrote (on a pool thread). It is stopped after
    // two minutes, unless wait is -1 (no limit, for a command that waits for Windows, like windows-update).
    public static void RunHidden(string args, Action<int, string> done, int wait = 600000)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            int code = -1;
            string output = "";
            try
            {
                using (var pr = Process.Start(JanOSCommand(args)))
                {
                    var said = pr.StandardOutput.ReadToEndAsync();
                    var err = pr.StandardError.ReadToEndAsync();
                    bool ended = pr.WaitForExit(wait);
                    if (!ended) { try { pr.Kill(); } catch (Exception) { } Log.Write("janos " + args + ": stopped, it took too long"); }
                    // a program it started can hold the two texts open: they are not waited for longer than a moment
                    System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { said, err }, 3000);
                    output = (said.IsCompleted ? said.Result : "") + (err.IsCompleted ? err.Result : "");
                    code = ended ? pr.ExitCode : -1;
                }
            }
            catch (Exception ex) { output = ex.Message; }
            try { done(code, output); } catch (Exception ex) { Log.Write("janos " + args + ": " + ex.Message); }
        });
    }

    // a top-level value in JanOS's state.json: a string as it is, true/false as "true"/"false", otherwise null
    public static string StateValue(string key)
    {
        try
        {
            if (!File.Exists(stateFile)) { return null; }
            var m = Regex.Match(File.ReadAllText(stateFile), "\"" + Regex.Escape(key) + "\"\\s*:\\s*(?:\"([^\"]*)\"|(true|false))");
            if (!m.Success) { return null; }
            return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        }
        catch (Exception) { return null; }
    }

    public static bool StateHas(string key, string value) { return string.Equals(StateValue(key), value, StringComparison.OrdinalIgnoreCase); }

    // the installed JanOS's version, from its common.ps1
    public static string JanOSVersion()
    {
        try
        {
            var m = Regex.Match(File.ReadAllText(Path.Combine(AppDir, @"src\common.ps1")), @"\$JanOSVersion\s*=\s*'([^']+)'");
            if (m.Success) { return m.Groups[1].Value; }
        }
        catch (Exception) { }
        return StateValue("Version") ?? "?";
    }

    // the clock format or first weekday changed: read Windows' formats again (the menu bar's clock uses them)
    public static void LocaleChanged()
    {
        try
        {
            CultureInfo.CurrentCulture.ClearCachedData();
            Thread.CurrentThread.CurrentCulture = new CultureInfo(CultureInfo.CurrentCulture.Name, true);
            TimeZoneInfo.ClearCachedData();
        }
        catch (Exception ex) { Log.Write("formats: " + ex.Message); }
        if (bar != null) { bar.Invalidate(); }
    }

    public static void RestartSelf()
    {
        Apps.Open(Application.ExecutablePath, "-after " + Process.GetCurrentProcess().Id);
        Application.Exit();
    }

    public static void ToggleDesktop()
    {
        object shell = null;
        try
        {
            Type t = Type.GetTypeFromProgID("Shell.Application");
            shell = Activator.CreateInstance(t);
            t.InvokeMember("ToggleDesktop", BindingFlags.InvokeMethod, null, shell, null);
        }
        catch (Exception ex) { Log.Write("show desktop: " + ex.Message); }
        finally { if (shell != null) { Marshal.ReleaseComObject(shell); } }
    }
}

// ---------------------------------------------------------------- the lock screen
// JanOS's own lock screen: the clock over the wallpaper on every screen, opened with a PIN, a finger or a face. It is off
// until someone turns it on (Settings > Lock Screen), and Windows+L stays Windows' own. It is a window of this program,
// not Windows' protected screen, so whenever something unexpected happens (five wrong tries, another window that comes to
// the front, JanOS Desktop ending) Windows' own lock takes over. Signing in to Windows opens this one too.

// The PIN and the numbers that describe a face, encrypted by Windows for this account. The PIN itself is not kept, only
// a slow hash of it; pictures are never kept.
static class LockData
{
    public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\lock.dat");
    static readonly byte[] purpose = Encoding.ASCII.GetBytes("JanOS lock screen 1");
    const int Rounds = 300000;
    static byte[] salt = new byte[0], hash = new byte[0];
    public static int Digits;
    public static List<float[]> Faces = new List<float[]>();
    public static float Straight = 0.5f;     // where the nose is between the eyes when looking straight ahead
    public static int Side = 1;              // 1: the nose goes to larger numbers when the head turns left, -1: a camera that mirrors
    static bool loaded;

    // a test's own PIN, in memory only
    public static void Pretend(string pin) { loaded = true; salt = new byte[16]; hash = Hash(pin, salt); Digits = pin.Length; }

    public static bool HasPin { get { Load(); return hash.Length == 32 && Digits > 0; } }
    public static bool HasFace { get { Load(); return Faces.Count > 0; } }

    public static void Load()
    {
        if (loaded) { return; }
        loaded = true;
        if (!File.Exists(FilePath)) { return; }
        try { Read(System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(FilePath), purpose, System.Security.Cryptography.DataProtectionScope.CurrentUser)); }
        catch (Exception ex) { Log.Write("lock screen: its file cannot be read, so Windows' own lock is used: " + ex.Message); Empty(); }
    }

    static void Empty() { salt = new byte[0]; hash = new byte[0]; Digits = 0; Faces = new List<float[]>(); Straight = 0.5f; Side = 1; }

    static void Read(byte[] b)
    {
        using (var r = new BinaryReader(new MemoryStream(b)))
        {
            if (r.ReadInt32() != 1) { throw new InvalidDataException("another version"); }
            Digits = r.ReadInt32();
            salt = r.ReadBytes(16);
            hash = r.ReadBytes(32);
            Straight = r.ReadSingle();
            Side = r.ReadInt32();
            var l = new List<float[]>();
            for (int n = r.ReadInt32(); n > 0; n--) { var f = new float[r.ReadInt32()]; for (int i = 0; i < f.Length; i++) { f[i] = r.ReadSingle(); } l.Add(f); }
            Faces = l;
        }
    }

    static bool Save()
    {
        try
        {
            var m = new MemoryStream();
            var w = new BinaryWriter(m);
            w.Write(1); w.Write(Digits); w.Write(salt); w.Write(hash); w.Write(Straight); w.Write(Side); w.Write(Faces.Count);
            foreach (var f in Faces) { w.Write(f.Length); foreach (float v in f) { w.Write(v); } }
            w.Flush();
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllBytes(FilePath, System.Security.Cryptography.ProtectedData.Protect(m.ToArray(), purpose, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            return true;
        }
        catch (Exception ex) { Log.Write("lock screen not saved: " + ex.Message); return false; }
    }

    // PBKDF2 with SHA-256, done by Windows' own crypto: many times faster than .NET's, so it can count more rounds
    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptOpenAlgorithmProvider(out IntPtr alg, string name, string by, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptCloseAlgorithmProvider(IntPtr alg, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDeriveKeyPBKDF2(IntPtr alg, byte[] secret, int secretSize, byte[] salt, int saltSize, ulong rounds, byte[] key, int keySize, int flags);
    static byte[] Hash(string pin, byte[] with)
    {
        IntPtr alg;
        if (BCryptOpenAlgorithmProvider(out alg, "SHA256", null, 8) != 0) { throw new InvalidOperationException("Windows' crypto did not open"); }
        try
        {
            var secret = Encoding.UTF8.GetBytes(pin);
            var key = new byte[32];
            if (BCryptDeriveKeyPBKDF2(alg, secret, secret.Length, with, with.Length, Rounds, key, key.Length, 0) != 0) { throw new InvalidOperationException("Windows' crypto did not work"); }
            return key;
        }
        finally { BCryptCloseAlgorithmProvider(alg, 0); }
    }

    public static bool SetPin(string pin)
    {
        Load();
        var s = new byte[16];
        using (var r = new System.Security.Cryptography.RNGCryptoServiceProvider()) { r.GetBytes(s); }
        salt = s;
        hash = Hash(pin, s);
        Digits = pin.Length;
        return Save();
    }

    public static bool Check(string pin)
    {
        if (!HasPin || pin == null) { return false; }
        var h = Hash(pin, salt);
        int d = 0;
        for (int i = 0; i < 32; i++) { d |= h[i] ^ hash[i]; }     // takes the same time however much is right
        return d == 0;
    }

    public static bool SetFaces(List<float[]> faces, float straight, int side) { Load(); Faces = faces; Straight = straight; Side = side; return Save(); }
    public static void Erase() { Empty(); loaded = true; try { File.Delete(FilePath); } catch (Exception ex) { Log.Write("lock screen: " + ex.Message); } }

    // why a new PIN is not good enough (null: it is)
    public static string Weak(string pin)
    {
        if (pin.Length < 4 || pin.Length > 12 || !pin.All(c => c >= '0' && c <= '9')) { return "A PIN has 4 to 12 digits."; }
        if (pin.All(c => c == pin[0])) { return "All digits are the same: too easy to guess."; }
        bool up = true, down = true;
        for (int i = 1; i < pin.Length; i++) { if (pin[i] != pin[i - 1] + 1) { up = false; } if (pin[i] != pin[i - 1] - 1) { down = false; } }
        return up || down ? "Digits in a row like 1234 are too easy to guess." : null;
    }
}

// The fingerprint reader, asked through Windows' own biometric service. Windows compares the finger and only says whose
// it is; JanOS never sees a print. The fingers are the ones added in Windows' sign-in options.
static class Finger
{
    [StructLayout(LayoutKind.Sequential)] struct IDENTITY { public int Type; public int Size; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 68)] public byte[] Data; }
    [DllImport("winbio.dll")] static extern int WinBioEnumBiometricUnits(uint factor, out IntPtr list, out IntPtr count);
    [DllImport("winbio.dll")] static extern int WinBioFree(IntPtr p);
    [DllImport("winbio.dll")] static extern int WinBioGetEnrolledFactors(ref IDENTITY who, out uint factors);
    [DllImport("winbio.dll")] static extern int WinBioOpenSession(uint factor, uint pool, uint flags, IntPtr units, IntPtr count, IntPtr database, out uint session);
    [DllImport("winbio.dll")] static extern int WinBioCloseSession(uint session);
    [DllImport("winbio.dll")] static extern int WinBioCancel(uint session);
    [DllImport("winbio.dll")] static extern int WinBioIdentify(uint session, out int unit, out IDENTITY who, out byte finger, out int reject);

    static IDENTITY Me()
    {
        var id = new IDENTITY { Type = 3, Data = new byte[68] };
        using (var u = System.Security.Principal.WindowsIdentity.GetCurrent()) { id.Size = u.User.BinaryLength; u.User.GetBinaryForm(id.Data, 0); }
        return id;
    }

    public static bool Reader()
    {
        IntPtr p = IntPtr.Zero, n;
        try { return WinBioEnumBiometricUnits(8, out p, out n) == 0 && n.ToInt64() > 0; }
        catch (Exception) { return false; }
        finally { if (p != IntPtr.Zero) { WinBioFree(p); } }
    }

    // whether this account has a finger in Windows
    public static bool Added()
    {
        try { var me = Me(); uint f; return WinBioGetEnrolledFactors(ref me, out f) == 0 && (f & 8) != 0; }
        catch (Exception) { return false; }
    }

    static uint session;
    static int run;

    // waits for a finger on its own thread; said(true): this account's, said(false): someone else's or not known
    public static void Listen(Action<bool> said)
    {
        int mine = Interlocked.Increment(ref run);
        var t = new Thread(() =>
        {
            uint s = 0;
            int odd = 0;
            try
            {
                int hr = WinBioOpenSession(8, 1, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out s);
                if (hr != 0) { Log.Write("fingerprint reader: 0x" + hr.ToString("X8", CultureInfo.InvariantCulture)); return; }
                session = s;
                var me = Me();
                while (run == mine && odd < 5)
                {
                    int unit, reject;
                    IDENTITY who;
                    byte finger;
                    hr = WinBioIdentify(s, out unit, out who, out finger, out reject);
                    if (run != mine) { return; }
                    if (hr == 0) { said(who.Type == 3 && who.Size == me.Size && who.Data.Take(me.Size).SequenceEqual(me.Data.Take(me.Size))); odd = 0; }
                    else if (hr == unchecked((int)0x80098003) || hr == unchecked((int)0x80098005)) { said(false); odd = 0; }     // not known
                    else if (hr == unchecked((int)0x80098008)) { continue; }                                                   // a bad reading: again
                    else { odd++; Log.Write("fingerprint reader: 0x" + hr.ToString("X8", CultureInfo.InvariantCulture)); Thread.Sleep(700); }
                }
            }
            catch (Exception ex) { Log.Write("fingerprint reader: " + ex.Message); }
            finally { if (s != 0) { try { WinBioCloseSession(s); } catch (Exception) { } if (session == s) { session = 0; } } }
        });
        t.IsBackground = true;
        t.Name = "Fingerprint";
        t.Start();
    }

    public static void Stop() { Interlocked.Increment(ref run); uint s = session; if (s != 0) { try { WinBioCancel(s); } catch (Exception) { } } }
}

// While locked every key comes here and goes nowhere else (Windows keeps only Ctrl+Alt+Del and Windows+L for itself).
static class LockKeys
{
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct KEY { public uint Vk, Scan, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    static readonly HookProc proc = OnKey;
    static readonly HashSet<uint> held = new HashSet<uint>();
    static IntPtr hook;
    static uint thread;
    static Action<int> pressed;

    public static bool Start(Action<int> key)
    {
        pressed = key;
        held.Clear();
        var ready = new ManualResetEvent(false);
        var t = new Thread(() =>
        {
            thread = GetCurrentThreadId();
            hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
            ready.Set();
            if (hook == IntPtr.Zero) { return; }
            Application.Run();
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        });
        t.IsBackground = true;
        t.Priority = ThreadPriority.AboveNormal;
        t.Name = "Lock screen keys";
        t.Start();
        ready.WaitOne(3000);
        return hook != IntPtr.Zero;
    }

    public static void Stop() { if (hook != IntPtr.Zero) { PostThreadMessage(thread, 0x12, IntPtr.Zero, IntPtr.Zero); } }

    static IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code != 0) { return CallNextHookEx(hook, code, w, l); }
        var k = (KEY)Marshal.PtrToStructure(l, typeof(KEY));
        // volume and media keys, and the key without meaning JanOS sends to come to the front, go on as always
        if (k.Vk >= 0xAD && k.Vk <= 0xB3 || k.Vk == 0xE8) { return CallNextHookEx(hook, code, w, l); }
        int message = w.ToInt32();
        if (message == 0x100 || message == 0x104)
        {
            bool again = !held.Add(k.Vk);
            if (!again || k.Vk == 8) { pressed((int)k.Vk); }
            return new IntPtr(1);
        }
        // a key that was already down when the screen was locked is let go for Windows too
        return held.Remove(k.Vk) ? new IntPtr(1) : CallNextHookEx(hook, code, w, l);
    }
}

static class Locker
{
    static readonly List<LockWindow> windows = new List<LockWindow>();
    static Control ui;
    static float scale;
    static Process guard;
    static EventWaitHandle opened;
    static Native.WinEventProc frontProc;
    static IntPtr frontHook;
    static System.Windows.Forms.Timer second, idle;
    static int wrong, wrongFingers, lockedAt, lost;
    static bool handedOver, forget, checking, windowsLocked;
    static int handedAt, missedFaces;
    static string typed = "";

    public static bool Locked { get; private set; }
    public static bool Chosen { get { return Prefs.Get("lock_janos", "0") == "1"; } }
    public static bool Ready { get { return (Chosen || Testing) && LockData.HasPin; } }
    public static bool Testing;     // a preview's -locklive: locks with a pretended PIN, and only notes when Windows would lock
    public static bool UseFinger { get { return Prefs.Get("lock_finger", "1") != "0"; } }
    public static bool UseFace { get { return Prefs.Get("lock_face", "1") != "0" && LockData.HasFace && FaceModel.Has; } }
    public static bool TurnHead { get { return Prefs.Get("lock_turn", "1") != "0"; } }

    public static void Start(Control window, float s)
    {
        ui = window;
        scale = s;
        SystemEvents.SessionSwitch += OnSession;
        idle = new System.Windows.Forms.Timer();
        idle.Tick += (o, e) => WhenIdle();
        Choices();
    }

    // every Lock button: JanOS's lock screen when it is on, else Windows' own
    public static void Now()
    {
        if (Locked) { return; }
        if (!Ready || ui == null) { Native.LockWorkStation(); return; }
        try { Lock(); }
        catch (Exception ex) { Log.Write("lock screen: " + ex); Native.LockWorkStation(); if (Locked) { HandOver("it did not open"); } }
    }

    static void Lock()
    {
        string name = @"Local\JanOSUnlock-" + Guid.NewGuid().ToString("N");
        opened = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        guard = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "-guard " + Process.GetCurrentProcess().Id + " " + name + (Testing ? " test" : "")) { UseShellExecute = false });
        if (AppsGrid.IsOpen) { AppsGrid.CloseNow(); }
        if (OverviewWindow.IsOpen) { OverviewWindow.CloseNow(); }
        Locked = true;
        handedOver = false;
        wrong = wrongFingers = lost = missedFaces = 0;
        typed = "";
        lockedAt = Environment.TickCount;
        HotCorner.FullScreen(true);
        Cover();
        Main.Front();
        if (!LockKeys.Start(vk => Ui(() => Key(vk)))) { HandOver("the keyboard could not be held"); return; }
        var g = guard;
        g.EnableRaisingEvents = true;
        g.Exited += (o, e) => Ui(() => { if (Locked && !handedOver && g == guard) { HandOver("its guard ended"); } });
        if (g.HasExited) { HandOver("its guard ended"); return; }
        frontProc = (hook, ev, h, obj, child, thread, time) => { if (Locked && !Mine(h)) { Regain(); } };
        frontHook = Native.SetWinEventHook(3, 3, IntPtr.Zero, frontProc, 0, 0, 0);
        second = new System.Windows.Forms.Timer { Interval = 1000 };
        second.Tick += (o, e) => Second();
        second.Start();
        SystemEvents.DisplaySettingsChanged += OnDisplay;
        if (UseFinger && Finger.Added()) { Finger.Listen(ok => Ui(() => Touched(ok))); }
        Log.Write("locked with JanOS's lock screen");
    }

    static LockWindow Main { get { return windows.Count > 0 ? windows[0] : null; } }
    static void Ui(Action a) { try { ui.BeginInvoke(a); } catch (Exception) { } }

    // one window on every screen; the first has the name, PIN and face
    static void Cover()
    {
        var old = windows.ToList();
        windows.Clear();
        var here = Displays.Here;
        foreach (var s in Displays.All.OrderByDescending(r => r == here)) { windows.Add(new LockWindow(s, scale, windows.Count == 0)); }
        foreach (var w in windows) { w.Show(); w.OnTop(); }
        foreach (var w in old) { w.Close(); w.Dispose(); }
    }

    static void OnDisplay(object s, EventArgs e) { if (Locked) { Cover(); Main.Front(); } }

    static bool Mine(IntPtr h)
    {
        if (windows.Any(w => w.IsHandleCreated && w.Handle == h)) { return true; }
        return false;
    }

    // another window came to the front: this one comes back, and if it cannot, Windows locks
    static void Regain()
    {
        if (handedOver || !Locked || windows.Count == 0 || windows.Any(w => w.IsDisposed)) { return; }      // disposed: JanOS Desktop is ending, and its guard locks Windows
        lost++;
        foreach (var w in windows) { w.OnTop(); }
        Main.Front();
        if (lost > 6) { HandOver("other windows keep coming to the front"); }
    }

    static void Second()
    {
        if (Locked && handedOver && !windowsLocked && Environment.TickCount - handedAt > 8000) { handedOver = false; lost = 0; Main.Say(""); Main.Front(); }     // Windows did not lock after all
        if (!Locked || handedOver || windows.Any(w => w.IsDisposed)) { return; }
        IntPtr h = Native.GetForegroundWindow();
        // Windows' own secure screens have no window here (zero): they need nothing from us
        if (h != IntPtr.Zero && !Mine(h)) { Regain(); if (!Mine(Native.GetForegroundWindow()) && ++lost > 3) { HandOver("another window is in front"); } }
        else if (lost > 0) { lost--; }
        foreach (var w in windows) { w.OnTop(); w.Tick(); }
    }

    // Windows' own lock takes over; signing in there opens this one too
    static void HandOver(string why)
    {
        if (handedOver) { return; }
        Log.Write("lock screen: Windows' own lock takes over: " + why);
        Rest();
        handedOver = true;
        windowsLocked = false;
        handedAt = Environment.TickCount;
        if (Testing) { Log.Write("lock test: Windows would lock now"); handedOver = false; Open("test: " + why); return; }
        if (Native.LockWorkStation()) { Main.Say("Sign in to Windows to go on"); return; }
        // Windows does not lock on this PC (a rule of its administrator): this one stays, and waits a minute
        handedOver = false;
        blockedUntil = Environment.TickCount + 60000;
        Main.Say("Wait a minute, then try again");
    }
    static int blockedUntil;
    static bool Blocked { get { return blockedUntil != 0 && blockedUntil - Environment.TickCount > 0; } }

    static void OnSession(object s, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) { Ui(() => { windowsLocked = true; if (Locked) { Rest(); } }); }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            Ui(() =>
            {
                windowsLocked = false;
                if (forget) { forget = false; LockData.Erase(); Prefs.Set("lock_janos", "0"); Log.Write("lock screen: PIN and face removed after signing in to Windows"); }
                if (Locked) { Open("signed in to Windows"); }
            });
        }
    }

    // a forgotten PIN: Windows checks who it is, then the PIN and face are removed
    public static void Forget() { forget = true; if (!Native.LockWorkStation()) { forget = false; } }

    static void Rest() { FaceUnlock.Stop(); if (Main != null) { Main.Asleep(); } typed = ""; }

    static void Open(string how)
    {
        if (!Locked) { return; }
        Log.Write("lock screen opened: " + how);
        Locked = false;
        opened.Set();
        LockKeys.Stop();
        Finger.Stop();
        FaceUnlock.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplay;
        if (frontHook != IntPtr.Zero) { Native.UnhookWinEvent(frontHook); frontHook = IntPtr.Zero; }
        if (second != null) { second.Stop(); second.Dispose(); second = null; }
        HotCorner.FullScreen(false);
        guard = null;
        blockedUntil = 0;
        typed = "";
        var gone = windows.ToList();
        windows.Clear();
        foreach (var w in gone) { w.FadeOut(); }
        Choices();
    }

    // ---- keys, clicks, fingers and faces
    public static void Key(int vk)
    {
        if (!Locked || handedOver) { return; }
        if (vk == 0x1B) { Rest(); Main.Show2(typed); return; }
        Wake(true);
        if (vk >= 0x60 && vk <= 0x69) { vk -= 0x30; }
        if (vk >= 0x30 && vk <= 0x39 && typed.Length < 12) { typed += (char)vk; Main.Show2(typed); if (typed.Length == LockData.Digits) { Try(); } }
        else if (vk == 8 && typed.Length > 0) { typed = typed.Substring(0, typed.Length - 1); Main.Show2(typed); }
        else if (vk == 0x0D && typed.Length > 0) { Try(); }
    }

    public static void Wake(bool face)
    {
        if (!Locked || handedOver) { return; }
        bool first = Main.WakeUp();
        // the person who just locked is still in front of the camera: the face counts only from the first key or click on
        if (face && first && UseFace && Environment.TickCount - lockedAt > 1500) { LookForFace(); }
    }

    public static void LookForFace()
    {
        if (!UseFace || Blocked || handedOver || missedFaces >= 5) { return; }
        Main.Face(1, "Looking for your face\u2026");
        FaceUnlock.Start(TurnHead, (state, text) => Ui(() =>
        {
            if (!Locked || handedOver) { return; }
            if (state == 3) { Main.Face(3, "Welcome back"); Open("face"); }
            else { if (state == 0 && ++missedFaces >= 5) { text = "Face unlock is off now. Enter your PIN"; } Main.Face(state, text); }
        }));
    }

    static void Try()
    {
        if (Blocked) { typed = ""; Main.Wrong("Wait a minute, then try again"); return; }
        if (checking) { return; }      // digits typed meanwhile are kept, and checked after it
        string pin = typed;
        typed = "";
        checking = true;
        // the slow hash is counted away from the screen, so nothing stops moving
        ThreadPool.QueueUserWorkItem(_ =>
        {
            bool ok = false;
            try { ok = LockData.Check(pin); } catch (Exception ex) { Log.Write("lock screen: " + ex.Message); }
            Ui(() =>
            {
                checking = false;
                if (!Locked || handedOver) { return; }
                if (ok) { Main.Face(3, "Welcome back"); Open("PIN"); return; }
                wrong++;
                int left = 5 - wrong;
                Main.Wrong(left > 0 ? "Wrong PIN. " + left + (left == 1 ? " try left" : " tries left") : "Too many tries");
                if (left <= 0) { wrong = 0; HandOver("five wrong PINs"); }
                else if (typed.Length > 0) { Main.Show2(typed); if (typed.Length == LockData.Digits) { Try(); } }
            });
        });
    }

    static void Touched(bool ok)
    {
        if (!Locked || handedOver) { return; }
        if (ok) { Main.WakeUp(); Main.Face(3, "Welcome back"); Open("fingerprint"); return; }
        Main.WakeUp();
        if (++wrongFingers >= 5) { Finger.Stop(); Main.Wrong("Fingerprint is off now. Enter your PIN"); }
        else { Main.Wrong("Finger not recognized"); }
    }

    public static void WindowsSignIn() { HandOver("chosen"); }

    // ---- locking by itself after a while without keys and mouse; the wait is worked out, nothing is checked in between
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUT { public int cbSize; public uint dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUT l);
    [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level, IntPtr input, int inSize, out uint state, int outSize);

    public static void Choices()
    {
        if (idle == null) { return; }
        idle.Stop();
        if (Ready && !Locked && Minutes > 0) { idle.Interval = 1000 * 60 * Minutes; WhenIdle(); }
    }
    public static int Minutes { get { return Prefs.GetInt("lock_idle", 0, 0, 240); } }

    static void WhenIdle()
    {
        idle.Stop();
        if (!Ready || Locked || Minutes == 0) { return; }
        var l = new LASTINPUT { cbSize = 8 };
        GetLastInputInfo(ref l);
        long still = unchecked((uint)Environment.TickCount - l.dwTime), wait = Minutes * 60000L;
        uint state;
        bool video = CallNtPowerInformation(16, IntPtr.Zero, 0, out state, 4) == 0 && (state & 2) != 0;     // a video or a call keeps the display on
        if (still >= wait && !video) { Now(); return; }
        idle.Interval = (int)Math.Max(1000, still >= wait ? 60000 : wait - still + 200);
        idle.Start();
    }

    // the guard: a second copy of this program that only waits. If JanOS Desktop ends while the screen is locked,
    // Windows locks.
    public static int Guard(string pid, string name, bool test)
    {
        try
        {
            using (var ok = EventWaitHandle.OpenExisting(name))
            using (var p = Process.GetProcessById(int.Parse(pid, CultureInfo.InvariantCulture)))
            using (var end = new ManualResetEvent(false))
            {
                end.SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(p.Handle, false);
                if (WaitHandle.WaitAny(new WaitHandle[] { ok, end }) == 0) { return 0; }
                if (ok.WaitOne(0)) { return 0; }
            }
        }
        catch (Exception) { }
        if (test) { Log.Write("lock test: the guard would lock Windows now"); } else { Native.LockWorkStation(); }
        return 1;
    }
}

// The lock screen's window on one screen.
class LockWindow : Form
{
    readonly Rectangle screen;
    readonly float scale;
    readonly bool main;
    readonly Bitmap clear, soft;
    readonly Anim awake = new Anim(0), shake = new Anim(0), gone = new Anim(0), ring = new Anim(0);
    readonly Font clockFont, dateFont, nameFont, textFont, smallFont, keyFont, iconFont;
    readonly List<KeyValuePair<Rectangle, int>> hot = new List<KeyValuePair<Rectangle, int>>();
    Rectangle middle;         // what changes while typing and looking
    string typed = "", said = "", clock = "";
    int face;                 // 0 not looking, 1 looking, 2 turn the head, 3 known
    bool keypad, leaving;
    Point mouse = new Point(-1, -1), lastMouse;
    int since = Environment.TickCount, used = Environment.TickCount;

    int S(float v) { return (int)Math.Round(v * scale); }

    public LockWindow(Rectangle screen, float scale, bool main)
    {
        this.screen = screen;
        this.scale = scale;
        this.main = main;
        Text = "JanOS Lock Screen";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.Black;
        Bounds = Program.Hidden ? new Rectangle(-32000, -32000, screen.Width, screen.Height) : screen;
        clear = Wallpaper.Strip(screen, screen.Height);
        soft = Wallpaper.Backdrop(screen, Color.FromArgb(70, 0, 0, 0));
        // a soft shade behind the clock, so it reads well on a light picture too
        using (var g = Graphics.FromImage(clear)) using (var shade = new LinearGradientBrush(new Rectangle(0, -1, screen.Width, screen.Height * 45 / 100 + 2), Color.FromArgb(96, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), LinearGradientMode.Vertical)) { g.FillRectangle(shade, 0, 0, screen.Width, screen.Height * 45 / 100); }
        int foot = Math.Max(1, screen.Height * 18 / 100);
        using (var g = Graphics.FromImage(clear)) using (var shade = new LinearGradientBrush(new Rectangle(0, screen.Height - foot - 1, screen.Width, foot + 2), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(110, 0, 0, 0), LinearGradientMode.Vertical)) { g.FillRectangle(shade, 0, screen.Height - foot, screen.Width, foot); }
        clockFont = new Font("Segoe UI Semibold", S(118), GraphicsUnit.Pixel);
        dateFont = new Font("Segoe UI Semibold", S(25), GraphicsUnit.Pixel);
        nameFont = new Font("Segoe UI Semibold", S(19), GraphicsUnit.Pixel);
        textFont = new Font("Segoe UI", S(16), GraphicsUnit.Pixel);
        smallFont = new Font("Segoe UI", S(14.5f), GraphicsUnit.Pixel);
        keyFont = new Font("Segoe UI", S(25), GraphicsUnit.Pixel);
        iconFont = new Font(Glyphs.IconFont, S(17), GraphicsUnit.Pixel);
        clock = ClockText();
        lastMouse = Cursor.Position;
        middle = new Rectangle(0, screen.Height * 29 / 100, screen.Width, screen.Height - screen.Height * 29 / 100);
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x8; return cp; } }
    protected override void Dispose(bool all)
    {
        if (all) { foreach (var d in new IDisposable[] { clear, soft, clockFont, dateFont, nameFont, textFont, smallFont, keyFont, iconFont }) { d.Dispose(); } }
        base.Dispose(all);
    }
    protected override void OnFormClosing(FormClosingEventArgs e) { if (Locker.Locked && e.CloseReason == CloseReason.UserClosing && Owned()) { e.Cancel = true; } base.OnFormClosing(e); }
    bool Owned() { return Native.GetForegroundWindow() == Handle && Visible && !leaving; }

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    public void OnTop() { if (IsHandleCreated && !Program.Hidden) { SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); } }
    public void Front() { if (!Program.Hidden) { Activate(); WinKey.Front(Handle); } }

    static string ClockText()
    {
        string t = DateTime.Now.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern, CultureInfo.CurrentCulture);
        // large clocks go without AM and PM
        foreach (string d in new[] { CultureInfo.CurrentCulture.DateTimeFormat.AMDesignator, CultureInfo.CurrentCulture.DateTimeFormat.PMDesignator }) { if (d.Length > 0) { t = t.Replace(d, ""); } }
        return t.Trim();
    }

    public void Tick()
    {
        string c = ClockText();
        if (c != clock) { clock = c; Invalidate(); }
        // left alone for a while: only the clock again
        if (main && awake.Target > 0 && Environment.TickCount - used > 25000) { Locker.Key(0x1B); }
    }

    // ---- what the others tell it
    public bool WakeUp()
    {
        used = Environment.TickCount;
        if (awake.Target > 0) { return false; }
        if (awake.Go(1, 260)) { Motion.Run(Step); } else { awake.Set(1); Invalidate(); }
        return true;
    }

    public void Asleep()
    {
        typed = said = "";
        face = 0;
        keypad = false;
        if (awake.Go(0, 260)) { Motion.Run(Step); } else { awake.Set(0); Invalidate(); }
    }

    public void Show2(string t) { typed = t; if (t.Length > 0 && face == 0) { said = ""; } used = Environment.TickCount; Invalidate(middle); }
    public void Say(string t) { said = t; Invalidate(middle); }

    public void Face(int state, string text)
    {
        face = state;
        if (text != null) { said = text; }
        used = Environment.TickCount;
        if (state == 1 || state == 2) { if (!ring.Moving) { ring.Set(0); ring.Go(1, 1300); } Motion.Run(Step); }
        Invalidate(middle);
    }

    public void Wrong(string text)
    {
        typed = "";
        said = text;
        face = 0;
        shake.Set(1);
        if (shake.Go(0, 420)) { Motion.Run(Step); }
        Invalidate(middle);
    }

    // open: the picture fades away over the desktop
    public void FadeOut()
    {
        leaving = true;
        if (Motion.Reduced) { Close(); Dispose(); return; }
        gone.Go(1, 420);
        Motion.Run(() =>
        {
            if (IsDisposed) { return false; }
            Opacity = Math.Max(0.01, 1 - gone.Value);
            if (gone.Moving) { return true; }
            Close();
            Dispose();
            return false;
        });
    }

    bool Step()
    {
        if (IsDisposed || leaving) { return false; }
        if ((face == 1 || face == 2) && !ring.Moving) { ring.Set(0); ring.Go(1, 1300); }
        if (awake.Moving) { Invalidate(); } else { Invalidate(middle); }
        bool more = awake.Moving || shake.Moving || face == 1 || face == 2;
        if (!more) { Invalidate(); }
        return more;
    }

    // ---- the pointer
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse = e.Location;
        var c = Cursor.Position;
        bool far = Math.Abs(c.X - lastMouse.X) + Math.Abs(c.Y - lastMouse.Y) > S(24);
        if (far && Environment.TickCount - since > 2500) { lastMouse = c; Locker.Wake(true); }
        used = Environment.TickCount;
        Cursor = hot.Any(h => h.Key.Contains(mouse)) ? Cursors.Hand : Cursors.Default;
        if (main && awake.Value > 0) { Invalidate(middle); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (leaving) { return; }
        int what = awake.Value > 0.5 ? hot.Where(h => h.Key.Contains(e.Location)).Select(h => h.Value).DefaultIfEmpty(-1).First() : -1;
        if (what < 0) { Locker.Wake(true); }
        else if (what < 10) { Locker.Key(0x30 + what); }
        else if (what == 10) { Locker.Key(8); }
        else if (what == 11) { keypad = !keypad; Invalidate(middle); }
        else if (what == 12) { Locker.LookForFace(); }
        else if (what == 13) { Locker.WindowsSignIn(); }
        else if (what == 14) { Application.SetSuspendState(PowerState.Suspend, false, false); }
        else if (what == 15) { Locker.Key(0x0D); }
    }

    // for pictures of a hidden preview
    public void Test(string what)
    {
        if (what == "idle") { return; }
        awake.Set(1);
        typed = what == "awake" ? "123" : "";
        if (what == "keypad") { keypad = true; typed = "12"; }
        if (what == "face") { face = 1; said = "Looking for your face\u2026"; ring.Set(0.4f); }
        if (what == "turn") { face = 2; said = "Turn your head to the left"; ring.Set(0.4f); }
        if (what == "wrong") { said = "Wrong PIN. 3 tries left"; }
        if (what == "done") { face = 3; said = "Welcome back"; }
    }

    // ---- drawing
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        double v = Motion.Clamp(awake.Value);
        g.CompositingMode = CompositingMode.SourceCopy;
        if (v < 1) { g.DrawImage(clear, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel); }
        g.CompositingMode = CompositingMode.SourceOver;
        if (v >= 1) { g.DrawImage(soft, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel); }
        else if (v > 0) { using (var ia = new ImageAttributes()) { ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)v }); g.DrawImage(soft, e.ClipRectangle, e.ClipRectangle.X, e.ClipRectangle.Y, e.ClipRectangle.Width, e.ClipRectangle.Height, GraphicsUnit.Pixel, ia); } }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        int w = Width, h = Height;
        using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            Color ink = Color.FromArgb(242, 255, 255, 255);
            int top = h * 9 / 100;
            using (var b = new SolidBrush(ink))
            {
                g.DrawString(DateTime.Now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture), dateFont, b, new RectangleF(0, top, w, S(36)), mid);
                g.DrawString(clock, clockFont, b, new RectangleF(0, top + S(26), w, S(150)), mid);
            }
            hot.Clear();
            if (!main) { return; }
            if (v < 1)
            {
                using (var b = new SolidBrush(Color.FromArgb((int)(200 * (1 - v)), 255, 255, 255)))
                using (var shade = new SolidBrush(Color.FromArgb((int)(90 * (1 - v)), 0, 0, 0)))
                {
                    var r = new RectangleF(0, h - S(74), w, S(30));
                    g.DrawString("Press a key or click to unlock", textFont, shade, new RectangleF(r.X + 1, r.Y + 1, r.Width, r.Height), mid);
                    g.DrawString("Press a key or click to unlock", textFont, b, r, mid);
                }
            }
            if (v > 0) { DrawMain(g, v, mid); }
        }
    }

    void DrawMain(Graphics g, double v, StringFormat mid)
    {
        int w = Width, h = Height, a = (int)(255 * v);
        int rise = (int)((1 - v) * S(26));
        int x = w / 2, d = S(92);
        int by = h - S(58), tall = S(94 + 52 + 36 + 46 + 38) + (keypad ? S(56 * 4 + 12 * 4 + 4) : 0);
        int y = Math.Min(h * 50 / 100, by - S(10) - tall) + rise;
        var av = new Rectangle(x - d / 2, y, d, d);
        DrawFace(g, av);
        // the ring: it runs while looking, and is green when the face, finger or PIN is right
        var round = Rectangle.Inflate(av, S(7), S(7));
        if (face == 1 || face == 2)
        {
            using (var p = new Pen(Color.FromArgb(a * 60 / 255, 255, 255, 255), S(3))) { g.DrawEllipse(p, round); }
            using (var p = new Pen(Color.FromArgb(a, face == 2 ? Color.FromArgb(255, 204, 0) : Color.FromArgb(90, 200, 250)), S(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawArc(p, round, (float)(ring.Value * 360) - 90, 90); }
        }
        else if (face == 3) { using (var p = new Pen(Color.FromArgb(52, 199, 89), S(4))) { g.DrawEllipse(p, round); } }
        using (var white = new SolidBrush(Color.FromArgb(a * 240 / 255, 255, 255, 255)))
        using (var dim = new SolidBrush(Color.FromArgb(a * 190 / 255, 255, 255, 255)))
        {
            g.DrawString(ThisPC.FullName(), nameFont, white, new RectangleF(0, av.Bottom + S(14), w, S(28)), mid);
            // the PIN: a round field with a dot for each digit
            int off = shake.Value > 0 ? (int)(Math.Sin(shake.Value * Math.PI * 7) * S(12) * shake.Value) : 0;
            var field = new Rectangle(x - S(112) + off, av.Bottom + S(52), S(224), S(36));
            using (var p = Theme.Round(field, field.Height / 2f)) using (var b = new SolidBrush(Color.FromArgb(a * 62 / 255, 255, 255, 255))) using (var edge = new Pen(Color.FromArgb(a * 60 / 255, 255, 255, 255))) { g.FillPath(b, p); g.DrawPath(edge, p); }
            if (typed.Length == 0) { g.DrawString("Enter PIN", textFont, dim, field, mid); }
            else
            {
                int gap = S(14), start = x + off - (typed.Length - 1) * gap / 2;
                for (int i = 0; i < typed.Length; i++) { g.FillEllipse(white, start + i * gap - S(4), field.Y + field.Height / 2f - S(4), S(8), S(8)); }
                Button(g, new Rectangle(field.Right - S(33), field.Y + S(3), S(30), S(30)), "\uE72A", 15, a, mid, true);
            }
            string line = said.Length > 0 ? said : Hint();
            g.DrawString(line, smallFont, dim, new RectangleF(0, field.Bottom + S(10), w, S(24)), mid);
            int below = field.Bottom + S(44);
            if (keypad) { below = Keys2(g, x, below, a, white, mid); }
            // the small buttons under it
            var row = new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>("\uE75F", 11) };
            if (Locker.UseFace) { row.Add(new KeyValuePair<string, int>("\uE722", 12)); }
            int bx = x - (row.Count * S(38) + (row.Count - 1) * S(12)) / 2;
            foreach (var r in row) { Button(g, new Rectangle(bx, below, S(38), S(38)), r.Key, r.Value, a, mid, false); bx += S(50); }
            // the bottom: Sleep and Windows' own sign-in
            foreach (var t in new[] { new KeyValuePair<string, int>("Sleep", 14), new KeyValuePair<string, int>("Use Windows sign-in", 13) })
            {
                var r = t.Value == 14 ? new Rectangle(x - S(170), by, S(120), S(32)) : new Rectangle(x - S(20), by, S(190), S(32));
                hot.Add(new KeyValuePair<Rectangle, int>(r, t.Value));
                g.DrawString(t.Key, smallFont, r.Contains(mouse) ? white : dim, r, mid);
            }
        }
    }

    static string Hint()
    {
        if (fingerThere == null) { fingerThere = Finger.Added(); }
        bool f = Locker.UseFinger && fingerThere.Value;
        return f && Locker.UseFace ? "Look at the camera, touch the reader or enter your PIN" : f ? "Touch the fingerprint reader or enter your PIN" : Locker.UseFace ? "Look at the camera or enter your PIN" : "Enter your PIN to unlock";
    }
    static bool? fingerThere;
    public static void Forget() { fingerThere = null; }

    void Button(Graphics g, Rectangle r, string glyph, int what, int a, StringFormat mid, bool small)
    {
        hot.Add(new KeyValuePair<Rectangle, int>(r, what));
        using (var b = new SolidBrush(Color.FromArgb(a * (r.Contains(mouse) ? 90 : small ? 0 : 46) / 255, 255, 255, 255))) { g.FillEllipse(b, r); }
        using (var b = new SolidBrush(Color.FromArgb(a * 235 / 255, 255, 255, 255))) { g.DrawString(glyph, iconFont, b, new RectangleF(r.X, r.Y + S(1), r.Width, r.Height), mid); }
    }

    int Keys2(Graphics g, int x, int y, int a, Brush white, StringFormat mid)
    {
        int d = S(56), gap = S(12), left = x - (d * 3 + gap * 2) / 2;
        for (int i = 0; i < 12; i++)
        {
            if (i == 9) { continue; }
            int n = i == 10 ? 0 : i == 11 ? 10 : i + 1;
            var r = new Rectangle(left + i % 3 * (d + gap), y + i / 3 * (d + gap), d, d);
            hot.Add(new KeyValuePair<Rectangle, int>(r, n));
            if (n < 10) { using (var b = new SolidBrush(Color.FromArgb(a * (r.Contains(mouse) ? 100 : 52) / 255, 255, 255, 255))) { g.FillEllipse(b, r); } }
            if (n < 10) { g.DrawString(n.ToString(CultureInfo.InvariantCulture), keyFont, white, r, mid); } else { g.DrawString("\uE750", iconFont, white, r, mid); }
        }
        return y + 4 * (d + gap) + S(4);
    }

    void DrawFace(Graphics g, Rectangle av)
    {
        var pic = ThisPC.PictureImage();
        if (pic != null)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(av);
                var clip = g.Clip;
                g.SetClip(path, CombineMode.Intersect);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(pic, av);
                g.Clip = clip;
            }
            return;
        }
        string name = Environment.UserName;
        using (var b = new LinearGradientBrush(av, Color.FromArgb(120, 170, 255), Color.FromArgb(40, 100, 220), LinearGradientMode.ForwardDiagonal)) { g.FillEllipse(b, av); }
        using (var f = new Font("Segoe UI Semibold", av.Height * 0.42f, GraphicsUnit.Pixel))
        using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) { g.DrawString(name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "J", f, Brushes.White, av, mid); }
    }
}

// ---------------------------------------------------------------- face unlock with a normal camera
// Two small networks of the OpenCV Zoo find a face (YuNet, MIT license) and turn it into 128 numbers (SFace, Apache 2.0);
// Windows' own machine learning runs them on this PC. Nothing is sent anywhere and no picture is kept. A normal camera
// sees no depth as an infrared one does, so by default the head has to be turned to a side chosen at that moment: on a
// flat photo the nose does not move between the eyes.
class CameraFrame { public byte[] Bgra = new byte[4]; public int W = 1, H = 1; }
class FoundFace
{
    public float Score;
    public RectangleF Box;
    public PointF[] Points;     // the eye at the picture's left, the other eye, the nose, the mouth's corners

    // Where the nose is, counted in steps along the eyes (x) and from the eyes down to the mouth (y). Turning, tilting or
    // squeezing a flat picture moves all five points together and leaves these two as they were; on a real head the nose
    // stands out, so it moves when the head turns.
    PointF Nose()
    {
        float ex = Points[1].X - Points[0].X, ey = Points[1].Y - Points[0].Y;
        float mx = (Points[3].X + Points[4].X - Points[0].X - Points[1].X) / 2, my = (Points[3].Y + Points[4].Y - Points[0].Y - Points[1].Y) / 2;
        float nx = Points[2].X - Points[0].X, ny = Points[2].Y - Points[0].Y, d = ex * my - ey * mx;
        if (Math.Abs(d) < 0.001f) { return new PointF(0.5f, 0.5f); }
        return new PointF((nx * my - ny * mx) / d, (ex * ny - ey * nx) / d);
    }
    public float Turn { get { return Nose().X; } }     // 0.5 straight ahead, more or less when the head turns
    public float Nod { get { return Nose().Y; } }      // less when it looks up, more when it looks down
}

static class FaceModel
{
    class Part { public string File, Url, Sha; public long Size; }
    const string Zoo = "https://media.githubusercontent.com/media/opencv/opencv_zoo/main/models/";
    static readonly Part[] parts = {
        new Part { File = "face_detection_yunet_2023mar.onnx", Url = Zoo + "face_detection_yunet/face_detection_yunet_2023mar.onnx", Size = 232589, Sha = "8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4" },
        new Part { File = "face_recognition_sface_2021dec.onnx", Url = Zoo + "face_recognition_sface/face_recognition_sface_2021dec.onnx", Size = 38696353, Sha = "0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79" } };
    public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\models");
    public const string SizeText = "39 MB";

    static string At(Part p) { return Path.Combine(Folder, p.File); }
    static bool There(Part p) { var f = new FileInfo(At(p)); return f.Exists && f.Length == p.Size; }
    public static bool Has { get { return FaceEngine.Built && parts.All(There); } }

    static bool Right(string file, Part p)
    {
        using (var s = File.OpenRead(file)) using (var h = System.Security.Cryptography.SHA256.Create()) { return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").Equals(p.Sha, StringComparison.OrdinalIgnoreCase); }
    }
    // the file's path, once it is sure to be the right one
    public static string Checked(int i) { if (!Right(At(parts[i]), parts[i])) { throw new InvalidDataException(parts[i].File + " is not the file JanOS knows"); } return At(parts[i]); }

    // null when both files are there, else what went wrong
    public static string Download(Action<int> percent)
    {
        try
        {
            System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;     // TLS 1.2
            Directory.CreateDirectory(Folder);
            long all = parts.Sum(p => p.Size), done = 0;
            foreach (var p in parts)
            {
                if (There(p) && Right(At(p), p)) { done += p.Size; continue; }
                string part = At(p) + ".part";
                var q = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(p.Url);
                q.UserAgent = "JanOS";
                q.Timeout = q.ReadWriteTimeout = 30000;
                using (var a = q.GetResponse()) using (var from = a.GetResponseStream()) using (var to = File.Create(part))
                {
                    var b = new byte[81920];
                    int n;
                    long got = 0;
                    while ((n = from.Read(b, 0, b.Length)) > 0) { got += n; if (got > p.Size) { break; } to.Write(b, 0, n); percent((int)((done + got) * 100 / all)); }
                }
                if (!Right(part, p)) { File.Delete(part); return "What came is not the file JanOS knows, so it was not kept."; }
                File.Delete(At(p));
                File.Move(part, At(p));
                done += p.Size;
            }
            return null;
        }
        catch (Exception ex) { Log.Write("face files: " + ex.Message); return "The files could not be downloaded: " + ex.Message; }
    }

    public static void Remove() { foreach (var p in parts) { try { File.Delete(At(p)); } catch (Exception ex) { Log.Write("face files: " + ex.Message); } } }

    // ---- the arithmetic (no Windows in it, so the tests can check it)
    public static float Alike(float[] a, float[] b)
    {
        if (a.Length != b.Length) { return 0; }
        double ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++) { ab += a[i] * b[i]; aa += a[i] * a[i]; bb += b[i] * b[i]; }
        return aa <= 0 || bb <= 0 ? 0 : (float)(ab / Math.Sqrt(aa * bb));
    }
    public static float Alike(float[] a, List<float[]> known) { float best = 0; foreach (var k in known) { best = Math.Max(best, Alike(a, k)); } return best; }

    // the picture fitted into a square of the network's size: blue, green, red, one after the other
    public static float[] Square(CameraFrame f, int size, out float scale)
    {
        scale = Math.Min(size / (float)f.W, size / (float)f.H);
        var t = new float[3 * size * size];
        int w = Math.Min(size, (int)(f.W * scale)), h = Math.Min(size, (int)(f.H * scale)), plane = size * size;
        for (int y = 0; y < h; y++)
        {
            float fy = Math.Min(f.H - 1.001f, y / scale);
            int y0 = (int)fy, y1 = Math.Min(f.H - 1, y0 + 1);
            float ky = fy - y0;
            for (int x = 0; x < w; x++)
            {
                float fx = Math.Min(f.W - 1.001f, x / scale);
                int x0 = (int)fx, x1 = Math.Min(f.W - 1, x0 + 1);
                float kx = fx - x0;
                int a = (y0 * f.W + x0) * 4, b = (y0 * f.W + x1) * 4, c = (y1 * f.W + x0) * 4, d = (y1 * f.W + x1) * 4, to = y * size + x;
                for (int k = 0; k < 3; k++) { t[k * plane + to] = (f.Bgra[a + k] * (1 - kx) + f.Bgra[b + k] * kx) * (1 - ky) + (f.Bgra[c + k] * (1 - kx) + f.Bgra[d + k] * kx) * ky; }
            }
        }
        return t;
    }

    // the finder's answers for one grid (8, 16 or 32 pixels a step) as faces in the picture
    public static void Read(List<FoundFace> to, int size, int step, float[] cls, float[] obj, float[] box, float[] points, float scale, float least)
    {
        int cols = size / step;
        for (int i = 0; i < cols * cols; i++)
        {
            float s = (float)Math.Sqrt(Math.Max(0, Math.Min(1, cls[i])) * Math.Max(0, Math.Min(1, obj[i])));
            if (s < least) { continue; }
            int c = i % cols, r = i / cols;
            float cx = (c + box[i * 4]) * step, cy = (r + box[i * 4 + 1]) * step, w = (float)Math.Exp(box[i * 4 + 2]) * step, h = (float)Math.Exp(box[i * 4 + 3]) * step;
            var f = new FoundFace { Score = s, Box = new RectangleF((cx - w / 2) / scale, (cy - h / 2) / scale, w / scale, h / scale), Points = new PointF[5] };
            for (int k = 0; k < 5; k++) { f.Points[k] = new PointF((points[i * 10 + k * 2] + c) * step / scale, (points[i * 10 + k * 2 + 1] + r) * step / scale); }
            to.Add(f);
        }
    }

    // the best of those that lie on each other
    public static List<FoundFace> Best(List<FoundFace> all)
    {
        var keep = new List<FoundFace>();
        foreach (var f in all.OrderByDescending(x => x.Score))
        {
            bool same = false;
            foreach (var k in keep) { var i = RectangleF.Intersect(f.Box, k.Box); float a = i.Width * i.Height; if (a / (f.Box.Width * f.Box.Height + k.Box.Width * k.Box.Height - a) > 0.3f) { same = true; break; } }
            if (!same) { keep.Add(f); }
        }
        return keep;
    }

    // where the eyes, nose and mouth belong in the 112 x 112 picture the describing network was taught with
    static readonly PointF[] Usual = { new PointF(38.2946f, 51.6963f), new PointF(73.5318f, 51.5014f), new PointF(56.0252f, 71.7366f), new PointF(41.5493f, 92.3655f), new PointF(70.7299f, 92.2041f) };

    // turned, scaled and moved so that they are there: red, green, blue
    public static float[] Aligned(CameraFrame f, PointF[] p)
    {
        float mx = p.Average(q => q.X), my = p.Average(q => q.Y), ux = Usual.Average(q => q.X), uy = Usual.Average(q => q.Y);
        double a = 0, b = 0, n = 0;
        for (int i = 0; i < 5; i++) { double x = Usual[i].X - ux, y = Usual[i].Y - uy, X = p[i].X - mx, Y = p[i].Y - my; a += x * X + y * Y; b += x * Y - y * X; n += x * x + y * y; }
        a /= n; b /= n;
        const int size = 112;
        var t = new float[3 * size * size];
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            double fx = a * (x - ux) - b * (y - uy) + mx, fy = b * (x - ux) + a * (y - uy) + my;
            if (fx < 0 || fy < 0 || fx >= f.W - 1 || fy >= f.H - 1) { continue; }
            int x0 = (int)fx, y0 = (int)fy, at = (y0 * f.W + x0) * 4, under = at + f.W * 4;
            double kx = fx - x0, ky = fy - y0;
            for (int k = 0; k < 3; k++) { t[k * size * size + y * size + x] = (float)((f.Bgra[at + 2 - k] * (1 - kx) + f.Bgra[at + 6 - k] * kx) * (1 - ky) + (f.Bgra[under + 2 - k] * (1 - kx) + f.Bgra[under + 6 - k] * kx) * ky); }
        }
        return t;
    }

    public static bool Dark(CameraFrame f) { long sum = 0; int n = 0; for (int i = 1; i < f.Bgra.Length; i += 4 * 97) { sum += f.Bgra[i]; n++; } return n > 0 && sum / n < 28; }
}

#if !NOMEDIA
class FaceEngine : IDisposable
{
    public const bool Built = true;
    readonly Windows.AI.MachineLearning.LearningModelSession finder, describer;
    readonly string findIn, describeIn;

    public FaceEngine()
    {
        finder = Open(FaceModel.Checked(0), out findIn);
        describer = Open(FaceModel.Checked(1), out describeIn);
    }

    static Windows.AI.MachineLearning.LearningModelSession Open(string file, out string input)
    {
        var m = Windows.AI.MachineLearning.LearningModel.LoadFromFilePath(file);
        input = m.InputFeatures[0].Name;
        return new Windows.AI.MachineLearning.LearningModelSession(m, new Windows.AI.MachineLearning.LearningModelDevice(Windows.AI.MachineLearning.LearningModelDeviceKind.Cpu));
    }

    static Windows.AI.MachineLearning.LearningModelEvaluationResult Ask(Windows.AI.MachineLearning.LearningModelSession s, string input, int size, float[] data)
    {
        var b = new Windows.AI.MachineLearning.LearningModelBinding(s);
        b.Bind(input, Windows.AI.MachineLearning.TensorFloat.CreateFromArray(new long[] { 1, 3, size, size }, data));
        return s.Evaluate(b, "");
    }
    static float[] Out(Windows.AI.MachineLearning.LearningModelEvaluationResult r, string name) { return ((Windows.AI.MachineLearning.TensorFloat)r.Outputs[name]).GetAsVectorView().ToArray(); }

    // the largest face in the picture (null: none)
    public FoundFace Find(CameraFrame f)
    {
        const int size = 640;
        float scale;
        var r = Ask(finder, findIn, size, FaceModel.Square(f, size, out scale));
        var all = new List<FoundFace>();
        foreach (int step in new[] { 8, 16, 32 }) { FaceModel.Read(all, size, step, Out(r, "cls_" + step), Out(r, "obj_" + step), Out(r, "bbox_" + step), Out(r, "kps_" + step), scale, 0.7f); }
        return FaceModel.Best(all).OrderByDescending(x => x.Box.Width * x.Box.Height).FirstOrDefault();
    }

    public float[] Describe(CameraFrame f, FoundFace face)
    {
        var r = Ask(describer, describeIn, 112, FaceModel.Aligned(f, face.Points));
        return ((Windows.AI.MachineLearning.TensorFloat)r.Outputs.First().Value).GetAsVectorView().ToArray();
    }

    public void Dispose() { finder.Dispose(); describer.Dispose(); }
}

// The PC's camera, a picture at a time, straight from memory.
class FaceCamera : IDisposable
{
    Windows.Media.Capture.MediaCapture capture;
    Windows.Media.Capture.Frames.MediaFrameReader reader;
    readonly object gate = new object();
    readonly AutoResetEvent fresh = new AutoResetEvent(false);
    CameraFrame last;

    static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op)
    {
        using (var done = new ManualResetEvent(false)) { op.Completed = (o, s) => done.Set(); if (!done.WaitOne(8000)) { throw new TimeoutException("the camera did not answer"); } return op.GetResults(); }
    }
    static void Wait(Windows.Foundation.IAsyncAction op)
    {
        using (var done = new ManualResetEvent(false)) { op.Completed = (o, s) => done.Set(); if (!done.WaitOne(8000)) { throw new TimeoutException("the camera did not answer"); } op.GetResults(); }
    }

    public static bool There()
    {
        try { return Wait(Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Devices.Enumeration.DeviceClass.VideoCapture)).Count > 0; }
        catch (Exception ex) { Log.Write("camera: " + ex.Message); return false; }
    }

    public FaceCamera()
    {
        try
        {
            capture = new Windows.Media.Capture.MediaCapture();
            Wait(capture.InitializeAsync(new Windows.Media.Capture.MediaCaptureInitializationSettings {
                StreamingCaptureMode = Windows.Media.Capture.StreamingCaptureMode.Video, MemoryPreference = Windows.Media.Capture.MediaCaptureMemoryPreference.Cpu }));
            var source = capture.FrameSources.Values.Where(s => s.Info.SourceKind == Windows.Media.Capture.Frames.MediaFrameSourceKind.Color)
                .OrderByDescending(s => s.Info.MediaStreamType == Windows.Media.Capture.MediaStreamType.VideoPreview).FirstOrDefault();
            if (source == null) { throw new InvalidOperationException("it has no color picture"); }
            reader = Wait(capture.CreateFrameReaderAsync(source, "BGRA8"));
            reader.FrameArrived += OnFrame;
            var st = Wait(reader.StartAsync());
            if (st != Windows.Media.Capture.Frames.MediaFrameReaderStartStatus.Success) { throw new InvalidOperationException("it did not start (" + st + ")"); }
        }
        catch (Exception) { Dispose(); throw; }
    }

    void OnFrame(Windows.Media.Capture.Frames.MediaFrameReader r, Windows.Media.Capture.Frames.MediaFrameArrivedEventArgs e)
    {
        try
        {
            using (var f = r.TryAcquireLatestFrame())
            {
                if (f == null || f.VideoMediaFrame == null || f.VideoMediaFrame.SoftwareBitmap == null) { return; }
                using (var b = f.VideoMediaFrame.SoftwareBitmap)
                using (var c = b.BitmapPixelFormat == Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8 ? null : Windows.Graphics.Imaging.SoftwareBitmap.Convert(b, Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8))
                {
                    var from = c ?? b;
                    var n = new CameraFrame { W = from.PixelWidth, H = from.PixelHeight };
                    n.Bgra = new byte[n.W * n.H * 4];
                    var buf = new Windows.Storage.Streams.Buffer((uint)n.Bgra.Length);
                    from.CopyToBuffer(buf);
                    Windows.Storage.Streams.DataReader.FromBuffer(buf).ReadBytes(n.Bgra);
                    lock (gate) { last = n; }
                    fresh.Set();
                }
            }
        }
        catch (Exception ex) { Log.Write("camera picture: " + ex.Message); }
    }

    // the newest picture not seen yet (null: none came in time)
    public CameraFrame Next(int ms) { if (!fresh.WaitOne(ms)) { return null; } lock (gate) { return last; } }

    public void Dispose()
    {
        try { if (reader != null) { reader.FrameArrived -= OnFrame; Wait(reader.StopAsync()); reader.Dispose(); reader = null; } } catch (Exception ex) { Log.Write("camera: " + ex.Message); }
        try { if (capture != null) { capture.Dispose(); capture = null; } } catch (Exception) { }
    }
}
#else
class FaceEngine : IDisposable
{
    public static readonly bool Built = false;
    public FoundFace Find(CameraFrame f) { return null; }
    public float[] Describe(CameraFrame f, FoundFace face) { return new float[0]; }
    public void Dispose() { }
}
class FaceCamera : IDisposable
{
    public static bool There() { return false; }
    public CameraFrame Next(int ms) { return null; }
    public void Dispose() { }
}
#endif

static class FaceUnlock
{
    // how alike two descriptions have to be: the network's makers use 0.36 for "the same person"; a lock asks for more
    public const float Same = 0.50f, SameTurned = 0.38f, Straight = 0.10f, Turned = 0.16f;     // a flat photo moves the nose by less than 0.08
    static int run;
    static readonly Random dice = new Random();

    // The decision, picture by picture, without the camera (the tests feed it numbers).
    public class Judge
    {
        readonly bool turn;
        readonly float middle;
        readonly int side;         // 1: the nose goes to larger numbers when the head turns left
        readonly int want;         // 1 left, -1 right
        int good, turned, other;
        public int State = 1;      // 1 looking, 2 waiting for the turn, 3 known, 4 someone else
        public Judge(bool turn, float middle, int side, int want) { this.turn = turn; this.middle = middle; this.side = side; this.want = want; }
        public string Ask { get { return want > 0 ? "Turn your head to the left" : "Turn your head to the right"; } }

        public int See(bool face, float alike, float nose)
        {
            if (State >= 3) { return State; }
            if (!face) { good = 0; turned = 0; if (State == 2) { State = 1; } return State; }     // gone: from the start again
            float moved = (nose - middle) * side * want;
            if (State == 1)
            {
                if (alike >= Same && Math.Abs(nose - middle) < Straight) { other = 0; if (++good >= 2) { State = turn ? 2 : 3; } }
                else { good = 0; if (alike < 0.30f && ++other >= 12) { State = 4; } }
            }
            else
            {
                if (alike < 0.25f) { State = 1; good = turned = 0; }                             // another face came in
                else if (moved >= Turned && alike >= SameTurned) { if (++turned >= 2) { State = 3; } }
                else { turned = 0; }
            }
            return State;
        }
    }

    // tell(1 or 2, text) while looking, tell(3) when known, tell(0, why) when not
    public static void Start(bool turn, Action<int, string> tell)
    {
        int mine = Interlocked.Increment(ref run);
        var t = new Thread(() =>
        {
            Action<int, string> say = (s, x) => { if (run == mine) { tell(s, x); } };
            string end = "Face not recognized. Enter your PIN";
            try
            {
                using (var camera = new FaceCamera())
                using (var engine = new FaceEngine())
                {
                    int want;
                    lock (dice) { want = dice.Next(2) == 0 ? 1 : -1; }
                    var judge = new Judge(turn, LockData.Straight, LockData.Side, want);
                    int began = Environment.TickCount, state = 1;
                    bool dark = false, seen = false;
                    while (run == mine && Environment.TickCount - began < (state == 2 ? 18000 : 12000))
                    {
                        var f = camera.Next(1500);
                        if (f == null) { continue; }
                        dark = FaceModel.Dark(f);
                        var face = engine.Find(f);
                        bool near = face != null && face.Box.Width >= f.H * 0.12f;
                        seen |= near;
                        int now = judge.See(near, near ? FaceModel.Alike(engine.Describe(f, face), LockData.Faces) : 0, near ? face.Turn : 0);
                        if (now != state) { state = now; if (state == 1) { say(1, "Looking for your face\u2026"); } else if (state == 2) { say(2, judge.Ask); } }
                        if (state == 3) { say(3, ""); return; }
                        if (state == 4) { break; }
                    }
                    if (!seen) { end = dark ? "Too dark for the camera. Enter your PIN" : "No face seen. Enter your PIN"; }
                }
            }
            catch (Exception ex) { Log.Write("face unlock: " + ex.Message); end = "The camera cannot be used now. Enter your PIN"; }
            say(0, end);
        });
        t.IsBackground = true;
        t.Name = "Face unlock";
        t.Start();
    }

    public static void Stop() { Interlocked.Increment(ref run); }
}

// Learning a face: the camera's picture in a round window, and a ring that fills while the head turns to each side.
class FaceSheet : Form
{
    readonly float scale;
    readonly Font head, font;
    static readonly string[] Asks = { "Look straight at the camera", "Turn your head slowly to the left", "Now slowly to the right", "Look up a little", "Look down a little" };
    readonly object gate = new object();
    readonly Anim part = new Anim(0);
    Bitmap picture;
    int step;
    volatile bool stop;
    string say = "Starting the camera\u2026", hint = "";
    bool done, failed;
    Rectangle button;
    public static bool Run(IWin32Window owner, float scale) { using (var f = new FaceSheet(scale)) { f.ShowDialog(owner); return f.done; } }

    int S(float v) { return (int)Math.Round(v * scale); }

    FaceSheet(float scale)
    {
        this.scale = scale;
        Text = "Set up face unlock";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        ClientSize = new Size(S(440), S(520));
        head = new Font("Segoe UI Semibold", S(19), GraphicsUnit.Pixel);
        font = new Font("Segoe UI", S(14), GraphicsUnit.Pixel);
        Shown += (s, e) => { if (!Program.Hidden) { var t = new Thread(Learn) { IsBackground = true, Name = "Face setup" }; t.Start(); } };
        FormClosed += (s, e) => { stop = true; };
    }

    // for pictures: how it looks half way
    public static void Picture(string file, float scale)
    {
        using (var f = new FaceSheet(scale)) using (var b = new Bitmap(f.Width, f.Height))
        {
            f.say = Asks[2]; f.step = 2; f.part.Set(2);
            f.picture = new Bitmap(320, 240);
            using (var g = Graphics.FromImage(f.picture)) using (var l = new LinearGradientBrush(new Rectangle(0, 0, 320, 240), Color.SlateGray, Color.DarkSlateBlue, 60f)) { g.FillRectangle(l, 0, 0, 320, 240); }
            f.CreateControl();
            f.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size));
            b.Save(file, ImageFormat.Png);
        }
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int round = 2; Native.DwmSetWindowAttribute(Handle, 33, ref round, 4); }
    protected override bool ProcessCmdKey(ref Message msg, Keys k) { if (k == Keys.Escape || (k == Keys.Enter && (done || failed))) { Close(); return true; } return base.ProcessCmdKey(ref msg, k); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (button.Contains(e.Location)) { Close(); } }

    void Redraw() { try { BeginInvoke(new Action(() => { part.Go(step, 300); Invalidate(); })); } catch (Exception) { } }

    void Learn()
    {
        try
        {
            using (var camera = new FaceCamera())
            using (var engine = new FaceEngine())
            {
                var faces = new List<float[]>();
                float middle = 0, level = 0;
                int side = 1, got = 0, began = Environment.TickCount;
                var first = new List<float[]>();
                while (!stop && step < 5)
                {
                    var f = camera.Next(1500);
                    if (f == null) { hint = "The camera sends no picture"; Redraw(); continue; }
                    Show(f);
                    say = Asks[step];
                    var face = engine.Find(f);
                    if (face == null) { hint = FaceModel.Dark(f) ? "It is too dark here" : "No face to be seen"; Redraw(); continue; }
                    if (face.Box.Width < f.H * 0.22f) { hint = "Come a little closer"; Redraw(); continue; }
                    hint = "";
                    float turn = face.Turn, nod = face.Nod;
                    bool right = false;
                    if (step == 0) { right = Math.Abs(turn - 0.5f) < 0.12f; }
                    else if (step == 1) { right = Math.Abs(turn - middle) >= FaceUnlock.Turned + 0.02f; if (right && got == 0) { side = turn > middle ? 1 : -1; } right = right && (turn - middle) * side > 0; }
                    else if (step == 2) { right = (turn - middle) * side <= -(FaceUnlock.Turned + 0.02f); }
                    else { right = (step == 3 ? level - nod : nod - level) >= 0.05f && Math.Abs(turn - middle) < 0.12f; }
                    if (right)
                    {
                        var d = engine.Describe(f, face);
                        if (faces.Count > 0 && FaceModel.Alike(d, first) < 0.30f) { hint = "Only one person, please"; }
                        else
                        {
                            faces.Add(d);
                            if (step == 0) { first.Add(d); middle += turn; level += nod; }
                            if (++got >= (step == 0 ? 5 : 3)) { if (step == 0) { middle /= got; level /= got; } step++; got = 0; began = Environment.TickCount; }
                            else { Thread.Sleep(120); }
                        }
                    }
                    // up and down only make it better: not needed when they do not come
                    else if (step >= 3 && Environment.TickCount - began > 7000) { step++; got = 0; began = Environment.TickCount; }
                    Redraw();
                }
                if (stop) { return; }
                done = LockData.SetFaces(faces, middle, side);
                failed = !done;
                say = done ? "Your face is set up" : "It could not be saved";
                hint = done ? "The lock screen knows you now. Your PIN always works too." : "";
            }
        }
        catch (Exception ex) { Log.Write("face setup: " + ex.Message); failed = true; say = "The camera cannot be used"; hint = "Is another app using it, or is camera access off in Windows?"; }
        Redraw();
    }

    // like a mirror
    void Show(CameraFrame f)
    {
        var b = new Bitmap(f.W / 2, f.H / 2, PixelFormat.Format32bppRgb);
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        var row = new int[b.Width];
        for (int y = 0; y < b.Height; y++)
        {
            for (int x = 0; x < b.Width; x++) { int at = (y * 2 * f.W + (b.Width - 1 - x) * 2) * 4; row[x] = f.Bgra[at] | (f.Bgra[at + 1] << 8) | (f.Bgra[at + 2] << 16); }
            Marshal.Copy(row, 0, new IntPtr(d.Scan0.ToInt64() + y * d.Stride), row.Length);
        }
        b.UnlockBits(d);
        lock (gate) { if (picture != null) { picture.Dispose(); } picture = b; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.Clear(Theme.Dark ? Color.FromArgb(36, 36, 40) : Color.FromArgb(246, 246, 248));
        Color ink = Theme.Dark ? Color.FromArgb(240, 240, 242) : Color.FromArgb(28, 28, 30), dim = Color.FromArgb(140, 140, 146);
        int d = S(260), x = (Width - d) / 2, y = S(50);
        var round = new Rectangle(x, y, d, d);
        using (var p = new GraphicsPath())
        {
            p.AddEllipse(round);
            var clip = g.Clip;
            g.SetClip(p);
            lock (gate)
            {
                if (picture == null) { g.Clear(Color.FromArgb(20, 20, 24)); }
                else { float k = d / (float)picture.Height; float w = picture.Width * k; g.DrawImage(picture, x + (d - w) / 2, y, w, d); }
            }
            g.Clip = clip;
        }
        // small lines around it, green as far as it has got
        const int lines = 72;
        float full = done ? lines : part.Value / 5f * lines;
        for (int i = 0; i < lines; i++)
        {
            double a = i * Math.PI * 2 / lines - Math.PI / 2, r1 = d / 2 + S(10), r2 = d / 2 + (i < full ? S(26) : S(20));
            float cx = x + d / 2f, cy = y + d / 2f;
            using (var p = new Pen(i < full ? Color.FromArgb(52, 199, 89) : Color.FromArgb(90, dim), S(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            { g.DrawLine(p, cx + (float)(Math.Cos(a) * r1), cy + (float)(Math.Sin(a) * r1), cx + (float)(Math.Cos(a) * r2), cy + (float)(Math.Sin(a) * r2)); }
        }
        using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        using (var b = new SolidBrush(ink)) using (var b2 = new SolidBrush(dim))
        {
            g.DrawString(say, head, b, new RectangleF(S(20), y + d + S(42), Width - S(40), S(32)), mid);
            g.DrawString(hint, font, b2, new RectangleF(S(30), y + d + S(76), Width - S(60), S(44)), mid);
            button = new Rectangle((Width - S(150)) / 2, Height - S(56), S(150), S(36));
            using (var p = Theme.Round(button, S(9))) using (var f = new SolidBrush(done ? Color.FromArgb(0, 122, 255) : Color.FromArgb(60, dim))) { g.FillPath(f, p); }
            using (var t = new SolidBrush(done ? Color.White : ink)) { g.DrawString(done ? "Done" : failed ? "Close" : "Cancel", font, t, button, mid); }
        }
    }

    protected override void Dispose(bool all) { if (all) { stop = true; head.Dispose(); font.Dispose(); lock (gate) { if (picture != null) { picture.Dispose(); picture = null; } } } base.Dispose(all); }
}
