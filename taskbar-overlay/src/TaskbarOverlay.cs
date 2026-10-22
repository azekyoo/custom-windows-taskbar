// TaskbarOverlay: keeps the taskbar always visible while maximized windows use the full screen,
// like auto-hide's layout but without the hiding. Works by turning auto-hide off and setting every
// monitor's work area to its full bounds; Explorer resets the work area on display/taskbar changes,
// so the app listens for those and re-applies.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

static class TaskbarOverlay
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppName = "TaskbarOverlay";
    static readonly string ConfigDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskbarOverlay");
    static readonly string OffFile = Path.Combine(ConfigDir, "off");                  // exists = overlay disabled
    static readonly string PrevStateFile = Path.Combine(ConfigDir, "prev-appbar-state"); // taskbar state before we took over
    static readonly string CutFile = Path.Combine(ConfigDir, "cut");                  // exists = cut taskbar to its icons

    static NotifyIcon tray;
    static Icon onIcon, offIcon;
    static System.Windows.Forms.Timer reapply, poll, cutPoll;
    static bool enabled, cut;
    static readonly Dictionary<IntPtr, string> cutShapes = new Dictionary<IntPtr, string>();   // taskbar -> islands last applied

    [STAThread]
    static void Main(string[] args)
    {
        // TaskbarOverlay.exe --preview <dir>: write the icons as PNGs at tray sizes, for checking the design.
        if (args.Length == 2 && args[0] == "--preview")
        {
            foreach (int sz in new[] { 16, 24, 32 })
                foreach (bool on in new[] { true, false })
                    foreach (bool light in new[] { false, true })
                        using (var b = GlyphBitmap(sz, on, light))
                            b.Save(Path.Combine(args[1], (on ? "on-" : "off-") + (light ? "light-" : "dark-") + sz + ".png"));
            return;
        }

        bool fresh;
        var mutex = new Mutex(true, "TaskbarOverlay-single-instance", out fresh);
        if (!fresh) return;

        // Physical pixels everywhere, so monitor rects and work areas line up on scaled displays.
        try { SetProcessDpiAwarenessContext(new IntPtr(-4) /* PER_MONITOR_AWARE_V2 */); } catch { }
        Application.EnableVisualStyles();
        Directory.CreateDirectory(ConfigDir);

        onIcon = Glyph(true);
        offIcon = Glyph(false);

        var menu = new ContextMenuStrip();
        var toggleItem = new ToolStripMenuItem("Overlay taskbar", null, (s, e) => SetEnabled(!enabled));
        var cutItem = new ToolStripMenuItem("Cut to icons", null, (s, e) => SetCut(!cut));
        var startupItem = new ToolStripMenuItem("Start with Windows", null, (s, e) => SetStartup(!IsStartup()));
        menu.Items.Add(toggleItem);
        menu.Items.Add(cutItem);
        menu.Items.Add(startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Exit", null, (s, e) => Quit()));
        menu.Opening += (s, e) => { toggleItem.Checked = enabled; cutItem.Checked = cut; startupItem.Checked = IsStartup(); };

        tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) SetEnabled(!enabled); };

        // Explorer recalculates the work area a moment after these events, so re-apply on a short delay.
        reapply = new System.Windows.Forms.Timer { Interval = 400 };
        reapply.Tick += (s, e) =>
        {
            reapply.Stop();
            if (enabled) Apply();
            // Theme switches arrive as WM_SETTINGCHANGE too; redraw the glyph in the matching ink.
            onIcon = Glyph(true);
            offIcon = Glyph(false);
            tray.Icon = enabled ? onIcon : offIcon;
        };
        // Safety net for resets that arrive without a message we catch.
        poll = new System.Windows.Forms.Timer { Interval = 3000 };
        poll.Tick += (s, e) => { if (enabled) Apply(); };

        // Icons come and go as apps open and close, so the cut is re-read every second (only re-applied on change).
        cutPoll = new System.Windows.Forms.Timer { Interval = 1000 };
        cutPoll.Tick += (s, e) => { if (enabled && cut) ApplyCut(); };

        var listener = new Listener();
        listener.Changed += () => { reapply.Stop(); reapply.Start(); };

        cut = File.Exists(CutFile);
        SetEnabled(!File.Exists(OffFile));
        Application.Run();
        GC.KeepAlive(mutex);
    }

    static void SetEnabled(bool on)
    {
        enabled = on;
        try
        {
            if (on) File.Delete(OffFile);
            else File.WriteAllText(OffFile, "");
        }
        catch { }

        if (on)
        {
            if (!File.Exists(PrevStateFile))
                File.WriteAllText(PrevStateFile, GetAppBarState().ToString());
            Apply();
            poll.Start();
            if (cut) { ApplyCut(); cutPoll.Start(); }
        }
        else
        {
            poll.Stop();
            cutPoll.Stop();
            RemoveCut();
            Restore();
        }
        tray.Icon = on ? onIcon : offIcon;
        tray.Text = on ? "Taskbar overlay: on" : "Taskbar overlay: off";
    }

    // Turn auto-hide off (taskbar stays shown, always on top) and give every monitor its full bounds.
    static void Apply()
    {
        int state = GetAppBarState();
        if ((state & ABS_AUTOHIDE) != 0) SetAppBarState(state & ~ABS_AUTOHIDE);

        foreach (var m in Monitors())
        {
            if (m.Work.Equals(m.Bounds)) continue;
            // No SPIF_SENDCHANGE: the broadcast makes Explorer immediately re-reserve its strip.
            var r = m.Bounds;
            SystemParametersInfo(SPI_SETWORKAREA, 0, ref r, 0);
            GrowMaximized(m.Work, m.Bounds);
        }
    }

    // Without the broadcast, already-maximized windows keep their old size. Stretch each one on this
    // monitor by however much the work area grew, keeping its maximized frame overhang.
    static void GrowMaximized(RECT oldWork, RECT newWork)
    {
        EnumWindows((h, l) =>
        {
            if (!IsWindowVisible(h) || !IsZoomed(h)) return true;
            RECT w;
            if (!GetWindowRect(h, out w)) return true;
            int cx = (w.Left + w.Right) / 2, cy = (w.Top + w.Bottom) / 2;
            if (cx < oldWork.Left || cx >= oldWork.Right || cy < oldWork.Top || cy >= oldWork.Bottom) return true;
            int left = w.Left + newWork.Left - oldWork.Left, top = w.Top + newWork.Top - oldWork.Top;
            int right = w.Right + newWork.Right - oldWork.Right, bottom = w.Bottom + newWork.Bottom - oldWork.Bottom;
            SetWindowPos(h, IntPtr.Zero, left, top, right - left, bottom - top, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
            return true;
        }, IntPtr.Zero);
    }

    // Put the taskbar back how it was; setting the appbar state makes Explorer recompute work areas.
    static void Restore()
    {
        int prev = GetAppBarState();
        try { prev = int.Parse(File.ReadAllText(PrevStateFile)); File.Delete(PrevStateFile); } catch { }
        SetAppBarState(prev ^ ABS_AUTOHIDE);   // flip once so Explorer re-reserves even when state is unchanged
        SetAppBarState(prev);
    }

    static void SetCut(bool on)
    {
        cut = on;
        try
        {
            if (on) File.WriteAllText(CutFile, "");
            else File.Delete(CutFile);
        }
        catch { }

        if (on && enabled) { ApplyCut(); cutPoll.Start(); }
        else { cutPoll.Stop(); RemoveCut(); }
    }

    // Shrink each taskbar window to rounded islands around its buttons (Start + apps, tray + clock). Outside the
    // islands the taskbar neither draws nor takes clicks, so windows behind it are visible and clickable there.
    static void ApplyCut()
    {
        foreach (var bar in Taskbars())
        {
            RECT win;
            if (!GetWindowRect(bar, out win)) continue;
            int height = win.Bottom - win.Top;

            var buttons = new List<System.Windows.Rect>();
            try
            {
                var root = AutomationElement.FromHandle(bar);
                var found = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                foreach (AutomationElement b in found)
                {
                    var r = b.Current.BoundingRectangle;
                    if (!r.IsEmpty && r.Width > 0) buttons.Add(r);
                }
            }
            catch { }   // Explorer restarting or busy: try again next tick

            if (buttons.Count == 0) { RemoveCutFrom(bar); continue; }   // never leave a taskbar cut with nothing in it

            // Neighbours closer than the bar height belong to the same island.
            buttons.Sort((a, b) => a.Left.CompareTo(b.Left));
            var islands = new List<int[]>();
            foreach (var r in buttons)
            {
                int l = (int)r.Left - win.Left, rt = (int)r.Right - win.Left;
                var last = islands.Count > 0 ? islands[islands.Count - 1] : null;
                if (last != null && l - last[1] < height) last[1] = Math.Max(last[1], rt);
                else islands.Add(new[] { l, rt });
            }

            string shape = string.Join(";", islands.ConvertAll(i => i[0] + "-" + i[1])) + "@" + height;
            string applied;
            if (cutShapes.TryGetValue(bar, out applied) && applied == shape && HasRegion(bar)) continue;

            int radius = height / 3;
            IntPtr region = CreateRectRgn(0, 0, 0, 0);
            foreach (var i in islands)
            {
                IntPtr part = CreateRoundRectRgn(i[0], 0, i[1] + 1, height + 1, radius, radius);
                CombineRgn(region, region, part, RGN_OR);
                DeleteObject(part);
            }
            if (SetWindowRgn(bar, region, true) != 0) cutShapes[bar] = shape;   // Windows owns the region now
            else DeleteObject(region);
        }
    }

    static void RemoveCut()
    {
        foreach (var bar in Taskbars()) RemoveCutFrom(bar);
        cutShapes.Clear();
    }

    static void RemoveCutFrom(IntPtr bar)
    {
        if (HasRegion(bar)) SetWindowRgn(bar, IntPtr.Zero, true);
        cutShapes.Remove(bar);
    }

    static bool HasRegion(IntPtr wnd)
    {
        IntPtr probe = CreateRectRgn(0, 0, 0, 0);
        bool has = GetWindowRgn(wnd, probe) != 0 /* ERROR = no region */;
        DeleteObject(probe);
        return has;
    }

    static List<IntPtr> Taskbars()
    {
        var list = new List<IntPtr>();
        foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            for (var h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, cls, null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, cls, null))
                list.Add(h);
        return list;
    }

    static void Quit()
    {
        cutPoll.Stop();
        RemoveCut();
        if (enabled) { poll.Stop(); Restore(); }   // leave the off-file untouched so the next start resumes
        tray.Visible = false;
        Application.Exit();
    }

    struct Mon { public RECT Bounds, Work; }

    static List<Mon> Monitors()
    {
        var list = new List<Mon>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT rc, IntPtr data) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (GetMonitorInfo(h, ref mi)) list.Add(new Mon { Bounds = mi.rcMonitor, Work = mi.rcWork });
            return true;
        }, IntPtr.Zero);
        return list;
    }

    static Icon Glyph(bool on)
    {
        return Icon.FromHandle(GlyphBitmap(SystemInformation.SmallIconSize.Width, on, LightTaskbar()).GetHicon());
    }

    // Windows 11 tray style: thin monochrome line art, white on a dark taskbar and black on a light one.
    // A screen outline with a bar near its bottom; off dims the whole glyph. Edges sit on whole pixels so the
    // 1-logical-pixel strokes stay crisp at every scale.
    static Bitmap GlyphBitmap(int sz, bool on, bool light)
    {
        float u = sz / 16f;
        int w = Math.Max(1, (int)Math.Round(u));
        int oL = (int)Math.Round(2 * u), oR = sz - oL, oT = (int)Math.Round(3.5f * u), oB = sz - (int)Math.Round(3 * u);
        int ink = light ? 0 : 255;
        var c = Color.FromArgb(on ? 235 : 110, ink, ink, ink);

        var bmp = new Bitmap(sz, sz);
        using (var g = Graphics.FromImage(bmp))
        using (var pen = new Pen(c, w))
        using (var bar = new SolidBrush(c))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var screen = new RectangleF(oL + w / 2f, oT + w / 2f, oR - oL - w, oB - oT - w);
            using (var path = Rounded(screen, 2 * u))
                g.DrawPath(pen, path);
            int barH = w, inset = (int)Math.Round(3 * u), gap = Math.Max(1, (int)Math.Round(1.5f * u));
            g.SmoothingMode = SmoothingMode.None;
            g.FillRectangle(bar, oL + inset, oB - w - gap - barH, oR - oL - 2 * inset, barH);
        }
        return bmp;
    }

    static bool LightTaskbar()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            return k != null && (k.GetValue("SystemUsesLightTheme") as int? ?? 0) == 1;
    }


    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static bool IsStartup()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue(AppName) != null;
    }

    static void SetStartup(bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (on) k.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue(AppName, false);
        }
    }

    static int GetAppBarState()
    {
        var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)) };
        return (int)SHAppBarMessage(ABM_GETSTATE, ref d);
    }

    static void SetAppBarState(int state)
    {
        var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), lParam = (IntPtr)state };
        SHAppBarMessage(ABM_SETSTATE, ref d);
    }

    // Hidden top-level window: receives the broadcasts that mean Explorer may have reset the work area.
    class Listener : NativeWindow
    {
        public event Action Changed;
        static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");   // Explorer restarted

        public Listener() { CreateHandle(new CreateParams()); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_SETTINGCHANGE || m.Msg == WM_DISPLAYCHANGE || m.Msg == TaskbarCreated)
                if (Changed != null) Changed();
            base.WndProc(ref m);
        }
    }

    const int WM_SETTINGCHANGE = 0x001A, WM_DISPLAYCHANGE = 0x007E;
    const int SPI_SETWORKAREA = 0x002F;
    const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010, SWP_NOOWNERZORDER = 0x0200;
    const int ABM_GETSTATE = 0x4, ABM_SETSTATE = 0xA, ABS_AUTOHIDE = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [StructLayout(LayoutKind.Sequential)]
    struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public IntPtr lParam; }

    delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rc, IntPtr data);
    delegate bool WindowEnumProc(IntPtr hWnd, IntPtr data);

    const int RGN_OR = 2;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr hWnd, IntPtr rgn, bool redraw);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr hWnd, IntPtr rgn);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr dest, IntPtr a, IntPtr b, int mode);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowEnumProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT rc);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, ref RECT rc, int winIni);
    [DllImport("user32.dll")] static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(int msg, ref APPBARDATA data);
}
