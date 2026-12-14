using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

enum Side
{
    Right,
    Left,
    Above,
    Below
}
enum Ownership
{
    Disconnected,
    Local,
    EdgePending,
    ToIPad,
    Remote,
    ToWindows,
    Recovery
}
// Preserve numeric values in existing options.json files.
enum Backend
{
    USB,
    LAN,
    Serial,
    Mock,
    Auto
}

sealed class Options
{
    public Backend Input = Backend.Auto;
    public string DropBundle = "", DropApp = "";
    public bool PasteMedia = true;
    public bool PasteDocuments;
    internal static bool Apple(Backend input)
    {
        return input == Backend.USB || input == Backend.LAN || input == Backend.Auto;
    }
    internal static string RouteFlag(Backend input)
    {
        return input == Backend.Auto ? "--auto" : input == Backend.LAN ? "--lan" : "";
    }
    public string Display = "", Device = "", Port = "COM3", ClipboardDevice = "";
    public Side Edge = Side.Left;
    public int Offset = 10, Span = 80, Resistance = 12, Rate = 250, Escape = 27, Width = 2360, Height = 1640,
               WheelStep = 12;
    public double Speed = 1.4;
    public bool PreviewMode = true, Invert, Command = true, Reconnect = true, StartOnMirror = true;
    public Options Copy()
    {
        return (Options)MemberwiseClone();
    }
    static string FileName
    {
        get {
            return Path.Combine(Program.Root, "options" + ScreenSession.Suffix + ".json");
        }
    }
    public void Save()
    {
        Directory.CreateDirectory(Program.Root);
        File.WriteAllText(FileName, new JavaScriptSerializer().Serialize(this));
    }
    public static Options Load()
    {
        try
        {
            var o = new JavaScriptSerializer().Deserialize<Options>(File.ReadAllText(FileName));
            if (o.Speed >= 0.1 && o.Speed <= 8 && o.Resistance >= 0 && o.Resistance <= 500 && o.Span >= 10 &&
                o.Span <= 200 && o.Offset >= -199 && o.Offset <= 99 && o.Span + o.Offset > 0 &&
                new[] { 125, 250, 500 }.Contains(o.Rate) && new[] { 27, 123 }.Contains(o.Escape) &&
                Enum.IsDefined(typeof(Side), o.Edge) && Enum.IsDefined(typeof(Backend), o.Input) &&
                o.Width >= 100 && o.Width <= 10000 && o.Height >= 100 && o.Height <= 10000 &&
                o.WheelStep >= 1 && o.WheelStep <= 40)
                return o;
        }
        catch (Exception)
        {
        }
        return new Options { Input = ScreenSession.Extra ? Backend.LAN : Backend.Auto };
    }
}

// All Windows coordinates are physical desktop pixels. The iPad edge is a fraction
// of one monitor, including any portion that overhangs it.
sealed class Layout
{
    internal readonly Rectangle Monitor;
    internal readonly Rectangle[] Others;
    internal readonly Side Edge;
    internal readonly double Start, Length;
    internal bool Vertical
    {
        get {
            return Edge == Side.Left || Edge == Side.Right;
        }
    }
    internal Layout(Options o, Rectangle monitor, Rectangle[] all)
    {
        Monitor = monitor;
        Edge = o.Edge;
        Others = all.Where(r => r != monitor).ToArray();
        double extent = Vertical ? monitor.Height : monitor.Width;
        Start = (Vertical ? monitor.Top : monitor.Left) + extent * o.Offset / 100;
        Length = extent * o.Span / 100;
    }
    internal double Along(Point p)
    {
        return ((Vertical ? p.Y : p.X) - Start) / Length;
    }
    internal int Out(int dx, int dy)
    {
        return Edge == Side.Right ? dx : Edge == Side.Left ? -dx : Edge == Side.Above ? -dy : dy;
    }
    internal Point Boundary(double fraction, int inset)
    {
        int n = (int)Math.Floor(Start + Length * fraction);
        switch (Edge)
        {
        case Side.Left:
            return new Point(Monitor.Left + inset, n);
        case Side.Right:
            return new Point(Monitor.Right - 1 - inset, n);
        case Side.Above:
            return new Point(n, Monitor.Top + inset);
        default:
            return new Point(n, Monitor.Bottom - 1 - inset);
        }
    }
    internal bool CanCross(Point p)
    {
        if (!Monitor.Contains(p) || Along(p) < 0 || Along(p) >= 1)
            return false;
        var outside = p;
        outside.Offset(Out(1, 0), Out(0, 1));
        return !Monitor.Contains(outside) && !Others.Any(r => r.Contains(outside));
    }
    internal Rectangle Tablet(int width, int height)
    {
        var p = Boundary(0, -1);
        int w = Vertical ? (int)(Length * width / height) : (int)Length;
        int h = Vertical ? (int)Length : (int)(Length * height / width);
        return new Rectangle(p.X - (Edge == Side.Left ? w - 1 : 0), p.Y - (Edge == Side.Above ? h - 1 : 0), w,
                             h);
    }
}

