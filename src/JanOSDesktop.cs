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
//                                       -timer starts a timer of <s> seconds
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
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] public static extern IntPtr SendMessageText(IntPtr h, uint msg, IntPtr w, string l);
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
        if (Path.GetFileName(exe).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) { n = "File Explorer"; }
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
        if (pid == Self) { return null; }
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

    // every app window, front to back, with the program it belongs to (File Explorer: its folder windows only)
    public static List<KeyValuePair<string, IntPtr>> Windows()
    {
        var list = new List<KeyValuePair<string, IntPtr>>();
        var exes = new Dictionary<uint, string>();
        Native.EnumWindows((h, l) =>
        {
            if (!IsAppWindow(h)) { return true; }
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (pid == Self) { return true; }
            string exe;
            if (!exes.TryGetValue(pid, out exe)) { exe = ExeOfPid(pid); exes[pid] = exe; }
            if (exe == null) { return true; }
            if (Path.GetFileName(exe).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && ClassOf(h) != "CabinetWClass") { return true; }
            list.Add(new KeyValuePair<string, IntPtr>(exe, h));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static bool IsNotApp(string exe) { return notApps.Contains(Path.GetFileName(exe)); }

    public static void Bring(IntPtr h)
    {
        if (Native.IsIconic(h)) { Native.ShowWindow(h, 9); }
        Native.SetForegroundWindow(h);
    }

    public static void Open(string path, string args = null)
    {
        try
        {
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
        b = FromShell(path, size) ?? FromAssociated(path) ?? Blank(size);
        cache[key] = b;
        return b;
    }

    public static void Forget(string path)
    {
        foreach (string k in cache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList()) { cache.Remove(k); }
    }

    static Bitmap FromShell(string path, int size)
    {
        Native.IShellItemImageFactory f = null;
        IntPtr hbm = IntPtr.Zero;
        try
        {
            string parse = path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? path : Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
            Native.SHCreateItemFromParsingName(parse, IntPtr.Zero, typeof(Native.IShellItemImageFactory).GUID, out f);
            if (f.GetImage(new Native.SIZE { cx = size, cy = size }, 0x4, out hbm) != 0 || hbm == IntPtr.Zero) { return null; }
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
        bool anyAlpha = false;
        for (int y = 0; y < h; y++)
        {
            Marshal.Copy(new IntPtr(ds.dsBm.bmBits.ToInt64() + (long)(bottomUp ? h - 1 - y : y) * stride), row, 0, stride);
            for (int x = 3; x < stride && !anyAlpha; x += 4) { if (row[x] != 0) { anyAlpha = true; } }
            Marshal.Copy(row, 0, new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), Math.Min(stride, data.Stride));
        }
        bmp.UnlockBits(data);
        if (!anyAlpha) { bmp.Dispose(); return Image.FromHbitmap(hbm); }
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

// A strip of the screen kept for JanOS Desktop: maximized windows stop at the menu bar and above the Dock.
class AppBar
{
    readonly Form form;
    readonly uint edge;     // 1 = top, 3 = bottom
    int size;
    bool on;
    public readonly uint Message = Native.RegisterWindowMessage("JanOSDesktopAppBar");
    public Rectangle Rect;

    public AppBar(Form form, uint edge, int size) { this.form = form; this.edge = edge; this.size = size; Register(); }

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
        var s = Screen.PrimaryScreen.Bounds;
        var a = Data();
        a.uEdge = edge;
        a.rc.Left = s.Left; a.rc.Right = s.Right;
        if (edge == 1) { a.rc.Top = s.Top; a.rc.Bottom = s.Top + size; } else { a.rc.Bottom = s.Bottom; a.rc.Top = s.Bottom - size; }
        Native.SHAppBarMessage(2, ref a);
        if (edge == 1) { a.rc.Bottom = a.rc.Top + size; } else { a.rc.Top = a.rc.Bottom - size; }
        Native.SHAppBarMessage(3, ref a);
        Rect = Rectangle.FromLTRB(a.rc.Left, a.rc.Top, a.rc.Right, a.rc.Bottom);
    }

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
                string path = sb.ToString();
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
    public static void Apply(Form form, Bitmap bmp, Point pos)
    {
        IntPtr screen = Native.GetDC(IntPtr.Zero), mem = Native.CreateCompatibleDC(screen), hbm = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            hbm = bmp.GetHbitmap(Color.FromArgb(0));
            old = Native.SelectObject(mem, hbm);
            var size = new Native.SIZE { cx = bmp.Width, cy = bmp.Height };
            var src = new Native.POINT();
            var dst = new Native.POINT { X = pos.X, Y = pos.Y };
            var blend = new Native.BLENDFUNCTION { Op = 0, Flags = 0, Alpha = 255, Format = 1 };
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

// ---------------------------------------------------------------- settings: %LOCALAPPDATA%\JanOS\desktop.txt
// One key=value per line, read again as soon as the file changes (janos glass writes it):
//   glass=0-100       the Dock, from clear (0) to tinted (100)
//   nowplaying=0      no Now Playing in the menu bar
//   ask=<address>     where Ask sends a question, {q} standing for it (default: a web search on Bing)
//   search_key=off    Alt+Space does not open Search or Ask (the magnifier in the menu bar still does)
//   menubar=solid     a solid menu bar instead of the see-through one
//   appmenus=0        no File, Edit, View, Window, Help menus in the menu bar
//   dock_ends=0       no Downloads and Trash at the end of the Dock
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
    static readonly List<KeyValuePair<string, string>> apps = new List<KeyValuePair<string, string>>();
    static DateTime loaded = DateTime.MinValue;
    static bool loading;
    public static event Action Loaded;

    public static List<KeyValuePair<string, string>> Apps { get { lock (apps) { return apps.ToList(); } } }

    public static void Refresh()
    {
        if (loading || (DateTime.Now - loaded).TotalMinutes < 5) { return; }
        loading = true;
        var t = new Thread(() =>
        {
            var list = new List<KeyValuePair<string, string>>();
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
                }
            }
            catch (Exception ex) { Log.Write("app list: " + ex.Message); }
            finally
            {
                if (folder != null) { Marshal.ReleaseComObject(folder); }
                if (shell != null) { Marshal.ReleaseComObject(shell); }
            }
            lock (apps) { if (list.Count > 0) { apps.Clear(); apps.AddRange(list); } }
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
        "Wi-Fi|ms-settings:network-wifi", "Bluetooth & devices|ms-settings:bluetooth", "Network & internet|ms-settings:network",
        "VPN|ms-settings:network-vpn", "Display and brightness|ms-settings:display", "Night light|ms-settings:nightlight",
        "Sound and volume|ms-settings:sound", "Notifications|ms-settings:notifications", "Focus (do not disturb)|ms-settings:focus",
        "Battery & power|ms-settings:powersleep", "Battery saver|ms-settings:batterysaver", "Storage|ms-settings:storagesense",
        "Apps (installed apps)|ms-settings:appsfeatures", "Default apps|ms-settings:defaultapps", "Startup apps|ms-settings:startupapps",
        "Personalization|ms-settings:personalization", "Wallpaper (background)|ms-settings:personalization-background",
        "Colors, accent color and dark mode|ms-settings:personalization-colors", "Themes|ms-settings:themes",
        "Lock screen|ms-settings:lockscreen", "Fonts|ms-settings:fonts", "Mouse|ms-settings:mousetouchpad",
        "Touchpad|ms-settings:devices-touchpad", "Keyboard and typing|ms-settings:typing", "Printers & scanners|ms-settings:printers",
        "Accounts|ms-settings:accounts", "Sign-in options and password|ms-settings:signinoptions", "Date & time|ms-settings:dateandtime",
        "Language & region|ms-settings:regionlanguage", "Privacy & security|ms-settings:privacy", "Camera privacy|ms-settings:privacy-webcam",
        "Microphone privacy|ms-settings:privacy-microphone", "Location|ms-settings:privacy-location", "Windows Update|ms-settings:windowsupdate",
        "Windows Security (antivirus)|windowsdefender:", "Accessibility|ms-settings:easeofaccess", "Text size|ms-settings:easeofaccess-display",
        "About this PC|ms-settings:about", "Family and parental controls|ms-settings:family-group", "Clipboard history|ms-settings:clipboard",
        "Multitasking and snap|ms-settings:multitasking", "Backup|ms-settings:backup", "Recovery and reset|ms-settings:recovery",
        "Task Manager|taskmgr.exe", "Control Panel|control.exe",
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
                    bool own = what.StartsWith("janos ") || what == "restart-desktop" || what.StartsWith("settings:");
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
    static int Score(string name, string q)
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
            Run = () => Apps.Open(path), Reveal = () => Apps.Open("explorer.exe", "/select,\"" + path + "\"")
        };
    }

    static string TypeName(string path)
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

    Point Where(Size size)
    {
        var area = Screen.PrimaryScreen.WorkingArea;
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
            if (hit.Icon != null) { g.DrawImage(Icons.Get(hit.Icon, S(48)), box); } else { DrawGlyph(g, hit.Kind, box); }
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
                g.DrawImage(Icons.Get(grid[i].Value, ic), new Rectangle(cell.X + (cw - ic) / 2, cell.Y + S(10), ic, ic));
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
        var area = Screen.PrimaryScreen.WorkingArea;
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

class MenuBar : Form
{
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
    Rectangle logoRect, appRect, batteryRect, clockRect, openRect, searchRect, mediaRect, timerRect, netRect, controlRect;
    readonly List<KeyValuePair<string, Rectangle>> menuRects = new List<KeyValuePair<string, Rectangle>>();
    static readonly string[] AppMenuTitles = { "File", "Edit", "View", "Window", "Help" };
    Bitmap back;            // the wallpaper strip behind the bar (null: a solid bar)
    Color ink, paper;       // text on the bar, and the color of the J in the badge
    public DockBar DockWindow;
    readonly SearchBox search;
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
        Text = "JanOS Menu Bar";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        var s = Screen.PrimaryScreen.Bounds;
        Bounds = new Rectangle(s.Left, preview ? s.Top + s.Height / 4 : s.Top, s.Width, barHeight);
        LoadBack();
        BuildLogoMenu();
        minute.Tick += (o, e) => { NextMinute(); Invalidate(); };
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
        second.Tick += (o, e) => TimerTick();
        NowPlaying.Changed += () => { try { BeginInvoke(new Action(Invalidate)); } catch (Exception) { } };
        Net.Changed += () => { try { BeginInvoke(new Action(Invalidate)); } catch (Exception) { } };
        Prefs.Changed += OnPrefs;
    }

    // the see-through look: the wallpaper's strip, with white or dark text, whichever reads better on it
    void LoadBack()
    {
        if (back != null) { back.Dispose(); back = null; }
        ink = Theme.BarText;
        paper = Theme.Bar;
        if (Prefs.Get("menubar", "clear").Equals("solid", StringComparison.OrdinalIgnoreCase)) { return; }
        var b = Wallpaper.Strip(Screen.PrimaryScreen.Bounds, barHeight);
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
        if (!preview) { appBar = new AppBar(this, 1, barHeight); Bounds = appBar.Rect; SearchKey(); }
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
        if (DockWindow != null) { DockWindow.LoadEnds(); DockWindow.Render(); }
        if (!preview) { SearchKey(); }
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
            Log.Write("Explorer restarted: screen space and hidden taskbar set again");
            appBar.Register(); Bounds = appBar.Rect;
            if (DockWindow != null) { DockWindow.Reserve(); }
            Program.ShowTaskbar(false);
        }
        base.WndProc(ref m);
    }

    void FullScreen(bool full)
    {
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
        if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color && e.Category != UserPreferenceCategory.VisualStyle && e.Category != UserPreferenceCategory.Desktop) { return; }
        Theme.Load();
        LoadBack();
        Invalidate();
        if (DockWindow != null) { DockWindow.Render(); }
    }

    void OnDisplay(object s, EventArgs e)
    {
        var b = Screen.PrimaryScreen.Bounds;
        if (appBar != null) { appBar.Place(); Bounds = appBar.Rect; } else { Bounds = new Rectangle(b.Left, b.Top + b.Height / 4, b.Width, barHeight); }
        LoadBack();
        if (DockWindow != null) { DockWindow.Reserve(); DockWindow.Render(); }
        Invalidate();
    }

    void OnPower(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) { NextMinute(); } Invalidate(); }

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
        }
        catch (Exception ex) { Log.Write("front window: " + ex.Message); }
    }

    void BuildLogoMenu()
    {
        logoMenu = Menus.New();
        Menus.Add(logoMenu, "About This PC", () => Apps.Open("ms-settings:about"));
        Menus.Line(logoMenu);
        Menus.Add(logoMenu, "JanOS Settings\u2026", () => SettingsWindow.Show("general", scale));
        Menus.Add(logoMenu, "Windows Settings\u2026", () => Apps.Open("ms-settings:"));
        Menus.Add(logoMenu, "App Store\u2026", () => Apps.Open("ms-windows-store:"));
        Menus.Add(logoMenu, "JanOS Update\u2026", () => Program.RunJanOS("update"));
        Menus.Line(logoMenu);
        Menus.Add(logoMenu, "Force Quit\u2026", () => Apps.Open("taskmgr.exe"), "Ctrl+Shift+Esc");
        Menus.Line(logoMenu);
        Menus.Add(logoMenu, "Sleep", () => Application.SetSuspendState(PowerState.Suspend, false, false));
        Menus.Add(logoMenu, "Restart\u2026", () => { if (Ask("Restart this PC now?")) { Apps.Open("shutdown.exe", "/r /t 0"); } });
        Menus.Add(logoMenu, "Shut Down\u2026", () => { if (Ask("Shut down this PC now?")) { Apps.Open("shutdown.exe", "/s /hybrid /t 0"); } });
        Menus.Line(logoMenu);
        Menus.Add(logoMenu, "Lock Screen", () => Native.LockWorkStation(), "Win+L");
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
            Menus.Add(m, "Hide " + name, () => Native.ShowWindow(w, 6));
            Menus.Add(m, "Quit " + name, () => Native.PostMessage(w, 0x10, IntPtr.Zero, IntPtr.Zero));
            Menus.Line(m);
        }
        Menus.Add(m, "Show Desktop", Program.ToggleDesktop);
        Menus.Add(m, "Mission Control", () => Apps.Keys(0x5B, 0x09), "Win+Tab");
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
            Menus.Add(m, "Minimize", () => Native.ShowWindow(w, 6), "Win+Down");
            Menus.Add(m, "Zoom", () => Native.ShowWindow(w, Native.IsZoomed(w) ? 9 : 3), "Win+Up");
            Menus.Line(m);
            Menus.Add(m, "Move to Left of Screen", () => Send(w, win, 0x25), "Win+Left");
            Menus.Add(m, "Move to Right of Screen", () => Send(w, win, 0x27), "Win+Right");
            Menus.Add(m, "Snap Layouts", () => Send(w, win, 0x5A), "Win+Z");
            Menus.Line(m);
            Menus.Add(m, "Show All Windows", () => Apps.Keys(win, 0x09), "Win+Tab");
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
        Native.SetForegroundWindow(Handle);   // so a click anywhere else closes the menu
        m.Show(this, new Point(under.Left, barHeight));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) { return; }
        if (logoRect.Contains(e.Location)) { ShowMenu(logoMenu, logoRect); }
        else if (appRect.Contains(e.Location)) { ShowMenu(AppMenu(), appRect); }
        else if (clockRect.Contains(e.Location)) { Apps.Open("ms-actioncenter:"); }
        else if (batteryRect.Contains(e.Location)) { Apps.Open("ms-settings:batterysaver"); }
        else if (searchRect.Contains(e.Location)) { ToggleSearch(); }
        else if (mediaRect.Contains(e.Location)) { ShowMenu(MediaMenu(), mediaRect); }
        else if (timerRect.Contains(e.Location)) { ShowMenu(TimerMenu(), timerRect); }
        else if (netRect.Contains(e.Location)) { Apps.Open("ms-availablenetworks:"); }
        else if (controlRect.Contains(e.Location)) { Apps.Keys(0x5B, 0x41); }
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
            new Notice("Timer done", Program.Duration(timerLength) + " timer, ended at " + DateTime.Now.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern, CultureInfo.CurrentCulture), scale).Show();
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
        logoRect = new Rectangle(x - S(8), 0, d + S(16), barHeight);
        DrawLogo(g, new Rectangle(x, (barHeight - d) / 2, d, d));
        x += d + S(18);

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
        right -= cs.Width + S(14);

        controlRect = new Rectangle(right - S(30), 0, S(30), barHeight);
        Glyphs.Switches(g, new RectangleF(controlRect.X + S(7), (barHeight - S(14)) / 2f, S(17), S(14)), ink, scale);
        right = controlRect.Left;

        searchRect = new Rectangle(right - S(30), 0, S(30), barHeight);
        Program.DrawMagnifier(g, new Rectangle(searchRect.X + S(8), (barHeight - S(15)) / 2, S(15), S(15)), ink, scale);
        right = searchRect.Left;

        netRect = Rectangle.Empty;
        if (Net.State >= 0)
        {
            netRect = new Rectangle(right - S(32), 0, S(32), barHeight);
            var nr = new RectangleF(netRect.X + S(7), (barHeight - S(14)) / 2f, S(18), S(14));
            if (Net.State == 2) { Glyphs.Wired(g, nr, ink, scale); }
            else { Glyphs.Wifi(g, nr, Net.State == 1 ? ink : Color.FromArgb(90, ink), scale); }
            right = netRect.Left;
        }

        var ps = SystemInformation.PowerStatus;
        batteryRect = Rectangle.Empty;
        if ((ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0 && ps.BatteryLifePercent >= 0 && ps.BatteryLifePercent <= 1f)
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
    void DrawLogo(Graphics g, Rectangle r)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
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
    public Rectangle Bounds;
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

    public static string NameOf(string path)
    {
        if (path.IndexOf("immersivecontrolpanel", StringComparison.OrdinalIgnoreCase) >= 0) { return "System Settings"; }
        if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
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
        return null;
    }
}

