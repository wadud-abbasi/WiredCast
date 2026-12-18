using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

internal sealed class RetryWindow
{
    static readonly int[] DelaySeconds = { 3, 10, 30 };
    int attempts;
    double next;
    public int Attempts
    {
        get {
            return attempts;
        }
    }
    internal static double Now
    {
        get {
            return (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
        }
    }
    public void Reset()
    {
        attempts = 0;
        next = 0;
    }
    public bool Due(double now, bool automatic)
    {
        return attempts == 0 || (automatic && attempts <= DelaySeconds.Length && now >= next);
    }
    public void Started(double now)
    {
        attempts++;
        if (attempts <= DelaySeconds.Length)
            next = now + DelaySeconds[attempts - 1];
    }
}

// Observe only completed inventories outside USB mode changes. The transient
// disappearance of the USB adapter during setup is not a new dock event.
internal sealed class SharingRecovery
{
    string route;
    bool wasReady;
    double retryAt;
    int failures;

    internal void Failed(double now)
    {
        failures++;
        retryAt = now + (failures == 1 ? 5 : failures == 2 ? 20 : 60);
    }

    internal bool Observe(string current, bool ready, double now, bool retryService)
    {
        bool changed = route != current;
        if (changed || ready || wasReady)
        {
            failures = 0;
            retryAt = 0;
        }
        route = current;
        bool retry = retryService && failures > 0 && failures <= 3 && now >= retryAt;
        bool request = current.Length > 0 && !ready && (changed || wasReady || retry);
        wasReady = ready;
        return request;
    }
}

internal static class ConnectionLog
{
    internal static void Write(string message)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                      "WiredCast", "Logs");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "connections" + ScreenSession.Suffix + ".log");
            if (File.Exists(path) && new FileInfo(path).Length > 1048576)
            {
                File.Copy(path, path + ".1", true);
                File.WriteAllText(path, "");
            }
            File.AppendAllText(path, DateTimeOffset.Now.ToString("o") + " " + message + Environment.NewLine);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed class Discovery : IDisposable
{
    volatile string result = "Checking Bonjour";
    int checking, attempts;
    double next;
    volatile bool missing, closed;
    readonly object gate = new object();
    Bonjour.Registration air, raop;
    internal bool Missing
    {
        get {
            return missing;
        }
    }
    internal string Status
    {
        get {
            return result;
        }
    }
    internal void Poll(string name, uint index, double now, bool recover)
    {
        if (index == 0)
        {
            result = "Bonjour: no active interface";
            return;
        }
        if (now < next || System.Threading.Interlocked.CompareExchange(ref checking, 1, 0) != 0)
            return;
        next = now + 30;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate {
            try
            {
                Check(name, index, recover);
            }
            catch (Exception ex)
            {
                result = "Bonjour unavailable (" + ex.GetType().Name + ")";
                missing = false;
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref checking, 0);
            }
        });
    }
    void Check(string name, uint index, bool recover)
    {
        string id = Environment.GetEnvironmentVariable("WIREDCAST_DEVICE_ID"), status;
        var local = Bonjour.Lookup(index, name, "_airplay._tcp", out status);
        if (closed)
            return;
        if (local != null)
        {
            missing = false;
            result = Bonjour.Matches(local.Data, id) ? "Bonjour: receiver resolved on active interface"
                                                     : "Bonjour: receiver name in use";
            return;
        }
        missing = true;
        result = status;
        if (!recover || attempts >= 3 || status != "Bonjour advertisement missing")
            return;
        attempts++;
        var source = Bonjour.Lookup(0, name, "_airplay._tcp", out status);
        if (closed || source == null || !Bonjour.Matches(source.Data, id))
            return;
        string audioName = id.Replace(":", "").ToUpperInvariant() + "@" + name;
        var audio = Bonjour.Lookup(0, audioName, "_raop._tcp", out status);
        if (closed || audio == null || audio.Host != source.Host || audio.Port != source.Port)
            return;
        // Publish the exact TXT data of the local, live runtime. The OS picks the target
        // hostname on the requested interface. Existing service names cannot be renamed.
        var localAudio = Bonjour.Lookup(index, audioName, "_raop._tcp", out status);
        if (closed ||
            (localAudio != null && (localAudio.Host != source.Host || localAudio.Port != source.Port)))
            return;
        lock (gate)
        {
            if (closed)
                return;
            if (air != null)
            {
                air.Dispose();
                air = null;
            }
            if (raop != null)
            {
                raop.Dispose();
                raop = null;
            }
            if (localAudio == null)
            {
                raop = Bonjour.Registration.Create(index, audioName, "_raop._tcp", audio);
                if (raop == null)
                {
                    result = "Bonjour: audio registration unavailable";
                    return;
                }
            }
            air = Bonjour.Registration.Create(index, name, "_airplay._tcp", source);
            if (air == null)
            {
                if (raop != null)
                {
                    raop.Dispose();
                    raop = null;
                }
                result = "Bonjour: video registration unavailable";
                return;
            }
            result = "Bonjour: registered on active interface";
            missing = false;
        }
    }
    public void Dispose()
    {
        closed = true;
        lock (gate)
        {
            if (air != null)
            {
                air.Dispose();
                air = null;
            }
            if (raop != null)
            {
                raop.Dispose();
                raop = null;
            }
        }
    }
}