sealed class Router
{
    readonly Options cfg;
    internal readonly Layout Layout;
    internal Ownership State = Ownership.Disconnected;
    internal double X, Y;
    internal Point ReturnPoint;
    internal int Width, Height;
    double push, reverse;
    long last, cooldown;
    internal Router(Options o, Layout layout)
    {
        cfg = o;
        Layout = layout;
        Width = o.Width;
        Height = o.Height;
    }
    internal void Resize(Size size)
    {
        if (size.Width < 2 || size.Height < 2 || (Width == size.Width && Height == size.Height))
            return;
        X *= (size.Width - 1.0) / (Width - 1);
        Y *= (size.Height - 1.0) / (Height - 1);
        Width = size.Width;
        Height = size.Height;
        push = reverse = 0;
    }
    internal void Ready(bool ready, long now)
    {
        if (!ready)
        {
            State = Ownership.Disconnected;
            push = 0;
            return;
        }
        if (State == Ownership.Disconnected)
        {
            State = Ownership.Local;
            cooldown = now + 350;
        }
    }
    internal bool Enter(Point p, int dx, int dy, bool held, long now)
    {
        int outwards = Layout.Out(dx, dy);
        if (State != Ownership.Local && State != Ownership.EdgePending)
            return false;
        if (held || now < cooldown || !Layout.CanCross(p) || outwards < 0)
        {
            State = Ownership.Local;
            push = 0;
            return false;
        }
        if (now - last > 160)
            push = 0;
        if (outwards == 0)
            return false;
        last = now;
        State = Ownership.EdgePending;
        push += outwards;
        if (push < cfg.Resistance)
            return false;
        State = Ownership.ToIPad;
        double f = Layout.Along(p);
        X = Layout.Vertical ? (cfg.Edge == Side.Left ? Width - 2 : 1) : f * (Width - 1);
        Y = !Layout.Vertical ? (cfg.Edge == Side.Above ? Height - 2 : 1) : f * (Height - 1);
        ReturnPoint = Layout.Boundary(f, 4);
        push = reverse = 0;
        return true;
    }
    internal void Acquired()
    {
        State = Ownership.Remote;
    }
    internal bool Move(int dx, int dy)
    {
        double nx = X + dx * cfg.Speed, ny = Y + dy * cfg.Speed;
        double beyond = cfg.Edge == Side.Right   ? -nx
                        : cfg.Edge == Side.Left  ? nx - (Width - 1)
                        : cfg.Edge == Side.Below ? -ny
                                                 : ny - (Height - 1);
        X = Math.Min(Width - 1, Math.Max(0, nx));
        Y = Math.Min(Height - 1, Math.Max(0, ny));
        double f = Layout.Vertical ? Y / (Height - 1) : X / (Width - 1);
        var p = Layout.Boundary(Math.Min(.999999, f), 0);
        if (beyond < 0 || !Layout.CanCross(p))
        {
            reverse = 0;
            return false;
        }
        reverse += beyond;
        if (reverse < 4)
            return false;
        ReturnPoint = Layout.Boundary(Math.Min(.999999, f), 4);
        State = Ownership.ToWindows;
        return true;
    }
    internal void Released(long now, bool fault)
    {
        State = fault ? Ownership.Recovery : Ownership.Local;
        cooldown = now + 350;
        push = reverse = 0;
    }
    internal int U
    {
        get {
            return (int)Math.Round(X * 65535 / (Width - 1));
        }
    }
    internal int V
    {
        get {
            return (int)Math.Round(Y * 65535 / (Height - 1));
        }
    }
}

