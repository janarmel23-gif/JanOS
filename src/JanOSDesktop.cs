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
    readonly uint edge;     // 0 = left, 1 = top, 2 = right, 3 = bottom
    public uint Edge { get { return edge; } }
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
        "Wi-Fi|settings:wifi", "Bluetooth & devices|settings:bluetooth", "Network & internet|settings:network",
        "VPN|ms-settings:network-vpn", "Display and brightness|settings:displays", "Night Shift (warmer colors at night)|settings:displays",
        "Sound and volume|settings:sound", "Notifications|settings:notifications", "Focus (do not disturb)|settings:focus",
        "Battery & power|settings:battery", "Energy saver|settings:battery", "Storage|settings:storage",
        "Apps (installed apps)|ms-settings:appsfeatures", "Default apps|ms-settings:defaultapps", "Login items (startup apps)|settings:loginitems",
        "Personalization|ms-settings:personalization", "Wallpaper (background)|settings:wallpaper",
        "Colors, accent color and dark mode|ms-settings:personalization-colors", "Themes|ms-settings:themes",
        "Lock screen and screen saver|settings:lockscreen", "Fonts|ms-settings:fonts", "Mouse|settings:mouse",
        "Touchpad|ms-settings:devices-touchpad", "Keyboard|settings:keyboard", "Printers & scanners|ms-settings:printers",
        "Users & accounts|settings:users", "Sign-in options and password|ms-settings:signinoptions", "Date & time|settings:datetime",
        "Language & region|settings:language", "Privacy & security|settings:privacy", "Camera privacy|settings:privacy",
        "Microphone privacy|settings:privacy", "Location|settings:privacy", "Windows Update|ms-settings:windowsupdate",
        "Windows Security (antivirus)|windowsdefender:", "Accessibility|settings:accessibility", "Text size|ms-settings:easeofaccess-display",
        "About this PC|settings:about", "Family and parental controls|ms-settings:family-group", "Clipboard history|ms-settings:clipboard",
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
    public void Clear() { all.Clear(); }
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
        var screen = Screen.FromPoint(anchor).WorkingArea;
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
            () => { Close(false); Native.LockWorkStation(); },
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
    readonly ControlCenter control;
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
        Bounds = new Rectangle(Program.Hidden ? -32000 : s.Left, preview ? s.Top + s.Height / 4 : s.Top, s.Width, barHeight);
        LoadBack();
        BuildLogoMenu();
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
        if (DockWindow != null) { DockWindow.Reload(); }
        if (!preview) { SearchKey(); Screens.Follow(false); Notify.Follow(); }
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
        control.Open(view, new Point(Left + under.Right + S(6), Bottom + S(6)));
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
        if (e.Category == UserPreferenceCategory.Locale) { Program.LocaleChanged(); return; }
        if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color && e.Category != UserPreferenceCategory.VisualStyle && e.Category != UserPreferenceCategory.Desktop) { return; }
        Theme.Load();
        LoadBack();
        Invalidate();
        if (DockWindow != null) { DockWindow.Render(); }
    }

    void OnDisplay(object s, EventArgs e)
    {
        var b = Screen.PrimaryScreen.Bounds;
        if (appBar != null) { appBar.Place(); Bounds = appBar.Rect; } else { Bounds = new Rectangle(Program.Hidden ? -32000 : b.Left, b.Top + b.Height / 4, b.Width, barHeight); }
        LoadBack();
        if (DockWindow != null) { DockWindow.Reserve(); DockWindow.Render(); }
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
        }
        catch (Exception ex) { Log.Write("front window: " + ex.Message); }
    }

    void BuildLogoMenu()
    {
        logoMenu = Menus.New();
        Menus.Add(logoMenu, "About This PC", () => SettingsWindow.Show("about", scale));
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
        else if (batteryRect.Contains(e.Location)) { ToggleControl("battery", batteryRect); }
        else if (searchRect.Contains(e.Location)) { ToggleSearch(); }
        else if (mediaRect.Contains(e.Location)) { ShowMenu(MediaMenu(), mediaRect); }
        else if (timerRect.Contains(e.Location)) { ShowMenu(TimerMenu(), timerRect); }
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
        if (autoHide && !preview) { slide.Set(1); tucked = true; Render(); }
    }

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

    public void Reserve() { if (appBar != null) { appBar.Register(); } }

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
        icon = S(size);
        pad = Math.Max(S(5), icon / 6);
        gap = Math.Max(S(4), icon / 8);
        dotSpace = S(8);
        labelSpace = Vertical ? S(240) : S(34);
        mainMargin = Vertical ? S(24) : S(90);
        room = Math.Max(magnify > 0 ? S(magnify) - icon : 0, bounce ? icon / 2 + S(4) : 0);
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
        CheckApps(true);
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
            if (appBar == null) { appBar = new AppBar(this, want, Reserved()); }
            else { appBar.Resize(Reserved()); }
        }
    }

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

    void LoadRecent()
    {
        try
        {
            if (File.Exists(RecentFile))
            {
                foreach (string l in File.ReadAllLines(RecentFile)) { if (l.Trim().Length > 0 && File.Exists(l.Trim())) { recent.Add(l.Trim()); } }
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
                foreach (string exe in after) { items.Add(new DockItem { Path = exe, Exe = exe, Name = Apps.NameOfExe(exe), Running = true }); }
                foreach (string exe in lately) { items.Add(new DockItem { Path = exe, Exe = exe, Name = Apps.NameOfExe(exe), Recent = true }); }
                changed = true;
            }
            if (TrashChanged()) { changed = true; }
            if (changed) { Render(); }
        }
        catch (Exception ex) { Log.Write("dock check: " + ex.Message); }
    }

    // ---- where things go
    Rectangle ScreenArea()
    {
        var s = Screen.PrimaryScreen.Bounds;
        if (!Vertical) { return s; }
        int top = Bar != null && Bar.Visible && Bar.Top <= s.Top + 2 ? Bar.Bottom : s.Top;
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
        int extra = magnify > 0 ? S(magnify) - icon : 0;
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
        int baseLen = BaseLength(pinned);
        int baseStart = areaStart + (areaLen - baseLen) / 2;
        int len;
        var sizes = Sizes(baseStart, pinned, out len);
        int start = areaStart + (areaLen - len) / 2;
        int t = Thickness();
        cross = S(4) + t + room + labelSpace;
        int mainLen = len + mainMargin * 2;
        var screen = Screen.PrimaryScreen.Bounds;

        // auto-hide: out of sight, only a thin strip is left at the edge to bring it back
        if (tucked && !slide.Moving && !preview)
        {
            int strip = S(3);
            cross = strip;
            using (var thin = new Bitmap(Vertical ? strip : baseLen, Vertical ? baseLen : strip, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(thin)) { g.Clear(Color.FromArgb(1, 0, 0, 0)); }
                var at = edge == "left" ? new Point(screen.Left, baseStart) : edge == "right" ? new Point(screen.Right - strip, baseStart) : new Point(baseStart, screen.Bottom - strip);
                body = new Rectangle(Point.Empty, thin.Size);
                Layered.Apply(this, thin, Program.Hidden ? new Point(-32000, -32000) : at);
            }
            return;
        }

        body = R(mainMargin, S(4), len, t);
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
                using (var b = new SolidBrush(Theme.DockBack))
                using (var p = new Pen(Theme.DockEdge))
                {
                    g.FillPath(b, path);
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
                int src = magnify > 0 ? Math.Max(icon, S(magnify)) : icon;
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
                    if (!held) { g.DrawImage(Icons.Get(it.Path, src), r); }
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
            // where the window goes: at the screen's edge, centered along it, slid out while hiding
            int outBy = (int)Math.Round(slide.Value * (S(4) + t + S(6)));
            Point at;
            int windowStart = start - mainMargin;
            if (edge == "left") { at = new Point(screen.Left - outBy, windowStart); }
            else if (edge == "right") { at = new Point(screen.Right - cross + outBy, windowStart); }
            else { at = new Point(windowStart, (preview ? screen.Top + screen.Height / 2 + cross : screen.Bottom) - cross + outBy); }
            if (Program.Hidden) { at = new Point(-32000, -32000); }
            Layered.Apply(this, bmp, at);
            if (PictureFile != null) { bmp.Save(PictureFile, ImageFormat.Png); PictureFile = null; }
        }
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
    public Rectangle MinimizeTarget(string exe)
    {
        if (!Visible || body.IsEmpty) { return Rectangle.Empty; }
        if (tucked)
        {
            var b = BodyBounds;
            return new Rectangle(b.X + (b.Width - icon) / 2, b.Y + (b.Height - icon) / 2, icon, icon);
        }
        var it = exe == null ? null : shown.FirstOrDefault(i => i.Exe != null && !i.Icon.IsEmpty && i.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
        var r = it != null ? it.Icon : (shown.Count > 0 ? shown[shown.Count - 1].Icon : body);
        return new Rectangle(Left + r.X, Top + r.Y, r.Width, r.Height);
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
        ghost.ShowAt(Icons.Get(pressed.Path, magnify > 0 ? Math.Max(icon, S(magnify)) : icon), icon, c, dragOut, scale);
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
                Menus.Add(m, "Empty Trash\u2026", () => { Native.SHEmptyRecycleBin(Handle, null, 0); Icons.Forget(Trash); trashCount = -1; Render(); });
            }
            Menus.Line(m);
            Menus.Add(m, "Hide Downloads and Trash", () => Prefs.Set("dock_ends", "0"));
        }
        else
        {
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

// Minimizing a window: JanOS shows it pouring into its icon in the Dock, with a genie curve. Windows' compositor
// (DWM) draws the window's last picture in strips, so the graphics chip does the work and the processor stays free.
// The strips are drawn on a see-through, click-through window over the screen, for half a second. Off when
// animations are off, and when Windows animates minimizing itself (then both would show).
class Genie : Form
{
    [StructLayout(LayoutKind.Sequential)]
    struct THUMB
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
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref THUMB props);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out Native.SIZE size);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref PLACEMENT p);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref ANIMATIONINFO info, uint ini);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);

    const int Strips = 14, Duration = 480;
    readonly Native.WinEventProc proc;
    readonly IntPtr hook;
    readonly Func<string, Rectangle> target;
    readonly List<IntPtr> thumbs = new List<IntPtr>();
    Rectangle from, to;
    Size source;
    int start;
    bool running;

    public Genie(Func<string, Rectangle> target)
    {
        this.target = target;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(1, 2, 3);
        TransparencyKey = BackColor;
        Bounds = SystemInformation.VirtualScreen;
        proc = OnMinimize;
        hook = Native.SetWinEventHook(0x16, 0x16, IntPtr.Zero, proc, 0, 0, 0);    // EVENT_SYSTEM_MINIMIZESTART
        FormClosed += (s, e) => Native.UnhookWinEvent(hook);
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x20 | 0x80 | 0x08000000; return cp; } }   // click-through, tool window, no activation
    protected override bool ShowWithoutActivation { get { return true; } }

    static bool WindowsAnimates()
    {
        var a = new ANIMATIONINFO { Size = 8 };
        return SystemParametersInfo(0x48, 8, ref a, 0) && a.MinAnimate != 0;
    }

    void OnMinimize(IntPtr h, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (obj != 0 || child != 0 || hwnd == IntPtr.Zero || running || Motion.Reduced || WindowsAnimates()) { return; }
        try
        {
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == (uint)Process.GetCurrentProcess().Id) { return; }
            if ((GetWindowLong(hwnd, -20) & 0x80) != 0) { return; }          // tool windows have no Dock icon
            var p = new PLACEMENT { Length = Marshal.SizeOf(typeof(PLACEMENT)) };
            if (!GetWindowPlacement(hwnd, ref p)) { return; }
            var normal = Rectangle.FromLTRB(p.Normal.Left, p.Normal.Top, p.Normal.Right, p.Normal.Bottom);
            var screen = Screen.FromRectangle(normal);
            // where it was: the screen's work area when it was maximized, else its own place (given in work-area coordinates)
            Rectangle was = (p.Flags & 2) != 0 ? screen.WorkingArea
                : new Rectangle(normal.X + screen.WorkingArea.X - screen.Bounds.X, normal.Y + screen.WorkingArea.Y - screen.Bounds.Y, normal.Width, normal.Height);
            var into = target(Apps.ExeOfPid(pid));
            if (into.IsEmpty || was.Width < 40 || was.Height < 40) { return; }
            Play(hwnd, was, into);
        }
        catch (Exception ex) { Log.Write("minimize animation: " + ex.Message); Stop(); }
    }

    void Play(IntPtr hwnd, Rectangle was, Rectangle into)
    {
        Bounds = SystemInformation.VirtualScreen;
        if (!Visible) { Show(); }
        for (int i = 0; i < Strips; i++)
        {
            IntPtr t;
            if (DwmRegisterThumbnail(Handle, hwnd, out t) != 0) { Stop(); return; }
            thumbs.Add(t);
        }
        Native.SIZE size;
        if (DwmQueryThumbnailSourceSize(thumbs[0], out size) != 0 || size.cx <= 0 || size.cy <= 0) { Stop(); return; }
        source = new Size(size.cx, size.cy);
        from = new Rectangle(was.X - Left, was.Y - Top, was.Width, was.Height);
        to = new Rectangle(into.X - Left, into.Y - Top, into.Width, into.Height);
        start = Environment.TickCount;
        running = true;
        Frame();
        Motion.Run(Frame);
    }

    // each strip runs its own way: the bottom ones reach the icon first, which bends the window like a genie's smoke
    bool Frame()
    {
        if (!running) { return false; }
        double t = Math.Min(1, (Environment.TickCount - start) / (double)Duration);
        byte alpha = (byte)(255 * (t < 0.75 ? 1 : 1 - (t - 0.75) / 0.25));
        for (int i = 0; i < thumbs.Count; i++)
        {
            double u0 = i / (double)Strips, u1 = (i + 1) / (double)Strips, um = (u0 + u1) / 2;
            double p = Motion.EaseOut(Motion.Clamp(t * 1.55 - (1 - um) * 0.55));
            double w = Motion.Lerp(from.Width, to.Width, p);
            double cx = Motion.Lerp(from.X + from.Width / 2f, to.X + to.Width / 2f, p);
            double top = Motion.Lerp((float)(from.Y + from.Height * u0), (float)(to.Y + to.Height * u0), p);
            double bottom = Motion.Lerp((float)(from.Y + from.Height * u1), (float)(to.Y + to.Height * u1), p);
            var props = new THUMB
            {
                Flags = 1 | 2 | 4 | 8,
                Dest = new Native.RECT { Left = (int)(cx - w / 2), Top = (int)Math.Round(top), Right = (int)(cx + w / 2), Bottom = Math.Max((int)Math.Round(top) + 1, (int)Math.Round(bottom) + 1) },
                Source = new Native.RECT { Left = 0, Top = (int)(source.Height * u0), Right = source.Width, Bottom = (int)Math.Ceiling(source.Height * u1) },
                Opacity = alpha,
                Visible = 1
            };
            DwmUpdateThumbnailProperties(thumbs[i], ref props);
        }
        if (t >= 1) { Stop(); return false; }
        return true;
    }

    void Stop()
    {
        foreach (var t in thumbs) { DwmUnregisterThumbnail(t); }
        thumbs.Clear();
        running = false;
        if (Visible) { Hide(); }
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
        new Item { Title = "Software Update", Glyph = "\uE895", Tile = Gray, Target = "page:update", Group = 5 },
    };

    // pages under General, with their titles
    static readonly string[][] SubPages = {
        new[] { "about", "About" }, new[] { "storage", "Storage" }, new[] { "datetime", "Date & Time" },
        new[] { "language", "Language & Region" }, new[] { "loginitems", "Login Items" } };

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
        if (Program.Hidden) { Location = new Point(-32000, -32000); ShowInTaskbar = false; }
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        find.Changed += () => { sideScroll = 0; sideGoal = 0; Invalidate(); };
        glass = Prefs.GetInt("glass", 45, 0, 100);
        Prefs.Changed += OnPrefs;
        FormClosed += (s, e) => { Prefs.Changed -= OnPrefs; refresh.Stop(); };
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
            DrawText(g, it.Title, side, sel ? Color.White : Ink, new Rectangle(row.X + S(44), row.Y, row.Width - S(50), row.Height));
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
            case "about": y = AboutPage(g, area, y); break;
            case "storage": y = StoragePage(g, area, y); break;
            case "datetime": y = DateTimePage(g, area, y); break;
            case "language": y = LanguagePage(g, area, y); break;
            case "loginitems": y = LoginItemsPage(g, area, y); break;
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
            Link(Gray, "\uE895", "Software Update", null, () => Go("update")),
            Link(Gray, "\uEDA2", "Storage", null, () => Go("storage")) });
        y = Group(g, a, y, new[] {
            Link(Blue, "\uEC92", "Date & Time", null, () => Go("datetime")),
            Link(Blue, "\uE774", "Language & Region", null, () => Go("language")),
            Link(Gray, "\uE7E8", "Login Items", null, () => Go("loginitems")) });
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
        y = Section(g, a, y, "Dock");
        y = Group(g, a, y, dock.ToArray());
        y = Note(g, a, y, "Drag an icon along the Dock to move it, or up and away from it to remove it.");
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
        public int Kind;          // 0 link, 1 toggle, 2 action button, 3 info, 4 check, 5 choice, 6 slider, 7 item
        public string Glyph, Title, Sub, Value, Key, Low, High;
        public Color Tile;
        public bool On;
        public Action Act;
        public Action<bool> Set;
        public string[] Options;
        public int Selected, Num, Min, Max;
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
        Invalidate();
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
        new[] { "Keyboard Shortcuts", "keyboard" }, new[] { "Tracking speed", "mouse" }, new[] { "Double-click speed", "mouse" }, new[] { "Scrolling speed", "mouse" },
        new[] { "Use the right button as the main button", "mouse" }, new[] { "Location Services", "privacy" }, new[] { "Camera", "privacy" },
        new[] { "Microphone", "privacy" }, new[] { "Firewall", "privacy" }, new[] { "Microsoft Defender", "privacy" }, new[] { "Start Screen Saver when inactive", "lockscreen" },
        new[] { "Require password", "lockscreen" }, new[] { "Lock Screen", "lockscreen" }, new[] { "Trash", "storage" }, new[] { "Temporary files", "storage" },
        new[] { "Downloads", "storage" }, new[] { "Time zone", "datetime" }, new[] { "24-hour time", "datetime" }, new[] { "First day of week", "datetime" },
        new[] { "Formats", "language" }, new[] { "Region", "language" }, new[] { "Input Sources", "language" }, new[] { "Open at Login", "loginitems" },
        new[] { "Do Not Disturb", "focus" }, new[] { "Allow notifications", "notifications" }, new[] { "Show on the lock screen", "notifications" },
        new[] { "Fill Screen", "wallpaper" }, new[] { "Colors", "wallpaper" }, new[] { "Pictures", "wallpaper" }, new[] { "Proxy", "network" },
        new[] { "Processor", "about" }, new[] { "Memory", "about" }, new[] { "Serial number", "about" }, new[] { "Animations", "appearance" },
        new[] { "Logo", "menubar" }, new[] { "Other Users on This PC", "users" } };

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
        // placeholder lines under the text, with a light passing over them
        using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(12, 0, 0, 0)))
        {
            using (var path = Theme.Round(new Rectangle(card.Right - S(160), card.Y + S(22), S(130), S(12)), S(6))) { g.FillPath(b, path); }
        }
        Shimmer(g, card);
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
            if (d.Contains("hyper-v") || d.Contains("vethernet") || d.Contains("wsl") || d.Contains("pseudo") || d.Contains("kernel debug")) { continue; }
            var ad = new Adapter { Name = ni.Name, Up = ni.OperationalStatus == OperationalStatus.Up, Speed = ni.Speed, Wifi = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 };
            ad.Kind = ad.Wifi ? "Wi-Fi" : d.Contains("bluetooth") ? "Bluetooth" : (d.Contains("vpn") || d.Contains("tap-") || d.Contains("wireguard") || d.Contains("tailscale") || d.Contains("zerotier")) ? "VPN" : "Ethernet";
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
        // resolution and refresh rate of the main display
        var main = screens[0];
        var cur = Screens.Current(main.DeviceName);
        var modes = Data("modes", () => Screens.Modes(main.DeviceName)) as List<Screens.DEVMODE>;
        var rows = new List<Row>();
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
            Toggle("Show on the lock screen", null, Notify.Global("NOC_GLOBAL_SETTING_ALLOW_TOASTS_ABOVE_LOCK"), on => Notify.SetGlobal("NOC_GLOBAL_SETTING_ALLOW_TOASTS_ABOVE_LOCK", on)),
            Toggle("Play sound for notifications", null, Notify.Global("NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND"), on => Notify.SetGlobal("NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND", on)) });
        y = Section(g, a, y, "Application Notifications");
        var apps = Data("notify-apps", () =>
        {
            if (AppIndex.Apps.Count == 0) { var done = new ManualResetEvent(false); Action ok = () => done.Set(); AppIndex.Loaded += ok; AppIndex.Refresh(); done.WaitOne(15000); AppIndex.Loaded -= ok; }
            return Notify.List();
        }) as List<Notify.App>;
        if (apps == null) { return Wait(g, a, y, "Reading the apps\u2026"); }
        if (apps.Count == 0) { return Wait(g, a, y, "No app has shown a notification yet"); }
        return Group(g, a, y, apps.Select(p => Toggle(p.Name, null, p.On, on => { Notify.SetApp(p.Id, on); Forget("notify-apps"); })).ToArray());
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
    int LockPage(Graphics g, Rectangle a, int y)
    {
        y = Group(g, a, y, new[] { Tiled(Action("Lock Screen", "Windows+L does it too", "Lock Now", () => Native.LockWorkStation()), Gray, "\uE72E") });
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
        return Note(g, a, y, "Passwords, PINs and Windows Hello stay in Windows' own secure screens. JanOS never sees or keeps them.");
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
            Fact("Memory", ThisPC.Size(ThisPC.Memory()) + ", " + ThisPC.MemoryLoad() + "% in use"),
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
        return Group(g, a, y, new[] { Link(Gray, "\uE765", "Keyboard", null, () => Go("keyboard")), Link(Gray, "\uE962", "Mouse", null, () => Go("mouse")) });
    }

    int KeyboardPage(Graphics g, Rectangle a, int y)
    {
        y = Group(g, a, y, new[] {
            Slider("repeat", "Key repeat rate", Access.KeyRepeat, 0, 31, null, v => Access.SetKeyRepeat(v), "\uE916", "\uE916"),
            Slider("delay", "Delay until repeat", 3 - Access.KeyDelay, 0, 3, null, v => Access.SetKeyDelay(3 - v), "\uE916", "\uE916"),
            Toggle("Sticky Keys", null, Access.StickyKeys, v => Access.SetStickyKeys(v)) });
        y = Section(g, a, y, "Keyboard Shortcuts");
        y = Group(g, a, y, new[] {
            Fact("Search or Ask", "Alt+Space"), Fact("Lock screen", "Windows+L"), Fact("Screenshot", "Windows+Shift+S"),
            Fact("Show the desktop", "Windows+D"), Fact("All windows", "Windows+Tab"), Fact("Switch apps", "Alt+Tab"), Fact("Close a window", "Alt+F4") });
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
        textHeight = TextRenderer.MeasureText(text ?? "", font, new Size(w - S(56), 1000), TextFormatFlags.WordBreak).Height;
        int h = S(150) + textHeight + (input > 0 ? S(54) : 0) + (input == 2 ? S(30) : 0) + (seconds > 0 ? S(22) : 0);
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

static class Program
{
    static MenuBar bar;
    static string settingsPage;
    static string controlView = "main";
    // -hidden (with -preview): nothing on the screen and no focus taken; for pictures of JanOS Settings while someone uses the PC
    public static bool Hidden, MotionTest;
    static Genie minimizer;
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
            else if (args[i] == "-control") { controls = true; if (i + 1 < args.Length && !args[i + 1].StartsWith("-")) { controlView = args[++i]; } }
            else if (args[i] == "-hidden") { Hidden = true; }
            else if (args[i] == "-genie") { genie = true; }
            else if (args[i] == "-motion") { MotionTest = true; }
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
            else if (DockBar.PictureFile != null) { dock.TestPicture(); }   // hidden: drawn off-screen for its picture only
            // windows pour into the Dock as they minimize (a preview only with -genie, for tests)
            if (!Hidden && (preview == 0 || genie)) { minimizer = new Genie(exe => dock.MinimizeTarget(exe)); }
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
            if (step == 1 && settingsPage != null) { SettingsWindow.Show(settingsPage, bar.UiScale); }
            if (step == 2 && previewClick.X >= 0) { SettingsWindow.ClickAt(previewClick); }
            if (Hidden && step >= 2) { SettingsWindow.PaintHidden(); }
            if (MotionTest && step >= 3 && step < 14) { SettingsWindow.TestMotion(step); ControlCenter.TestMotion(step); }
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
            if (ControlCenter.Picture(file)) { return; }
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
