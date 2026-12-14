using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.IO;

sealed class Preview
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int left, top, right, bottom;
    }
    delegate bool EnumProc(IntPtr h, IntPtr data);
    [DllImport("user32.dll")]
    static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr data);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]
    static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(Point pt);
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetProp(IntPtr hwnd, string key);
    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l);

    internal bool Shortcut(bool escape)
    {
        int mode = (int)GetProp(Window, "WiredCast.Preview");
        return (mode == 2 || (mode == 1 && !escape)) && GetForegroundWindow() == Window &&
               PostMessage(Window, ScreenSession.TogglePreview, escape ? (IntPtr)1 : IntPtr.Zero, IntPtr.Zero);
    }
    static Rectangle Bounds(IntPtr h)
    {
        Rect r;
        return GetWindowRect(h, out r) ? Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom) : Rectangle.Empty;
    }
    internal static Rectangle Fit(Rectangle box, int w, int h)
    {
        if (w <= 0 || h <= 0 || box.Width < 2 || box.Height < 2)
            return Rectangle.Empty;
        double scale = Math.Min(box.Width / (double)w, box.Height / (double)h);
        int width = (int)Math.Round(scale * w), height = (int)Math.Round(scale * h);
        return new Rectangle(box.X + (box.Width - width) / 2, box.Y + (box.Height - height) / 2, width, height);
    }
    internal static Point Map(Rectangle box, Point p)
    {
        return new Point((int)Math.Round((p.X - box.Left) * 65535.0 / (box.Width - 1)),
                         (int)Math.Round((p.Y - box.Top) * 65535.0 / (box.Height - 1)));
    }
    public IntPtr Window, Panel;
    public int Width, Height;
    public long Frames;
    public string Mode;
    public long Seen;
    public bool Fresh
    {
        get {
            return Worker.Now - Seen <= 3200;
        }
    }
    public bool Hit(Point p, out Point mapped)
    {
        mapped = Point.Empty;
        if (Panel == IntPtr.Zero || !IsWindowVisible(Panel) || !IsWindowEnabled(Window) || IsIconic(Window) ||
            WindowFromPoint(p) != Panel)
            return false;
        // A menu or dialog from WiredCast must retain keyboard ownership.
        if (GetForegroundWindow() != Window)
            return false;
        var rect = Fit(Bounds(Panel), Width, Height);
        if (!rect.Contains(p))
            return false;
        mapped = Map(rect, p);
        return true;
    }
    internal Rectangle Picture
    {
        get {
            return Fit(Bounds(Panel), Width, Height);
        }
    }
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr data);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);

    internal static bool CanReview(int tier, bool request = false)
    {
        bool available = false;
        EnumWindows(delegate(IntPtr root, IntPtr unused) {
            if (GetProp(root, "WiredCast.Receiver").ToInt64() != ScreenSession.Number ||
                !IsWindowEnabled(root) || !MatchesReceiver(root))
                return true;
            int current = (int)GetProp(root, "WiredCast.VideoTier");
            available = current != 0 && current != tier + 1;
            if (available && request)
                available = PostMessage(root, ScreenSession.RecommendVideo, (IntPtr)tier, IntPtr.Zero);
            return false;
        }, IntPtr.Zero);
        return available;
    }

    static bool MatchesReceiver(IntPtr root)
    {
        int pid;
        GetWindowThreadProcessId(root, out pid);
        try
        {
            using (var proc = Process.GetProcessById(pid))
            {
                var path = Path.GetFullPath(proc.MainModule.FileName);
                var expected = Path.GetFullPath(Path.Combine(Program.Here, @"..\WiredCast.exe"));
                if (!String.Equals(path, expected, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }
        catch (Exception)
        {
            return false;
        }
        return true;
    }

    // MainWindowHandle can refer to the dashboard even when the video is
    // detached. Resolve the render surface by screen number and actual owner.
    public static Preview Read(Preview previous)
    {
        Preview result = null;
        var foreground = GetForegroundWindow();
        EnumWindows(delegate(IntPtr root, IntPtr unused) {
            if (!IsWindowVisible(root) || IsIconic(root) ||
                GetProp(root, "WiredCast.KVM").ToInt64() != ScreenSession.Number)
                return true;
            if (!MatchesReceiver(root))
                return true;
            EnumChildWindows(root, delegate(IntPtr panel, IntPtr ignored) {
                int mode = (int)GetProp(panel, "WiredCast.Mode");
                if (mode < 1 || mode > 3 || !IsWindowVisible(panel))
                    return true;
                var next = new Preview { Window = root,
                                         Panel = panel,
                                         Width = (int)GetProp(panel, "WiredCast.Width"),
                                         Height = (int)GetProp(panel, "WiredCast.Height"),
                                         Frames = GetProp(panel, "WiredCast.Frames").ToInt64(),
                                         Mode = mode == 1   ? "USB-C AirPlay"
                                                : mode == 2 ? "Direct USB"
                                                            : "LAN AirPlay" };
                if (next.Width < 2 || next.Height < 2 || next.Frames <= 0)
                    return true;
                next.Seen = previous != null && previous.Panel == panel && previous.Mode == next.Mode
                                ? (previous.Frames == next.Frames ? previous.Seen : Worker.Now)
                                : -10000;
                result = next;
                return false;
            }, IntPtr.Zero);
            return result == null || result.Window != foreground;
        }, IntPtr.Zero);
        return result;
    }
}