enum Kind
{
    Motion,
    Button,
    Wheel,
    Key,
    Release
}
struct Input
{
    internal Kind Kind;
    internal int X, Y, A, B;
    internal long Time;
    internal Input(Kind kind, int x = 0, int y = 0, int a = 0, int b = 0)
    {
        Kind = kind;
        X = x;
        Y = y;
        A = a;
        B = b;
        Time = Stopwatch.GetTimestamp();
    }
}

// A coalesced motion carries the final normalized position after every raw delta.
// Full-state neutral reports supersede the entire backlog on fault.
sealed class BufferQueue
{
    readonly Input[] entries = new Input[256];
    int read, count;
    internal bool Put(Input e)
    {
        lock (entries)
        {
            int end = (read + count) % entries.Length;
            int prev = (end + entries.Length - 1) % entries.Length;
            if (count > 0 && e.Kind == Kind.Motion && entries[prev].Kind == Kind.Motion)
            {
                entries[prev] = e;
                return true;
            }
            if (count == entries.Length)
            {
                ResetLocked();
                return false;
            }
            entries[end] = e;
            count++;
            return true;
        }
    }
    void ResetLocked()
    {
        Array.Clear(entries, 0, entries.Length);
        read = 0;
        count = 1;
        entries[0] = new Input(Kind.Release);
    }
    internal void Reset()
    {
        lock (entries) ResetLocked();
    }
    internal void Latest(ref Input e)
    {
        lock (entries)
        {
            if (count > 0 && entries[read].Kind == Kind.Motion)
                Take(out e);
        }
    }
    internal bool Take(out Input e)
    {
        lock (entries)
        {
            if (count == 0)
            {
                e = default(Input);
                return false;
            }
            e = entries[read];
            entries[read] = default(Input);
            read = (read + 1) % entries.Length;
            count--;
            return true;
        }
    }
}

sealed class Reports
{
    readonly byte[] keys = new byte[9];
    readonly byte[] pointer = new byte[8];
    internal Reports()
    {
        keys[0] = 1;
        pointer[0] = 2;
    }
    public void Apply(Input e, Action<byte[]> send)
    {
        if (e.Kind == Kind.Release)
        {
            Array.Clear(keys, 1, 8);
            send(keys);
            if (pointer[1] != 0)
            {
                pointer[1] = 0;
                send(pointer);
            }
            return;
        }
        if (e.Kind == Kind.Key)
        {
            int code = e.A;
            bool down = e.B != 0;
            if (code >= 224 && code <= 231)
            {
                int mask = 1 << (code - 224);
                keys[1] = (byte)(down ? keys[1] | mask : keys[1] & ~mask);
            }
            else
            {
                int i = Array.IndexOf(keys, (byte)code, 3);
                if (down && i < 0)
                {
                    i = Array.IndexOf(keys, (byte)0, 3);
                    if (i < 0)
                        throw new InvalidOperationException("Keyboard rollover");
                    keys[i] = (byte)code;
                }
                else if (!down && i >= 0)
                    keys[i] = 0;
                else
                    return; // iPadOS handles held-key repeat
            }
            send(keys);
            return;
        }
        if (e.Kind == Kind.Button)
            pointer[1] = (byte)e.A;
        pointer[2] = (byte)e.X;
        pointer[3] = (byte)(e.X >> 8);
        pointer[4] = (byte)e.Y;
        pointer[5] = (byte)(e.Y >> 8);
        if (e.Kind == Kind.Wheel)
        {
            pointer[6] = (byte)e.A;
            pointer[7] = (byte)e.B;
        }
        send(pointer);
        pointer[6] = pointer[7] = 0;
    }
}
