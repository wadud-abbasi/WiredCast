using System;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Collections.Generic;
using System.Linq;

interface ITransport : IDisposable
{
    void Connect(Options options);
    bool Ready { get; }
    int Width { get; }
    int Height { get; }
    string Capabilities { get; }
    void Send(byte[] report);
    void Check();
}
abstract class AbsoluteLink : ITransport
{
    public bool Ready { get; protected set; }
    public int Width { get; protected set; }
    public int Height { get; protected set; }
    public virtual string Capabilities
    {
        get {
            return "Absolute pointer, buttons, wheel, keyboard. No position readback.";
        }
    }
    public abstract void Connect(Options o);
    public abstract void Send(byte[] data);
    public abstract void Check();
    public abstract void Dispose();
}
sealed class Mock : AbsoluteLink
{
    internal int Count;
    internal bool Neutral = true;
    public override void Connect(Options o)
    {
        Width = o.Width;
        Height = o.Height;
        Ready = true;
    }
    public override void Send(byte[] data)
    {
        Check();
        Count++;
        if (data[0] == 1)
            Neutral = data.Skip(1).All(b => b == 0);
        else if (data[1] != 0)
            Neutral = false;
    }
    public override void Check()
    {
        if (!Ready)
            throw new IOException("Mock disconnected");
    }
    public override void Dispose()
    {
        Ready = false;
    }
}
sealed class CoreDevice : AbsoluteLink
{
    internal string DropResult;
    internal bool Submit(string packet)
    {
        Interlocked.Exchange(ref deadline, Worker.Now + 1600);
        input.WriteLine(packet);
        var answer = output.ReadLine();
        Interlocked.Exchange(ref deadline, 0);
        if (answer == "BUSY")
            return false;
        if (answer != "ACCEPTED")
            throw new IOException("Drop connection lost");
        return true;
    }
    string clipboard = "";
    string route = "";
    public override string Capabilities
    {
        get {
            return route + (clipboard == "" ? base.Capabilities : "HID   ·   Clipboard " + clipboard);
        }
    }
    Process process;
    StreamWriter input;
    StreamReader output;
    long deadline;
    Timer timer;
    void Expire(object unused)
    {
        long until = Interlocked.Read(ref deadline);
        if (until == 0 || Worker.Now <= until)
            return;
        try
        {
            var p = process;
            if (p != null && !p.HasExited)
                p.Kill();
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
    public override void Connect(Options o)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(o.Device ?? "", "^[a-f0-9]{16}$"))
            throw new IOException("Discover and select a trusted device first.");
        var args = new List<string> { "serve", "--device", o.Device };
        var flag = Options.RouteFlag(o.Input);
        if (flag != "")
            args.Add(flag);
        if (o.Input == Backend.Auto && !o.Reconnect)
            args.Add("--no-handoff");
        if (o.ClipboardDevice == o.Device)
            args.Add("--clipboard");
        process = Process.Start(Program.Python(args.ToArray()));
        Interlocked.Exchange(ref deadline, Worker.Now + 38000);
        timer = new Timer(Expire, null, 500, 250);
        process.BeginErrorReadLine();
        input = process.StandardInput;
        output = process.StandardOutput;
        input.NewLine = "\n";
        input.AutoFlush = true;
        string line;
        while ((line = output.ReadLine()) != null)
        {
            if (line.StartsWith("ERROR"))
                throw new IOException(line);
            if (o.Input == Backend.Auto && line.StartsWith("ROUTE "))
                route = line.Substring(6) + "   ·   ";
            if (line.StartsWith("READY "))
            {
                var dim = line.Split(' ');
                Width = int.Parse(dim[1]);
                Height = int.Parse(dim[2]);
                if (Width < 100 || Height < 100)
                    throw new IOException("Invalid display dimensions");
                Interlocked.Exchange(ref deadline, 0);
                Ready = true;
                return;
            }
        }
        throw new IOException("CoreDevice disconnected during setup");
    }
    void Write(string value)
    {
        Interlocked.Exchange(ref deadline, Worker.Now + 1600);
        input.WriteLine(value);
        string answer = output.ReadLine();
        Interlocked.Exchange(ref deadline, 0);
        if (value == "P" && answer != null && answer.StartsWith("DISPLAY\t"))
        {
            ReadDisplay(answer);
            return;
        }
        if (answer != "OK")
        {
            Ready = false;
            throw new IOException(answer ?? "Device disconnected");
        }
    }
    internal void ReadDisplay(string answer)
    {
        var fields = answer.Split('\t');
        int width, height;
        if (fields.Length < 4 || fields.Length > 5 || fields[0] != "DISPLAY" ||
            !int.TryParse(fields[1], out width) || !int.TryParse(fields[2], out height) ||
            width < 100 || height < 100 || width > 16384 || height > 16384)
            throw new IOException("Invalid device display update");
        Width = width;
        Height = height;
        clipboard = fields[3];
        if (fields.Length == 5)
            DropResult = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(fields[4]));
    }
    public override void Check()
    {
        Write("P");
    }
    public override void Send(byte[] data)
    {
        Write(BitConverter.ToString(data).Replace("-", ""));
    }
    public override void Dispose()
    {
        Ready = false;
        if (timer != null)
            timer.Dispose();
        if (process == null)
            return;
        try
        {
            if (input != null)
                input.Close();
        }
        catch (IOException)
        {
        }
        try
        {
            if (!process.WaitForExit(1800))
                process.Kill();
        }
        catch (InvalidOperationException)
        {
        }
        process.Dispose();
        process = null;
    }
}