// The Dock: a see-through, rounded window (per-pixel alpha), redrawn only when something in it changes.
class DockBar : Form
{
    readonly bool preview;
    readonly float scale;
    readonly int icon, pad, gap, dotSpace, label;
    readonly List<DockItem> items = new List<DockItem>();
    readonly List<DockItem> ends = new List<DockItem>();
    List<DockItem> shown = new List<DockItem>();
    long trashCount = -1;
    const string Trash = "shell:RecycleBinFolder";
    readonly System.Windows.Forms.Timer check = new System.Windows.Forms.Timer();
    readonly Font labelFont = new Font("Segoe UI", 9f);
    AppBar appBar;
    int hover = -1;
    Rectangle body;
    public MenuBar Bar;

    int S(float v) { return (int)Math.Round(v * scale); }
    public static string PictureFile;   // a preview's -dockpicture: the next drawing of the Dock is saved there
    public Rectangle BodyBounds { get { return new Rectangle(Left + body.Left, Top + body.Top, body.Width, body.Height); } }

    public DockBar(bool preview, float scale)
    {
        this.preview = preview;
        this.scale = scale;
        icon = S(48); pad = S(8); gap = S(6); dotSpace = S(8); label = S(34);
        Text = "JanOS Dock";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        LoadPinned();
        LoadEnds();
        check.Interval = 4000;
        check.Tick += (s, e) =>
        {
            check.Interval = 4000;
            if (!preview) { Program.KeepTaskbarHidden(); }
            CheckApps(false);
        };
        check.Start();
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8; return cp; }   // layered, tool, no activation, topmost
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!preview) { appBar = new AppBar(this, 3, BodyHeight() + S(8)); }
        CheckApps(true);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (appBar != null) { appBar.Remove(); }
        base.OnFormClosed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (appBar != null && appBar.Handle(ref m, Render, null)) { return; }
        base.WndProc(ref m);
    }

    public void Reserve() { if (appBar != null) { appBar.Register(); } }

    int BodyHeight() { return pad * 2 + icon + dotSpace; }

    // a check soon after the front window changed: an app may have opened or closed
    public void SoonRefresh() { check.Stop(); check.Interval = 700; check.Start(); }

    void LoadPinned()
    {
        items.RemoveAll(i => i.Pinned);
        int at = 0;
        foreach (string p in DockList.Load())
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
        if (changed) { Icons.Forget(Trash); }
        return changed;
    }

    // which apps are open: the dot under them, and the open apps that are not kept in the Dock after them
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
            var before = items.Where(i => !i.Pinned).Select(i => i.Exe).ToList();
            var after = before.Where(b => others.Contains(b, StringComparer.OrdinalIgnoreCase)).ToList();
            foreach (string o in others) { if (!after.Contains(o, StringComparer.OrdinalIgnoreCase)) { after.Add(o); } }
            if (!after.SequenceEqual(before, StringComparer.OrdinalIgnoreCase))
            {
                items.RemoveAll(i => !i.Pinned);
                foreach (string exe in after) { items.Add(new DockItem { Path = exe, Exe = exe, Name = Apps.NameOfExe(exe), Running = true }); }
                changed = true;
            }
            if (TrashChanged()) { changed = true; }
            if (changed) { Render(); }
        }
        catch (Exception ex) { Log.Write("dock check: " + ex.Message); }
    }

    public void Render()
    {
        shown = items.Concat(ends).ToList();
        if (hover >= shown.Count) { hover = -1; }
        int pinned = items.Count(i => i.Pinned);
        int splits = (pinned > 0 && pinned < items.Count ? 1 : 0) + (ends.Count > 0 && items.Count > 0 ? 1 : 0);
        int n = Math.Max(1, shown.Count);
        int w = pad * 2 + n * icon + (n - 1) * gap + splits * (gap * 2 + S(1));
        int h = BodyHeight();
        body = new Rectangle(0, label, w, h);
        using (var bmp = new Bitmap(w, label + h, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var outer = new RectangleF(0.5f, label + 0.5f, w - 1, h - 1);
                using (var path = Theme.Round(outer, S(20)))
                using (var b = new SolidBrush(Theme.DockBack))
                using (var p = new Pen(Theme.DockEdge))
                {
                    g.FillPath(b, path);
                    g.DrawPath(p, path);
                }
                // the glass rim: a thin light line just inside the edge, brighter at the top
                var inner = new RectangleF(1.5f, label + 1.5f, w - 3, h - 3);
                using (var path = Theme.Round(inner, S(19)))
                using (var rim = new LinearGradientBrush(new RectangleF(0, label, w, h), Color.FromArgb(Theme.Dark ? 70 : 150, 255, 255, 255), Color.FromArgb(Theme.Dark ? 12 : 40, 255, 255, 255), LinearGradientMode.Vertical))
                using (var p = new Pen(rim, Math.Max(1f, scale)))
                {
                    g.DrawPath(p, path);
                }
                int x = pad;
                for (int i = 0; i < shown.Count; i++)
                {
                    var it = shown[i];
                    bool line = (i == pinned && pinned > 0 && pinned < items.Count) || (i == items.Count && it.End && items.Count > 0);
                    if (line)
                    {
                        using (var p = new Pen(Theme.Dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(55, 0, 0, 0), S(1))) { g.DrawLine(p, x + gap / 2f, label + pad + S(4), x + gap / 2f, label + pad + icon - S(4)); }
                        x += gap * 2 + S(1);
                    }
                    var r = new Rectangle(x, label + pad, icon, icon);
                    it.Bounds = new Rectangle(x - gap / 2, label, icon + gap, h);
                    if (i == hover)
                    {
                        using (var hl = Theme.Round(new RectangleF(r.X - S(3), r.Y - S(3), r.Width + S(6), r.Height + S(6)), S(11)))
                        using (var hb = new SolidBrush(Color.FromArgb(46, Theme.Dark ? Color.White : Color.Black))) { g.FillPath(hb, hl); }
                    }
                    g.DrawImage(Icons.Get(it.Path, icon), r);
                    if (it.Running)
                    {
                        using (var db = new SolidBrush(Theme.Dot)) { g.FillEllipse(db, r.Left + icon / 2f - S(2), label + pad + icon + S(2), S(4), S(4)); }
                    }
                    x += icon + gap;
                }
                if (hover >= 0) { DrawLabel(g, shown[hover]); }
            }
            var s = Screen.PrimaryScreen.Bounds;
            int top = preview ? s.Top + s.Height / 2 : (appBar != null ? appBar.Rect.Bottom : s.Bottom) - h - S(4) - label;
            if (appBar != null) { appBar.Resize(h + S(8)); }
            Layered.Apply(this, bmp, new Point(s.Left + (s.Width - w) / 2, top));
            if (PictureFile != null) { bmp.Save(PictureFile, ImageFormat.Png); PictureFile = null; }
        }
    }

    void DrawLabel(Graphics g, DockItem it)
    {
        var size = g.MeasureString(it.Name, labelFont);
        float lw = size.Width + S(16), lh = size.Height + S(6);
        float cx = it.Bounds.Left + it.Bounds.Width / 2f;
        float lx = Math.Max(1, Math.Min(body.Width - lw - 1, cx - lw / 2));
        var r = new RectangleF(lx, label - lh - S(4), lw, lh);
        using (var path = Theme.Round(r, S(6)))
        using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(235, 44, 44, 48) : Color.FromArgb(240, 250, 250, 252)))
        using (var p = new Pen(Theme.DockEdge))
        using (var tb = new SolidBrush(Theme.MenuText))
        {
            g.FillPath(b, path);
            g.DrawPath(p, path);
            g.DrawString(it.Name, labelFont, tb, r.X + S(8), r.Y + S(3));
        }
    }

    int ItemAt(Point p)
    {
        for (int i = 0; i < shown.Count; i++) { if (shown[i].Bounds.Contains(p)) { return i; } }
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = ItemAt(e.Location);
        if (i != hover) { hover = i; Render(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hover != -1) { hover = -1; Render(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int i = ItemAt(e.Location);
        if (i < 0) { return; }
        var it = shown[i];
        if (e.Button == MouseButtons.Left) { Open(it); }
        else if (e.Button == MouseButtons.Right) { ItemMenu(it, PointToScreen(new Point(it.Bounds.Left, body.Top))); }
    }

    void Open(DockItem it)
    {
        if (it.Exe != null)
        {
            var w = Apps.Windows().FirstOrDefault(x => x.Key.Equals(it.Exe, StringComparison.OrdinalIgnoreCase));
            if (w.Value != IntPtr.Zero) { Apps.Bring(w.Value); return; }
        }
        Apps.Open(it.Path);
        SoonRefresh();
    }

    void ItemMenu(DockItem it, Point at)
    {
        var m = Menus.New();
        Menus.Add(m, "Open", () => Open(it));
        if (it.End)
        {
            if (it.Path == Trash)
            {
                Menus.Add(m, "Empty Trash\u2026", () => { Native.SHEmptyRecycleBin(Handle, null, 0); Icons.Forget(Trash); trashCount = -1; Render(); });
            }
            Menus.Line(m);
            Menus.Add(m, "Hide Downloads and Trash", () => Prefs.Set("dock_ends", "0"));
            m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
            Native.SetForegroundWindow(Handle);
            m.Show(at, ToolStripDropDownDirection.AboveRight);
            return;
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
        Menus.Add(m, "Edit the Dock list\u2026", () => Apps.Open("notepad.exe", "\"" + DockList.FilePath + "\""));
        m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
        Native.SetForegroundWindow(Handle);
        m.Show(at, ToolStripDropDownDirection.AboveRight);
    }

    void SavePins(List<string> paths)
    {
        DockList.Save(paths);
        LoadPinned();
        CheckApps(true);
    }
}

// JanOS Settings: one window for JanOS's own choices, laid out like a modern settings app (a sidebar of colored tiles,
// pages of rounded cards). Items for Windows' own settings open the right page of Windows Settings.
// It runs janos commands hidden (no console window) for the choices the janos command owns (appearance, accent color).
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
        current.Activate();
        Native.SetForegroundWindow(current.Handle);
    }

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
        new Item { Title = "Wi-Fi", Glyph = "\uE701", Tile = Blue, Target = "ms-settings:network-wifi", Group = 0 },
        new Item { Title = "Bluetooth", Glyph = "\uE702", Tile = Blue, Target = "ms-settings:bluetooth", Group = 0 },
        new Item { Title = "Network", Glyph = "\uE774", Tile = Blue, Target = "ms-settings:network", Group = 0 },
        new Item { Title = "Battery", Glyph = "\uE83F", Tile = Green, Target = "ms-settings:batterysaver", Group = 0 },
        new Item { Title = "General", Glyph = "\uE713", Tile = Gray, Target = "page:general", Group = 1 },
        new Item { Title = "Accessibility", Glyph = "\uE776", Tile = Blue, Target = "ms-settings:easeofaccess", Group = 1 },
        new Item { Title = "Appearance", Glyph = "\uE790", Tile = Black, Target = "page:appearance", Group = 1 },
        new Item { Title = "Desktop & Dock", Glyph = "\uE7F4", Tile = Black, Target = "page:dock", Group = 1 },
        new Item { Title = "Displays", Glyph = "\uE7F8", Tile = Blue, Target = "ms-settings:display", Group = 1 },
        new Item { Title = "Menu Bar", Glyph = "\uE737", Tile = Gray, Target = "page:menubar", Group = 1 },
        new Item { Title = "Search or Ask", Glyph = "\uE721", Tile = Blue, Target = "page:search", Group = 1 },
        new Item { Title = "Wallpaper", Glyph = "\uE91B", Tile = Teal, Target = "ms-settings:personalization-background", Group = 1 },
        new Item { Title = "Notifications", Glyph = "\uEA8F", Tile = Red, Target = "ms-settings:notifications", Group = 2 },
        new Item { Title = "Sound", Glyph = "\uE767", Tile = Pink, Target = "ms-settings:sound", Group = 2 },
        new Item { Title = "Focus", Glyph = "\uE708", Tile = Indigo, Target = "ms-settings:focus", Group = 2 },
        new Item { Title = "Privacy & Security", Glyph = "\uE72E", Tile = Blue, Target = "ms-settings:privacy", Group = 3 },
        new Item { Title = "JanOS Protect", Glyph = "\uEA18", Tile = Green, Target = "page:protect", Group = 3 },
        new Item { Title = "Sign-in & Passwords", Glyph = "\uE8D7", Tile = Gray, Target = "ms-settings:signinoptions", Group = 3 },
        new Item { Title = "Users & Accounts", Glyph = "\uE77B", Tile = Gray, Target = "ms-settings:accounts", Group = 3 },
        new Item { Title = "Software Update", Glyph = "\uE895", Tile = Gray, Target = "page:update", Group = 4 },
    };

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
        var area = Screen.PrimaryScreen.WorkingArea;
        Size = new Size(Math.Min(S(980), area.Width - S(40)), Math.Min(S(700), area.Height - S(40)));
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        find.Changed += () => { sideScroll = 0; Invalidate(); };
        glass = Prefs.GetInt("glass", 45, 0, 100);
        Prefs.Changed += OnPrefs;
        FormClosed += (s, e) => Prefs.Changed -= OnPrefs;
    }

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
        pageScroll = 0;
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
            if (first != null && find.Text.Length > 0) { Open(first); }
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
        int h = -1;
        for (int i = 0; i < clicks.Count; i++) { if (clicks[i].Key.Contains(e.Location)) { h = i; break; } }
        if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = new Point(-1, -1); if (hover != -1) { hover = -1; Invalidate(); } }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && glassTrack.Contains(e.Location)) { dragGlass = true; glass = GlassAt(e.X); Capture = true; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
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
        int step = S(60) * Math.Sign(e.Delta);
        if (e.X < SideW + S(10)) { sideScroll = Math.Max(0, Math.Min(Math.Max(0, sideHeight), sideScroll - step)); }
        else { pageScroll = Math.Max(0, Math.Min(Math.Max(0, pageHeight - Content.Height), pageScroll - step)); }
        Invalidate();
    }

    int GlassAt(int x) { return Math.Max(0, Math.Min(100, (int)Math.Round((x - glassTrack.X) * 100.0 / Math.Max(1, glassTrack.Width)))); }

    void Hot(Rectangle r, Action a) { clicks.Add(new KeyValuePair<Rectangle, Action>(r, a)); }
    bool Over(Rectangle r) { return r.Contains(mouse) && !dragGlass; }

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
        glassTrack = Rectangle.Empty;
        DrawPage(g);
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
        Action[] acts = { Close, () => WindowState = FormWindowState.Minimized, () => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized };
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
        using (var b = new LinearGradientBrush(av, Color.FromArgb(120, 170, 255), Color.FromArgb(40, 100, 220), LinearGradientMode.ForwardDiagonal)) { g.FillEllipse(b, av); }
        using (var f = new Font("Segoe UI Semibold", S(20), GraphicsUnit.Pixel))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.DrawString(name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "J", f, Brushes.White, av, fmt);
        }
        DrawText(g, name, bold, Ink, new Rectangle(av.Right + S(12), y + S(4), SideW - S(110), S(22)));
        DrawText(g, "Windows account", small, Dim, new Rectangle(av.Right + S(12), y + S(25), SideW - S(110), S(20)));
        var accountRow = new Rectangle(S(18), y - S(4), SideW - S(26), S(56));
        if (clip.Contains(accountRow.Location)) { Hot(accountRow, () => Apps.Open("ms-settings:yourinfo")); }
        y += S(70);
        int group = -1;
        foreach (var it in ShownItems())
        {
            if (group >= 0 && it.Group != group) { y += S(14); }
            group = it.Group;
            var row = new Rectangle(S(20), y, SideW - S(30), S(36));
            bool sel = it.Target == "page:" + page && find.Text.Length == 0;
            if (sel) { using (var path = Theme.Round(row, S(9))) using (var b = new SolidBrush(Theme.Accent)) { g.FillPath(b, path); } }
            else if (Over(row)) { using (var path = Theme.Round(row, S(9))) using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0))) { g.FillPath(b, path); } }
            Glyphs.Tile(g, new Rectangle(row.X + S(8), row.Y + S(5), S(26), S(26)), it.Tile, it.Glyph);
            DrawText(g, it.Title, side, sel ? Color.White : Ink, new Rectangle(row.X + S(44), row.Y, row.Width - S(50), row.Height));
            var target = it;
            if (row.Bottom > clip.Top && row.Top < clip.Bottom) { Hot(Rectangle.Intersect(row, clip), () => Open(target)); }
            y += S(38);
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
        Hot(l, () => { if (back.Count > 0) { ahead.Push(page); page = back.Pop(); pageScroll = 0; } });
        Hot(r, () => { if (ahead.Count > 0) { back.Push(page); page = ahead.Pop(); pageScroll = 0; } });
        if (page != "general") { DrawText(g, PageTitle(), title, Ink, new Rectangle(pill.Right + S(18), pill.Y, S(400), pill.Height)); }
    }

    string PageTitle()
    {
        var it = Items.FirstOrDefault(i => i.Target == "page:" + page);
        return it != null ? it.Title : "JanOS Settings";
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
            Link(Gray, "\uE946", "About", null, () => Apps.Open("ms-settings:about")),
            Link(Gray, "\uE895", "Software Update", null, () => Go("update")),
            Link(Gray, "\uEDA2", "Storage", null, () => Apps.Open("ms-settings:storagesense")) });
        y = Group(g, a, y, new[] {
            Link(Blue, "\uEC92", "Date & Time", null, () => Apps.Open("ms-settings:dateandtime")),
            Link(Blue, "\uE774", "Language & Region", null, () => Apps.Open("ms-settings:regionlanguage")),
            Link(Gray, "\uE7E8", "Login Items", null, () => Apps.Open("ms-settings:startupapps")) });
        y = Group(g, a, y, new[] {
            Link(Black, "\uE737", "Restart JanOS Desktop", null, Program.RestartSelf),
            Link(Orange, "\uE7E8", "Quit JanOS Desktop (back to the Windows taskbar)", null, Application.Exit) });
        return y;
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
                    if (m.Success) { updateNewer = m.Groups[1].Value; updateText = "JanOS " + updateNewer + " is available"; updateSub = "You have JanOS " + version + ". It keeps your settings."; }
                    else if (output.Contains("up to date")) { updateNewer = null; updateText = "JanOS is up to date."; updateSub = "JanOS " + version; }
                    else { updateNewer = null; updateText = "Could not check for updates"; updateSub = "No answer from GitHub. Check the internet connection and try again."; }
                    Invalidate();
                })));
            });
        }
        y = card.Bottom + S(16);
        bool notice = Program.StateHas("UpdateNotice", "true");
        y = Group(g, a, y, new[] {
            Toggle("Update notice", "A notice when a new JanOS release is out (it installs nothing by itself)", notice, on => RunJanOS("update notify " + (on ? "on" : "off"))),
            Link(Gray, "\uE895", "Windows Update", null, () => Apps.Open("ms-settings:windowsupdate")) });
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
        y = gc.Bottom + S(26);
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
        y = Group(g, a, y, new[] {
            Toggle("Downloads and Trash in the Dock", "After a line at the end of the Dock", Prefs.Get("dock_ends", "1") != "0", on => Prefs.Set("dock_ends", on ? "1" : "0")),
            Link(Gray, "\uE70F", "Apps kept in the Dock", "Edit list", () => Apps.Open("notepad.exe", "\"" + DockList.FilePath + "\"")),
            Link(Black, "\uE790", "Dock glass", glass + " of 100", () => Go("appearance")) });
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
        return y;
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
        y = Group(g, a, y, new[] {
            Link(Green, "\uE721", "Scan Now", null, () => Program.RunJanOS("protect scan")),
            Link(Blue, "\uE896", "Update Signatures", null, () => Program.RunJanOS("protect update")),
            Link(Gray, "\uE946", "Status", null, () => Program.RunJanOS("protect status")),
            Link(Blue, "\uEA18", "Windows Security", null, () => Apps.Open("windowsdefender:")) });
        return y;
    }

    // ---- rows: (kind, draw) are built here and drawn by Group
    class Row
    {
        public int Kind;          // 0 link, 1 toggle, 2 action button, 3 info, 4 check
        public string Glyph, Title, Sub, Value;
        public Color Tile;
        public bool On;
        public Action Act;
        public Action<bool> Set;
    }

    Row Link(Color tile, string glyph, string t, string value, Action act) { return new Row { Kind = 0, Tile = tile, Glyph = glyph, Title = t, Value = value, Act = act }; }
    Row Toggle(string t, string sub, bool on, Action<bool> set) { return new Row { Kind = 1, Title = t, Sub = sub, On = on, Set = set }; }
    Row Action(string t, string sub, string button, Action act) { return new Row { Kind = 2, Title = t, Sub = sub, Value = button, Act = act }; }
    Row Info(string t, string sub) { return new Row { Kind = 3, Title = t, Sub = sub }; }
    Row Check(string t, bool on, Action act) { return new Row { Kind = 4, Title = t, On = on, Act = act }; }

    int Group(Graphics g, Rectangle a, int y, Row[] rows)
    {
        int rh = S(56);
        var card = new Rectangle(a.X, y, a.Width, rows.Length * rh);
        Fill(g, card);
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var r = new Rectangle(card.X, card.Y + i * rh, card.Width, rh);
            if (i > 0) { using (var p = new Pen(Sep)) { g.DrawLine(p, r.X + (row.Glyph != null ? S(60) : S(18)), r.Y, r.Right - S(18), r.Y); } }
            bool clickable = row.Kind != 3;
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
                Hot(r, row.Act);
            }
            else if (row.Kind == 1)
            {
                var sw = new Rectangle(right - S(44), r.Y + (rh - S(26)) / 2, S(44), S(26));
                DrawSwitch(g, sw, row.On);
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
            else if (row.Kind == 4)
            {
                if (row.On) { using (var p = new Pen(Theme.Accent, S(2.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLines(p, new[] { new Point(right - S(16), r.Y + S(28)), new Point(right - S(10), r.Y + S(34)), new Point(right, r.Y + S(21)) }); } }
                right -= S(26);
                Hot(r, row.Act);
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

    void DrawSwitch(Graphics g, Rectangle r, bool on)
    {
        using (var path = Theme.Round(r, r.Height / 2f))
        using (var b = new SolidBrush(on ? Color.FromArgb(52, 199, 89) : (Theme.Dark ? Color.FromArgb(80, 80, 86) : Color.FromArgb(214, 214, 218)))) { g.FillPath(b, path); }
        int k = r.Height - S(4);
        var knob = new Rectangle(on ? r.Right - k - S(2) : r.X + S(2), r.Y + S(2), k, k);
        using (var sb = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) { g.FillEllipse(sb, knob.X, knob.Y + S(1), k, k); }
        g.FillEllipse(Brushes.White, knob);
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

static class Program
{
    static MenuBar bar;
    static string settingsPage;
    static Point previewClick = new Point(-1, -1);   // a preview's -click x,y: a click in JanOS Settings, then the picture 12 s later

    [STAThread]
    static int Main(string[] args)
    {
        int preview = 0, after = 0;
        string shot = null;
        bool menu = false;
        string searchText = null;
        int timerSecs = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "-timer" && i + 1 < args.Length) { int.TryParse(args[++i], out timerSecs); continue; }
            if (args[i] == "-search" && i + 1 < args.Length) { searchText = args[++i]; continue; }
            if (args[i] == "-settings" && i + 1 < args.Length) { settingsPage = args[++i]; continue; }
            if (args[i] == "-dockpicture" && i + 1 < args.Length) { DockBar.PictureFile = args[++i]; continue; }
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
            else if (args[i] == "-restore") { ShowTaskbar(true); return 0; }
            else if (args[i] == "-icons" && i + 1 < args.Length) { return DesktopIcons(args[i + 1] == "show"); }
        }
        if (after > 0) { try { Process.GetProcessById(after).WaitForExit(8000); } catch (Exception) { } }

        bool first;
        using (var one = new Mutex(true, preview > 0 ? @"Local\JanOSDesktopPreview" : @"Local\JanOSDesktop", out first))
        {
            if (!first) { return 0; }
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
            bar = new MenuBar(preview > 0, scale);
            var dock = new DockBar(preview > 0, scale);
            bar.DockWindow = dock;
            dock.Bar = bar;
            if (preview > 0) { Preview(preview, shot, menu, searchText, dock); if (timerSecs > 0) { bar.StartTimer(TimeSpan.FromSeconds(timerSecs)); } }
            else
            {
                Log.Write("started");
                ShowTaskbar(false);
                Application.ApplicationExit += (s, e) => { ShowTaskbar(true); Log.Write("quit"); };
            }
            // janos sets this event to make it quit cleanly (a preview has its own, for tests)
            var quit = new EventWaitHandle(false, EventResetMode.ManualReset, preview > 0 ? @"Local\JanOSDesktopPreviewQuit" : @"Local\JanOSDesktopQuit");
            quit.Reset();
            ThreadPool.RegisterWaitForSingleObject(quit, (s, timedOut) => bar.BeginInvoke(new Action(Application.Exit)), null, -1, true);
            dock.Show();
            Application.Run(bar);
            GC.KeepAlive(one);
        }
        return 0;
    }

    static void Preview(int seconds, string shot, bool menu, string searchText, DockBar dock)
    {
        var t = new System.Windows.Forms.Timer { Interval = 900 };
        int step = 0;
        t.Tick += (s, e) =>
        {
            step++;
            if (step == 1 && searchText != null) { bar.OpenSearch(searchText); }
            else if (step == 1 && menu) { bar.OpenLogoMenu(); }
            if (step == 1 && settingsPage != null) { SettingsWindow.Show(settingsPage, bar.UiScale); }
            if (step == 2 && previewClick.X >= 0) { SettingsWindow.ClickAt(previewClick); }
            if (step == (previewClick.X >= 0 ? 16 : 3) && shot != null) { Shot(shot, dock); }
            if (step * 900 >= seconds * 1000) { t.Stop(); Application.Exit(); }
        };
        t.Start();
    }

    // a picture of JanOS Desktop's own windows only: the menu bar, the open menu and the Dock, one under the other
    static void Shot(string file, DockBar dock)
    {
        try
        {
            // Settings open: its own drawing (other windows may be in front of it)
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
    static int DesktopIcons(bool show)
    {
        IntPtr view = Native.FindWindowEx(Native.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr w = IntPtr.Zero;
        while (view == IntPtr.Zero && (w = Native.FindWindowEx(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
        {
            view = Native.FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
        }
        if (view == IntPtr.Zero) { return 2; }
        IntPtr list = Native.FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
        bool shown = list != IntPtr.Zero && Native.IsWindowVisible(list);
        if (shown != show) { Native.SendMessage(view, 0x111, new IntPtr(0x7402), IntPtr.Zero); }
        return 0;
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

    public static void RunJanOS(string args)
    {
        string janos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\app\janos.cmd");
        Apps.Open(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/k \"\"" + janos + "\" " + args + "\"");
    }

    static string AppDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\app"); } }
    static readonly string stateFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"JanOS\state.json");

    // a janos command with no window; done gets its exit code and what it wrote (on a pool thread)
    public static void RunHidden(string args, Action<int, string> done)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            int code = -1;
            string output = "";
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(AppDir, @"src\janos.ps1") + "\" " + args)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WindowStyle = ProcessWindowStyle.Hidden, StandardOutputEncoding = Encoding.UTF8
                };
                using (var pr = Process.Start(psi))
                {
                    var err = pr.StandardError.ReadToEndAsync();
                    output = pr.StandardOutput.ReadToEnd();
                    if (!pr.WaitForExit(120000)) { try { pr.Kill(); } catch (Exception) { } }
                    output += err.Result;
                    code = pr.HasExited ? pr.ExitCode : -1;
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
