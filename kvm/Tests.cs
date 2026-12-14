using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Linq;

static class Tests
{
    static int passed;
    static void Require(bool ok, string test)
    {
        if (!ok)
            throw new Exception("FAIL " + test);
        Console.WriteLine("PASS " + test);
        passed++;
    }
    internal static void Run()
    {
        var settings = new Options();
        Require(settings.StartOnMirror && ScreenSession.HasSavedTarget("{\"Device\":\"0123456789abcdef\"}"),
                "saved devices default to starting on connection");
        Require(!ScreenSession.HasSavedTarget("{\"Device\":\"0123456789abcdef\",\"StartOnMirror\":false}") &&
                !ScreenSession.HasSavedTarget("{\"Device\":\"\"}") &&
                !ScreenSession.HasSavedTarget("{\"Device\":\"0123456789abcdefg\"}"),
                "manual start and unassigned tabs stay idle");
        Require(settings.PasteMedia && !settings.PasteDocuments, "document paste requires opt-in");
        var drop = new DropJob(new[] { @"C:\sample.docx" }, "", false, true);
        var data = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(drop.Packet.Substring(5)));
        var payload = new System.Web.Script.Serialization.JavaScriptSerializer()
            .Deserialize<Dictionary<string, object>>(data);
        Require((bool)payload["pasteDocuments"] && !(bool)payload["paste"],
                "document and media paste settings travel independently");
        Require((int)Backend.LAN == 1 && (int)Backend.USB == 0 && (int)Backend.Serial == 2 &&
                    (int)Backend.Mock == 3,
                "existing input preferences keep their meaning");
        Require(new Options().Input == Backend.Auto && Options.Apple(Backend.Auto) &&
                    Options.RouteFlag(Backend.Auto) == "--auto" && Options.RouteFlag(Backend.USB) == "" &&
                    Options.RouteFlag(Backend.LAN) == "--lan",
                "USB-first auto and explicit route flags");
        var unique = "Test." + Guid.NewGuid().ToString("N");
        using (Tray.Reserve(unique, "Reserved"))
        {
            bool rejected = false;
            try
            {
                using (Tray.Reserve(unique, "Reserved")) {}
            }
            catch (System.IO.IOException)
            {
                rejected = true;
            }
            Require(rejected, "prevent a second window from claiming an active device or clipboard");
        }
        using (Tray.Reserve(unique, "Reserved")) Require(true, "released device can move to another window");
        string report =
            Tray.DiagnosticSummary("Developer Mode True\nSurface 0x100000001\nUnlocked 2360 1640 90\n");
        Require(report.Contains("Display ready") && !report.Contains("0x100"),
                "summarize Apple diagnostics without raw HID identifiers");
        var o = new Options { Offset = 50, Span = 75, Resistance = 5, Speed = 1 };
        var r = new Rectangle(-1920, -240, 1920, 1080);
        foreach (Side side in Enum.GetValues(typeof(Side)))
        {
            o.Edge = side;
            var layout = new Layout(o, r, new[] { r });
            var p = layout.Boundary(.25, 0);
            int x = layout.Out(1, 0), y = layout.Out(0, 1);
            var router = new Router(o, layout);
            router.Ready(true, 0);
            Require(!router.Enter(p, 6 * x, 6 * y, true, 500),
                    side + " modifier or button held blocks transfer");
            Require(!router.Enter(p, x, y, false, 510) && router.State == Ownership.EdgePending &&
                        router.Enter(p, 5 * x, 5 * y, false, 520),
                    side + " continued outward push");
            router.Acquired();
            Require(!router.Move(-x, -y) && router.Move(-6 * x, -6 * y) &&
                        Math.Abs(layout.Along(router.ReturnPoint) - .25) < .003,
                    side + " reverse coordinate and hysteresis");
            router.Released(530, false);
            Require(!router.Enter(p, 9 * x, 9 * y, false, 540), side + " cooldown");
            Require(!layout.CanCross(layout.Boundary(-.1, 0)) && !layout.CanCross(layout.Boundary(.9, 0)),
                    side + " overlap only");
            var other = new Rectangle(p.X + x, p.Y + y, 1, 1);
            Require(!new Layout(o, r, new[] { r, other }).CanCross(p), side + (" adjacent Windows screen " +
                                                                               "wins"));
        }
        o.Edge = Side.Right;
        o.Speed = .5;
        o.Resistance = 0;
        var edge = new Layout(o, r, new[] { r });
        var test = new Router(o, edge);
        Require(!test.Enter(edge.Boundary(.2, 0), 12, 0, false, 1234), "offline ignores edge");
        test.Ready(true, 0);
        Require(test.Enter(edge.Boundary(.2, 0), 1, 0, false, 500), "zero resistance");
        test.Acquired();
        int initial = test.U;
        for (int i = 0; i < 10000; i++)
        {
            test.Move(1, 0);
            test.Move(-1, 0);
        }
        Require(initial == test.U, "fractional calibration preserves net displacement");
        test.Move(60, 100);
        int u = test.U, v = test.V;
        test.Resize(new Size(1640, 2360));
        Require(test.State == Ownership.Remote && test.U == u && test.V == v,
                "physical pointer stays normalized and remote on rotation");
        using (var apple = new CoreDevice())
        {
            apple.ReadDisplay("DISPLAY\t2360\t1640\t");
            Require(apple.Width == 2360 && apple.Height == 1640, "landscape heartbeat without clipboard");
            apple.ReadDisplay("DISPLAY\t1640\t2360\tdrop finished\tT0s=");
            Require(apple.Width == 1640 && apple.Height == 2360 && apple.DropResult == "OK",
                    "portrait rotation preserves clipboard acknowledgement");
        }
        test.Ready(false, 1000);
        Require(test.State == Ownership.Disconnected, "unplug");
        var left = Preview.Fit(new Rectangle(-2500, -600, 2000, 1200), 1640, 2360);
        var right = Preview.Fit(new Rectangle(1924, 194, 1912, 918), 1554, 1080);
        Require(left.Left < 0 && left.Width < left.Height && right == new Rectangle(2219, 194, 1321, 918),
                "mixed-DPI physical desktop portrait and landscape");
        foreach (var b in new[] { left, right })
            Require(Preview.Map(b, b.Location) == Point.Empty &&
                        Preview.Map(b, new Point(b.Right - 1, b.Bottom - 1)) == new Point(65535, 65535) &&
                        !b.Contains(b.Left - 1, b.Top),
                    "picture corners and black bars");
        var queue = new BufferQueue();
        for (int i = 1; i < 5000; i++)
            queue.Put(new Input(Kind.Motion, i, 1));
        queue.Put(new Input(Kind.Button, 4999, 1, 1));
        queue.Put(new Input(Kind.Motion, 5000, 1));
        Input e;
        Require(queue.Take(out e) && e.X == 4999 && queue.Take(out e) && e.Kind == Kind.Button &&
                    queue.Take(out e) && e.X == 5000,
                "ordered coalescing preserves drag boundary");
        for (int i = 0; i < 256; i++)
            queue.Put(new Input(Kind.Key));
        Require(!queue.Put(new Input(Kind.Button)) && queue.Take(out e) && e.Kind == Kind.Release &&
                    !queue.Take(out e),
                "overflow forces neutral");
        var reports = new Reports();
        var log = new List<byte[]>();
        Action<byte[]> emit = b => log.Add((byte[])b.Clone());
        reports.Apply(new Input(Kind.Key, 0, 0, HidMap.ToUsage(162, true), 1), emit);
        reports.Apply(new Input(Kind.Key, 0, 0, 225, 1), emit);
        reports.Apply(new Input(Kind.Key, 0, 0, 4, 1), emit);
        reports.Apply(new Input(Kind.Button, 65535, 512, 1), emit);
        reports.Apply(new Input(Kind.Motion, 9, 10), emit);
        reports.Apply(new Input(Kind.Wheel, 9, 10, 3, -5), emit);
        reports.Apply(new Input(Kind.Release), emit);
        Require(log[2][1] == 10 && log[2][3] == 4 && log[3][2] == 255 && log[4][1] == 1 && log[5][6] == 3 &&
                    log[5][7] == 251 && log[6].Skip(1).All(b => b == 0) && log[7][1] == 0,
                "key chord, two-axis wheel, drag, release");
        Require(CaptureInput.MatchesClip(new Rectangle(1, 4, 1, 1), new Point(1, 4)) &&
                    !CaptureInput.MatchesClip(r, new Point(1, 4)),
                "crash cleanup targets only owned confinement");
        foreach (int hz in new[] { 250, 500 })
        using (var pacer = new MotionPacer(hz))
        {
            var intervals = new List<double>();
            pacer.Wait();
            for (int sample = 0; sample < 64; sample++)
            {
                long before = System.Diagnostics.Stopwatch.GetTimestamp();
                pacer.Wait();
                intervals.Add((System.Diagnostics.Stopwatch.GetTimestamp() - before) * 1000.0 /
                              System.Diagnostics.Stopwatch.Frequency);
            }
            double average = intervals.Average();
            intervals.Sort();
            Console.WriteLine("{0} Hz local motion interval, mean {1:F2} ms, median {2:F2} ms, p95 {3:F2} ms",
                              hz, average, intervals[32], intervals[60]);
            Require(average >= 900.0 / hz, "motion pacing respects configured rate");
        }
        int attempts = 0;
        Mock mock = null;
        var worker = new Worker(o, delegate {
            Interlocked.Increment(ref attempts);
            mock = new Mock();
            return mock;
        });
        worker.Start();
        Require(SpinWait.SpinUntil(() => worker.Healthy, 1500), "ready mock transport");
        worker.Offer(new Input(Kind.Key, 0, 0, 225, 1));
        Require(SpinWait.SpinUntil(() => !mock.Neutral, 500), "mock key down");
        mock.Dispose();
        Require(SpinWait.SpinUntil(() => !worker.Online, 1000) &&
                    SpinWait.SpinUntil(() => worker.Healthy && attempts == 2, 5000),
                "transport error and automatic reconnect");
        Interlocked.Exchange(ref worker.Progress, Worker.Now - 2500);
        Require(!worker.Healthy, "watchdog rejects stale worker");
        worker.Stop();
        Require(worker.Join(1000) && mock.Neutral, "worker shutdown releases inputs");
        Console.WriteLine(passed + " simulated checks passed");
    }
}