// Separate USB UART on the PC side, USB HID device port on the device side.
sealed class SerialBridge : AbsoluteLink
{
    SerialPort port;
    public override void Connect(Options o)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(o.Port ?? "", "^COM[1-9][0-9]{0,2}$"))
            throw new IOException("Specify a dedicated bridge COM port");
        port = new SerialPort(o.Port, 115200) { ReadTimeout = 500, WriteTimeout = 250, NewLine = "\n" };
        port.Open();
        port.DiscardInBuffer();
        Check();
        Width = o.Width;
        Height = o.Height;
        Ready = true;
    }
    void Exchange(string packet)
    {
        port.WriteLine(packet);
        if (port.ReadLine().Trim() != "IPADKVM1")
            throw new IOException("Bridge not ready");
    }
    public override void Check()
    {
        Exchange("P");
    }
    public override void Send(byte[] data)
    {
        Exchange(BitConverter.ToString(data).Replace("-", ""));
    }
    public override void Dispose()
    {
        Ready = false;
        if (port != null)
            port.Dispose();
    }
}

sealed class Timing
{
    readonly double[] queue = new double[4096], transport = new double[4096];
    int n;
    internal void Add(long start, long dispatch, long done)
    {
        lock (queue)
        {
            int i = n++ % queue.Length;
            queue[i] = (dispatch - start) * 1000.0 / Stopwatch.Frequency;
            transport[i] = (done - dispatch) * 1000.0 / Stopwatch.Frequency;
        }
    }
    string Format(double[] a)
    {
        var s = a.Take(Math.Min(n, a.Length)).OrderBy(v => v).ToArray();
        return String.Join(
            " / ", new[] { .5, .95, .99 }.Select(q => s[(int)Math.Ceiling(q * s.Length) - 1].ToString("F2")));
    }
    public override string ToString()
    {
        lock (queue) return n == 0
            ? "Move the pointer over the device to measure input timing."
            : String.Format(
                  "Input timing (ms)   Median / 95th / 99th     Queue {0}     Send {1}     {2} events",
                  Format(queue), Format(transport), Math.Min(n, queue.Length));
    }
}

// Pace only consecutive motion. A per-thread high-resolution wait avoids
// rounding short intervals up to a scheduler tick or changing system timers.
sealed class MotionPacer : IDisposable
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern SafeWaitHandle CreateWaitableTimerEx(IntPtr attributes, string name, uint flags, uint access);
    [DllImport("kernel32.dll")]
    static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, IntPtr callback,
                                        IntPtr argument, bool resume);
    [DllImport("kernel32.dll")]
    static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);

    readonly SafeWaitHandle timer = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x100002);
    readonly long interval;
    long next;

    internal MotionPacer(int hz)
    {
        interval = Stopwatch.Frequency / hz;
    }

    internal void Wait()
    {
        long remaining = next - Stopwatch.GetTimestamp();
        if (remaining > 0)
        {
            long due = -Math.Max(1L, remaining * 10000000 / Stopwatch.Frequency);
            if (timer.IsInvalid || !SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false) ||
                WaitForSingleObject(timer, 12) == uint.MaxValue)
                Thread.Sleep((int)Math.Max(1, remaining * 1000 / Stopwatch.Frequency));
        }
        // Keep a steady cadence despite timer overshoot. After a stall or
        // idle period, discard missed slots rather than sending a burst.
        long now = Stopwatch.GetTimestamp();
        next = next == 0 || now - next >= interval ? now + interval : next + interval;
    }

    public void Dispose() { timer.Dispose(); }
}