// Give children the lifetime of this launcher, including on an unhandled exit.
internal static class ReceiverJob
{
    [StructLayout(LayoutKind.Sequential)]
    struct Limits
    {
        public long processTime, jobTime;
        public uint flags;
        public UIntPtr min, max;
        public uint active;
        public UIntPtr affinity;
        public uint priority, scheduling;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Extended
    {
        public Limits basic;
        public ulong read, write, other, readBytes, writeBytes, otherBytes;
        public UIntPtr processMemory, jobMemory, peakProcess, peakJob;
    }
    [DllImport("kernel32.dll")]
    static extern IntPtr CreateJobObject(IntPtr security, string name);
    [DllImport("kernel32.dll")]
    static extern bool SetInformationJobObject(IntPtr job, int type, ref Extended info, int size);
    [DllImport("kernel32.dll")]
    static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);
    static IntPtr job;

    // Run only after all capture workers have stopped. The replacement must
    // outlive this launcher's kill-on-close job, unlike its receiver children.
    internal static void Restart(string executable, bool hidden)
    {
        var limits = new Extended();
        limits.basic.flags = 0x2000 | 0x1000; // KILL_ON_JOB_CLOSE | SILENT_BREAKAWAY_OK
        if (job != IntPtr.Zero && !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(Extended))))
            throw new System.ComponentModel.Win32Exception();
        string args = "--restart-from " + Process.GetCurrentProcess().Id + (hidden ? " --background" : "");
        using (Process.Start(new ProcessStartInfo(executable, args) {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable)
        })) {}
    }

    internal static void WaitForPrevious(string[] args)
    {
        int index = Array.IndexOf(args, "--restart-from"), id;
        if (index < 0 || index + 1 >= args.Length || !int.TryParse(args[index + 1], out id))
            return;
        try
        {
            using (var previous = Process.GetProcessById(id))
                if (previous.ProcessName == "WiredCast")
                    previous.WaitForExit(12000);
        }
        catch (ArgumentException) {}
        catch (InvalidOperationException) {}
    }

    public static void Attach()
    {
        job = CreateJobObject(IntPtr.Zero, null);
        var limits = new Extended();
        limits.basic.flags = 0x2000;
        if (job != IntPtr.Zero &&
            SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(Extended))) &&
            AssignProcessToJobObject(job, Process.GetCurrentProcess().Handle))
            return; // OS closes the handle on exit.
        if (job != IntPtr.Zero)
            CloseHandle(job);
        job = IntPtr.Zero;
        ConnectionLog.Write("Windows could not attach receiver lifetime protection.");
    }
}
