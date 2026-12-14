using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Linq;
using System.IO;

sealed class CaptureInput : Form
{
    const string User = "user32.dll";
    [StructLayout(LayoutKind.Sequential)]
    struct Device
    {
        public ushort page, usage;
        public uint flags;
        public IntPtr hwnd;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int left, top, right, bottom;
    }
    delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
    [DllImport(User)]
    static extern bool RegisterRawInputDevices(Device[] list, uint n, uint size);
    [DllImport(User)]
    static extern uint GetRawInputData(IntPtr handle, uint command, IntPtr data, ref uint size, uint header);
    [DllImport(User)]
    static extern IntPtr SetWindowsHookEx(int type, Hook callback, IntPtr module, uint thread);
    [DllImport(User)]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport(User)]
    static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport(User)]
    static extern short GetAsyncKeyState(int key);
    [DllImport(User)]
    static extern bool GetCursorPos(out Point p);
    [DllImport(User)]
    static extern bool SetCursorPos(int x, int y);
    [DllImport(User)]
    static extern bool ClipCursor(ref Rect r);
    [DllImport(User, EntryPoint = "ClipCursor")]
    static extern bool Unclip(IntPtr none);
    [DllImport(User)]
    static extern bool GetClipCursor(out Rect r);
    [DllImport(User)]
    static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport(User)]
    static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint rights);
    [DllImport(User)]
    static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll")]
    static extern IntPtr GetModuleHandle(string name);
    [DllImport("winmm.dll")]
    static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")]
    static extern uint timeEndPeriod(uint period);

    readonly Options cfg;
    readonly Worker link;
    readonly Router router;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 20 };
    readonly Hook keyHook, mouseHook;
    IntPtr kh, mh, raw;
    int buttons, wheel, hWheel;
    readonly bool[] pressed = new bool[256];
    readonly bool[] eatUp = new bool[256];
    bool capturing, clipped, registered;
    long desktopDue, lastWake;
    Point normalized;
    internal volatile Preview Video;
    internal volatile bool StopRequested, Remote;
    internal volatile string Problem = "";
    StreamWriter guard;
    Process guardProcess;
    protected override bool ShowWithoutActivation
    {
        get {
            return true;
        }
    }
    protected override CreateParams CreateParams
    {
        get {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000080;
            return p;
        }
    }
    internal CaptureInput(Options o, Worker worker, Layout layout)
    {
        cfg = o;
        link = worker;
        router = new Router(o, layout);
        keyHook = Key;
        mouseHook = Mouse;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        Opacity = .01;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(12, 12);
        timer.Tick += delegate
        {
            try
            {
                TickInput();
            }
            catch (Exception e)
            {
                Abort(e.Message);
            }
        };
    }
    internal void Run()
    {
        try
        {
            var hwnd = Handle;
            if (!cfg.PreviewMode)
            {
                var info = new ProcessStartInfo(Path.Combine(Program.Here, "ipadbridge.exe"),
                                                "guard " + Process.GetCurrentProcess().Id) {
                    CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true
                };
                guardProcess = Process.Start(info);
                guard = guardProcess.StandardInput;
                guard.AutoFlush = true;
                raw = Marshal.AllocHGlobal(128);
                registered = RegisterRawInputDevices(
                    new[] { new Device { page = 1, usage = 2, flags = 256, hwnd = hwnd } }, 1,
                    (uint)Marshal.SizeOf(typeof(Device)));
                if (!registered)
                    throw new IOException("Raw Input registration failed");
            }
            mh = SetWindowsHookEx(14, mouseHook, GetModuleHandle(null), 0);
            kh = SetWindowsHookEx(13, keyHook, GetModuleHandle(null), 0);
            if (mh == IntPtr.Zero || kh == IntPtr.Zero)
                throw new IOException("Input hook failed");
            timeBeginPeriod(1);
            timer.Start();
            Application.Run();
        }
        catch (Exception e)
        {
            Problem = e.Message;
        }
        finally
        {
            timer.Stop();
            timeEndPeriod(1);
            Release(true);
            if (mh != IntPtr.Zero)
                UnhookWindowsHookEx(mh);
            if (kh != IntPtr.Zero)
                UnhookWindowsHookEx(kh);
            if (registered)
                RegisterRawInputDevices(new[] { new Device { page = 1, usage = 2, flags = 1 } }, 1,
                                        (uint)Marshal.SizeOf(typeof(Device)));
            if (raw != IntPtr.Zero)
                Marshal.FreeHGlobal(raw);
            if (guard != null)
                guard.Dispose();
            if (guardProcess != null)
                guardProcess.Dispose();
            timer.Dispose();
            link.Stop();
            Dispose();
        }
    }
    internal static void Guard(int pid)
    {
        // Only release our one-pixel confinement. Never lift another app's full-screen clip.
        using (var owner = Process.GetProcessById(pid))
        {
            string line;
            Rect expected = new Rect();
            bool armed = false;
            while ((line = Console.ReadLine()) != null)
            {
                if (line == "free")
                {
                    armed = false;
                    continue;
                }
                var parts = line.Split(',');
                expected.left = int.Parse(parts[0]);
                expected.top = int.Parse(parts[1]);
                armed = true;
            }
            Rect r;
            if (armed && owner.WaitForExit(1500) && GetClipCursor(out r) &&
                OwnClip(r, expected.left, expected.top))
                Unclip(IntPtr.Zero);
        }
    }
    static bool OwnClip(Rect r, int x, int y)
    {
        return r.left == x && r.top == y && r.right == x + 1 && r.bottom == y + 1;
    }
    internal static bool MatchesClip(Rectangle r, Point p)
    {
        return OwnClip(new Rect { left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom }, p.X, p.Y);
    }
    static bool Down(int vk)
    {
        return GetAsyncKeyState(vk) < 0;
    }
    static bool Held()
    {
        for (int k = 1; k < 255; k++)
            if (Down(k))
                return true;
        return false;
    }
    bool Active
    {
        get {
            return capturing && link.Healthy && !StopRequested;
        }
    }
    void Abort(string reason)
    {
        Problem = reason;
        StopRequested = true;
        Release(true);
    }
    void TickInput()
    {
        if (StopRequested || link.Stopping)
        {
            Release(true);
            Application.ExitThread();
            return;
        }
        if (Worker.Now >= desktopDue)
        {
            desktopDue = Worker.Now + 150;
            var desktop = OpenInputDesktop(0, false, 1);
            if (desktop == IntPtr.Zero)
            {
                Abort("Secure desktop. Re-arm when ready.");
                return;
            }
            CloseDesktop(desktop);
            if (clipped && guardProcess.HasExited)
            {
                Abort("Cursor guard exited");
                return;
            }
        }
        if (link.Online && !link.Healthy)
            link.Fault();
        if (!link.Healthy)
        {
            Release(true);
            router.Ready(false, Worker.Now);
            return;
        }
        router.Resize(link.Display);
        router.Ready(true, Worker.Now);
        if (cfg.PreviewMode && capturing)
        {
            Point p, unused;
            if (!GetCursorPos(out p) || !OnPicture(p, out unused))
                Release(false);
        }
        if (clipped)
        {
            Rect r;
            if (!GetClipCursor(out r) || !OwnClip(r, anchor.X, anchor.Y))
                Release(false);
        }
    }
    bool OnPicture(Point p, out Point mapped, bool allowIdle = false)
    {
        var v = Video;
        var display = link.Display;
        mapped = Point.Empty;
        return v != null && (allowIdle || v.Fresh) &&
               Math.Abs(v.Width / (double)v.Height - display.Width / (double)display.Height) < .06 &&
               v.Hit(p, out mapped);
    }
    void PreviewAt(Point p, bool move)
    {
        Point q;
        if (!OnPicture(p, out q))
        {
            if (capturing)
                Release(false);
            // Static AirPlay pictures can stop generating frames. Only a pointer
            // move is allowed to wake one. Wait for new frames before capturing.
            if (move && Worker.Now - lastWake > 80 && OnPicture(p, out q, true) && !Held())
            {
                lastWake = Worker.Now;
                link.Offer(new Input(Kind.Motion, q.X, q.Y));
            }
            return;
        }
        if (!capturing)
        {
            if (!move || Held())
                return;
            Remote = capturing = true;
        }
        if (move || q != normalized)
        {
            normalized = q;
            Post(Kind.Motion, 0, 0);
        }
    }
    Point anchor;
    void Constrain(Point p)
    {
        var desktop = SystemInformation.VirtualScreen;
        Rect old;
        if (!GetClipCursor(out old) || old.left != desktop.Left || old.top != desktop.Top ||
            old.right != desktop.Right || old.bottom != desktop.Bottom)
        {
            router.Released(Worker.Now, false);
            return;
        }
        anchor = router.ReturnPoint;
        Location = new Point(anchor.X - 6, anchor.Y - 6);
        Show();
        var r = new Rect { left = anchor.X, top = anchor.Y, right = anchor.X + 1, bottom = anchor.Y + 1 };
        guard.WriteLine(anchor.X + "," + anchor.Y);
        if (!ClipCursor(ref r))
        {
            Hide();
            router.Released(Worker.Now, false);
            return;
        }
        clipped = true;
        SetCursorPos(anchor.X, anchor.Y);
        SetCursor(IntPtr.Zero);
        router.Acquired();
        Remote = capturing = true;
        normalized = new Point(router.U, router.V);
        Post(Kind.Motion, 0, 0);
    }
    void Release(bool fault)
    {
        if (!capturing && !clipped)
            return;
        capturing = Remote = false;
        if (link.Online && !link.Offer(new Input(Kind.Release)))
            link.Fault();
        buttons = wheel = hWheel = 0;
        for (int i = 0; i < pressed.Length; i++)
        {
            if (pressed[i])
                eatUp[i] = true;
            pressed[i] = false;
        }
        if (clipped)
        {
            clipped = false;
            Unclip(IntPtr.Zero);
            Hide();
            SetCursor(Cursors.Default.Handle);
            SetCursorPos(router.ReturnPoint.X, router.ReturnPoint.Y);
            try
            {
                guard.WriteLine("free");
            }
            catch (IOException)
            {
            }
        }
        router.Released(Worker.Now, fault);
    }
    void Post(Kind kind, int a, int b)
    {
        if (!link.Offer(new Input(kind, normalized.X, normalized.Y, a, b)))
            Abort("Input backlog or connection lost");
    }
    void Raw(IntPtr handle)
    {
        uint size = 128;
        if (GetRawInputData(handle, 0x10000003, raw, ref size, 24) != 48 || Marshal.ReadInt32(raw) != 0 ||
            (Marshal.ReadInt16(raw, 24) & 1) != 0)
            return;
        int dx = Marshal.ReadInt32(raw, 36), dy = Marshal.ReadInt32(raw, 40);
        if (dx == 0 && dy == 0)
            return;
        if (capturing)
        {
            if (router.Move(dx, dy))
            {
                Release(false);
                return;
            }
            normalized = new Point(router.U, router.V);
            Post(Kind.Motion, 0, 0);
        }
        else
        {
            Point p;
            if (GetCursorPos(out p) && router.Enter(p, dx, dy, router.Layout.CanCross(p) && Held(), Worker.Now))
                Constrain(p);
        }
    }
    protected override void WndProc(ref Message m)
    {
        try
        {
            if (m.Msg == 0x20 && clipped)
            {
                SetCursor(IntPtr.Zero);
                m.Result = (IntPtr)1;
                return;
            }
            if (m.Msg == 0xff && registered && link.Healthy && !StopRequested)
                Raw(m.LParam);
            if ((m.Msg == 0x218 && m.WParam.ToInt32() == 4) || m.Msg == 0x7e)
                Abort("Display or power changed. Re-arm input.");
        }
        catch (Exception e)
        {
            Abort(e.Message);
        }
        base.WndProc(ref m);
    }
    IntPtr Mouse(int code, IntPtr w, IntPtr l)
    {
        try
        {
            if (code >= 0 && link.Healthy && !StopRequested && (Marshal.ReadInt32(l, 12) & 1) == 0)
            {
                int msg = w.ToInt32();
                if (cfg.PreviewMode)
                    PreviewAt(new Point(Marshal.ReadInt32(l), Marshal.ReadInt32(l, 4)), msg == 512);
                if (Active && msg != 512)
                {
                    int bit = msg == 513 || msg == 514   ? 1
                              : msg == 516 || msg == 517 ? 2
                              : msg == 519 || msg == 520 ? 4
                                                         : 0;
                    if (bit != 0)
                    {
                        buttons = msg == 513 || msg == 516 || msg == 519 ? buttons | bit : buttons & ~bit;
                        Post(Kind.Button, buttons, 0);
                    }
                    else if (msg == 522 || msg == 526)
                    {
                        int delta = Marshal.ReadInt16(l, 10) * (cfg.Invert ? -1 : 1) * cfg.WheelStep;
                        if (msg == 522)
                            wheel += delta;
                        else
                            hWheel += delta;
                        int x = Math.Max(-127, Math.Min(127, hWheel / 120)),
                            y = Math.Max(-127, Math.Min(127, wheel / 120));
                        hWheel -= x * 120;
                        wheel -= y * 120;
                        if (x != 0 || y != 0)
                            Post(Kind.Wheel, x, y);
                    }
                    return (IntPtr)1;
                }
            }
        }
        catch (Exception e)
        {
            Abort(e.Message);
        }
        return CallNextHookEx(mh, code, w, l);
    }
    bool Modifier(int a, int b)
    {
        return pressed[a] || pressed[b];
    }
    IntPtr Key(int code, IntPtr w, IntPtr l)
    {
        try
        {
            if (code >= 0 && (Marshal.ReadInt32(l, 8) & 16) == 0)
            {
                int vk = Marshal.ReadInt32(l) & 255;
                bool down = (Marshal.ReadInt32(l, 8) & 128) == 0;
                if (eatUp[vk])
                {
                    if (!down)
                        eatUp[vk] = false;
                    return (IntPtr)1;
                }
                if (Active && cfg.PreviewMode)
                {
                    Point p, q;
                    if (!GetCursorPos(out p) || !OnPicture(p, out q))
                        Release(false);
                }
                if (Active)
                {
                    // The hook owns the keyboard over a live picture. Keep the
                    // preview shortcuts local and swallow repeats through key-up.
                    var preview = Video;
                    bool alt = Modifier(164, 165);
                    if (down && cfg.PreviewMode && preview != null &&
                        !Modifier(162, 163) && !Modifier(160, 161) &&
                        ((vk == 13 && alt) || (vk == 27 && !alt)) && preview.Shortcut(vk == 27))
                    {
                        eatUp[vk] = true;
                        Release(false);
                        return (IntPtr)1;
                    }
                    pressed[vk] = down;
                    if (vk == cfg.Escape && down && Modifier(162, 163) && Modifier(164, 165) &&
                        Modifier(160, 161))
                    {
                        Abort("Emergency release. Input stopped.");
                        return (IntPtr)1;
                    }
                    byte usage = HidMap.ToUsage(vk, cfg.Command);
                    if (vk == 13 && (Marshal.ReadInt32(l, 8) & 1) != 0)
                        usage = 88;
                    if (usage != 0)
                        Post(Kind.Key, usage, down ? 1 : 0);
                    return (IntPtr)1;
                }
            }
        }
        catch (Exception e)
        {
            Abort(e.Message);
        }
        return CallNextHookEx(kh, code, w, l);
    }
}