sealed class Worker
{
    internal static readonly Stopwatch Clock = Stopwatch.StartNew();
    internal static long Now
    {
        get {
            return Clock.ElapsedMilliseconds;
        }
    }
    internal volatile bool Online, Stopping, Failed;
    internal volatile string Status = "Connecting";
    // The capture thread must never see one dimension from the previous orientation.
    long dimensions;
    internal System.Drawing.Size Display
    {
        get
        {
            long value = Interlocked.Read(ref dimensions);
            return new System.Drawing.Size((int)(value >> 32), (int)(value & 0xffffffffL));
        }
    }
    void RefreshDisplay(ITransport link)
    {
        link.Check();
        Interlocked.Exchange(ref dimensions, ((long)link.Width << 32) | (uint)link.Height);
        Status = cfg.Input + "   " + link.Width + " × " + link.Height + "   " + link.Capabilities;
    }
    internal long Progress;
    internal readonly Timing Stats = new Timing();
    readonly BufferQueue queue = new BufferQueue();
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    readonly Options cfg;
    readonly object dropLock = new object();
    DropJob pending;
    internal System.Threading.Tasks.Task<string> Drop(string[] paths)
    {
        lock (dropLock)
        {
            if (!Healthy || !Options.Apple(cfg.Input) || cfg.Device == "" || cfg.ClipboardDevice != cfg.Device)
                return System.Threading.Tasks.Task.FromResult("Enable Universal Clipboard");
            if (pending != null)
                return System.Threading.Tasks.Task.FromResult("Transfer already in progress");
            var job = new DropJob(paths, cfg.DropBundle, cfg.PasteMedia, cfg.PasteDocuments);
            if (job.Packet.Length > 65000)
                return System.Threading.Tasks.Task.FromResult("Paths too long");
            pending = job;
            wake.Set();
            return job.Completion.Task;
        }
    }
    void FinishDrop(string result)
    {
        DropJob job;
        lock (dropLock)
        {
            job = pending;
            pending = null;
        }
        if (job != null)
            job.Completion.TrySetResult(result);
    }
    void CheckDrop(CoreDevice device)
    {
        if (device == null)
            return;
        DropJob job;
        lock (dropLock)
        {
            job = pending;
        }
        if (job == null)
            return;
        if (!job.Submitted)
        {
            job.Submitted = device.Submit(job.Packet);
            if (!job.Submitted)
                FinishDrop("Clipboard busy. Drop again.");
        }
        else if (device.DropResult != null)
        {
            var result = device.DropResult;
            device.DropResult = null;
            FinishDrop(result);
        }
    }
    readonly Func<ITransport> factory;
    Thread thread;
    internal Worker(Options o, Func<ITransport> test = null)
    {
        cfg = o;
        factory = test ?? delegate
        {
            if (o.Input == Backend.Mock)
                return new Mock();
            if (o.Input == Backend.Serial)
                return new SerialBridge();
            return new CoreDevice();
        };
    }
    internal void Start()
    {
        thread = new Thread(Run) { IsBackground = true, Name = "KVM transport" };
        thread.Start();
    }
    internal bool Offer(Input e)
    {
        if (!Online || Failed || Stopping)
            return false;
        if (!queue.Put(e))
        {
            Fault();
            return false;
        }
        wake.Set();
        return true;
    }
    internal void Fault()
    {
        Failed = true;
        Online = false;
        queue.Reset();
        wake.Set();
    }
    internal void Stop()
    {
        Stopping = true;
        Online = false;
        wake.Set();
    }
    internal bool Join(int ms)
    {
        return thread == null || thread.Join(ms);
    }
    internal bool Healthy
    {
        get {
            return Online && !Failed && Now - Interlocked.Read(ref Progress) < 1200;
        }
    }
    void Run()
    {
        do
        {
            Failed = false;
            Status = "Connecting to " + cfg.Input;
            try
            {
                using (var pacer = new MotionPacer(cfg.Rate))
                using (var link = factory())
                {
                    link.Connect(cfg);
                    if (Stopping)
                        break;
                    var reports = new Reports();
                    try
                    {
                        Input e;
                        while (queue.Take(out e))
                        {
                        }
                        RefreshDisplay(link);
                        Interlocked.Exchange(ref Progress, Now);
                        Online = true;
                        long ping = Now;
                        while (!Stopping && !Failed)
                        {
                            CheckDrop(link as CoreDevice);
                            if (Now - ping >= (link is CoreDevice ? 120 : 300))
                            {
                                RefreshDisplay(link);
                                ping = Now;
                            }
                            Interlocked.Exchange(ref Progress, Now);
                            if (!queue.Take(out e))
                            {
                                wake.WaitOne(40);
                                continue;
                            }
                            if (e.Kind == Kind.Motion)
                            {
                                pacer.Wait();
                                queue.Latest(ref e);
                            }
                            if (Stopping || Failed)
                                break;
                            long dispatch = Stopwatch.GetTimestamp();
                            reports.Apply(e, link.Send);
                            Stats.Add(e.Time, dispatch, Stopwatch.GetTimestamp());
                        }
                    }
                    finally
                    {
                        Online = false;
                        FinishDrop("Transfer interrupted. Check device.");
                        try
                        {
                            reports.Apply(new Input(Kind.Release), link.Send);
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Status = e.Message;
                Online = false;
            }
            if (!cfg.Reconnect || Stopping)
                break;
            long retry = Now + 3000;
            while (!Stopping && Now < retry)
                wake.WaitOne(100);
        } while (!Stopping);
        Online = false;
    }
}
