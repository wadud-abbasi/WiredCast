using System;
using Microsoft.Win32;
using System.Windows.Forms;
using System.Drawing;
using System.Reflection;
using System.Linq;

internal static class ReceiverRegression
{
    static void Expect(bool ok, string message)
    {
        if (!ok)
            throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
    static void DockChanges()
    {
        var recovery = new SharingRecovery();
        Expect(!recovery.Observe("", false, 0, true), "wait for gateway");
        Expect(recovery.Observe("dock A", false, 1, true), "first usable dock starts sharing");
        Expect(!recovery.Observe("dock A", true, 2, true), "leave working sharing alone");
        Expect(recovery.Observe("dock B", false, 3, true), "replace active but superseded uplink");
        recovery.Failed(4);
        Expect(!recovery.Observe("dock B", false, 8, true) &&
               recovery.Observe("dock B", false, 9, true), "back off after temporary service failure");
        recovery.Failed(10);
        Expect(!recovery.Observe("", false, 11, true) &&
               recovery.Observe("dock A", false, 12, true), "gateway returns without USB reconnect");
        recovery.Failed(13);
        Expect(!recovery.Observe("dock A", false, 120, false), "no repeated elevation prompts");
        Expect(recovery.Observe("dock B", false, 121, true), "route change resets retry budget");
        for (int n = 1; n <= 4; n++)
        {
            recovery.Failed(200 + 100 * n);
            Expect(recovery.Observe("dock B", false, 280 + 100 * n, true) == (n <= 3),
                   "bounded service retry " + n);
        }
        Expect(recovery.Observe("dock A", false, 700, true), "dock change after exhausted retries");
    }
    static void ResolutionLink()
    {
        using (var editor = new ResolutionEditor(new Settings()))
        {
            var width = (NumericUpDown)editor.Controls["AirPlayWidth"];
            var height = (NumericUpDown)editor.Controls["AirPlayHeight"];
            var link = (CheckBox)editor.Controls["AirPlayLink"];
            Expect(!link.Checked, "existing dimensions stay independent by default");
            link.Checked = true;
            width.Value = 1280;
            Expect(height.Value == 720, "linked width updates height");
            height.Value = 900;
            Expect(width.Value == 1600, "linked height updates width");
            width.Value = 1000;
            Expect(height.Value == 562, "round linked values to even pixels");
            height.Value = 1080;
            Expect(width.Value == 1920 && editor.LinkedRatio == new Size(1920, 1080),
                   "rounded edits retain the original proportions");
            width.Value = 2560;
            Expect(width.Value == 1920 && height.Value == 1080, "linked dimensions respect receiver limits");
            link.Checked = false;
            width.Value = 900;
            Expect(height.Value == 1080 && editor.LinkedRatio.IsEmpty, "unlink leaves the other dimension alone");
            height.Value = 1200;
            link.Checked = true;
            width.Value = 600;
            Expect(height.Value == 800, "relink captures a new portrait aspect ratio");
            height.Value = 1800;
            Expect(width.Value == 1080 && height.Value == 1440, "portrait short edge capped proportionally");
            editor.ResetTo(new Settings());
            Expect(!link.Checked && width.Value == 1920 && height.Value == 1080, "defaults clear the link");
        }
    }
    static void Drops()
    {
        string tmp = System.IO.Path.GetTempFileName();
        try
        {
            string[] sent = null;
            using (var shelf = new FileShelf(paths =>
                                             {
                                                 sent = paths;
                                                 return System.Threading.Tasks.Task.FromResult("Copied");
                                             }))
            {
                Expect(shelf.Text == "Send files…", "file picker is labelled as an action");
                shelf.Transfer(new[] { tmp }).GetAwaiter().GetResult();
                Expect(sent != null && sent.Single() == tmp, "file picker and drop share the transfer path");
                sent = null;
                var data = new DataObject(DataFormats.FileDrop, new[] { tmp });
                var allowed = DragDropEffects.Copy | DragDropEffects.Move;
                var args = new DragEventArgs(data, 0, 0, 0, allowed, DragDropEffects.None);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var enter = typeof(Control).GetMethod("OnDragEnter", flags);
                var drop = typeof(Control).GetMethod("OnDragDrop", flags);
                enter.Invoke(shelf, new object[] { args });
                Expect(args.Effect == DragDropEffects.Copy, "file drag advertises copy only");
                drop.Invoke(shelf, new object[] { args });
                Expect(sent != null && sent.Length == 1 && sent[0] == tmp && System.IO.File.Exists(tmp),
                       "file drop forwards intact source");
                data.SetData(FileShelf.Origin, false, "1");
                enter.Invoke(shelf, new object[] { args });
                Expect(args.Effect == DragDropEffects.None, "dragging the shelf over the picture cannot echo");
                Expect(!FileShelf.Accept(new[] { System.IO.Path.GetDirectoryName(tmp) }) &&
                           !FileShelf.Accept(new[] { FileShelf.Cache + "copy-x\\file.pdf" }) &&
                           !FileShelf.Accept(Enumerable.Repeat(tmp, 33).ToArray()),
                       "reject folders, returned files and oversized batches");
            }
        }
        finally
        {
            System.IO.File.Delete(tmp);
        }
    }
    static void WindowLayout()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(WiredCast);
        using (var form = (Form)Activator.CreateInstance(type, flags, null, new object[] { true, false }, null))
        {
            var views = (TabControl)type.GetField("views", flags).GetValue(form);
            var toggle = type.GetMethod("ToggleWindow", flags);
            foreach (Control control in new Control[] { form, views.Parent, views, views.TabPages[0],
                                                        views.TabPages[1] })
                GC.KeepAlive(control.Handle);
            var original = form.Bounds;
            var usb = views.TabPages[0].Controls[0].Handle;
            var lan = views.TabPages[1].Controls[0].Handle;
            toggle.Invoke(form, null);
            var window = (Form)type.GetField("popout", flags).GetValue(form);
            Expect(WiredCast.WindowHint.Alpha(2500) == 1 && WiredCast.WindowHint.Alpha(2875) == .5 &&
                   WiredCast.WindowHint.Alpha(3250) == 0, "hint fades once after 2.5 seconds");
            Expect(form.Bounds == original && window != form && window.Visible,
                   "separate window preserves dashboard");
            foreach (int index in new[] { 1, 0 })
            {
                views.SelectedIndex = index;
                window.ClientSize = new Size(1150 + index * 50, 730 + index * 70);
                Application.DoEvents();
                var panel = views.SelectedTab.Controls[0];
                Expect(panel.Handle == (index == 0 ? usb : lan),
                       "separate window keeps native surface " + index);
                Expect(panel.RectangleToScreen(panel.ClientRectangle) ==
                           window.RectangleToScreen(window.ClientRectangle),
                       "preview fills separate window after resize " + index);
            }
            var dashboard = (WiredCast)form;
            dashboard.PictureChanged(new Size(752, 1080));
            Expect(window.ClientSize.Height > window.ClientSize.Width, "floating window follows portrait");
            dashboard.PictureChanged(new Size(1554, 1080));
            Expect(window.ClientSize.Width > window.ClientSize.Height &&
                   views.SelectedTab.Controls[0].Handle == usb, "landscape keeps the live video surface");
            var cmd = window.GetType().GetMethod("ProcessCmdKey", flags);
            var prior = window.Bounds;
            var screen = Screen.FromControl(window).Bounds;
            Func<Keys, int, bool> key = (keys, bits) => (bool)cmd.Invoke(window,
                new object[] { Message.Create(window.Handle, 0x104, IntPtr.Zero, (IntPtr)bits), keys });
            Expect(key(Keys.Alt | Keys.Enter, 0) && window.FormBorderStyle == FormBorderStyle.None &&
                   window.RectangleToScreen(window.ClientRectangle) == screen,
                   "Alt+Enter fills the current monitor including the taskbar area");
            dashboard.PictureChanged(new Size(752, 1080));
            Expect(window.Bounds == screen, "portrait video preserves full screen");
            Expect(key(Keys.Alt | Keys.Enter, 1 << 30) && window.Bounds == screen,
                   "auto-repeat leaves full screen stable");
            Expect(key(Keys.Escape, 0) && window.Bounds == prior && views.SelectedTab.Controls[0].Handle == usb,
                   "Escape restores position, size and input surface");
            window.WindowState = FormWindowState.Maximized;
            key(Keys.Alt | Keys.Enter, 0);
            key(Keys.Alt | Keys.Enter, 0);
            Expect(window.WindowState == FormWindowState.Maximized, "restore maximized window");
            window.Close();
            Expect(views.FindForm() == form && views.SelectedTab.Controls[0].Handle == usb,
                   "closing window restores original surface");
            string pipe = FileShelf.PipeName;
            ScreenSession.Configure(new[] { "--screen", "2" });
            Expect(ScreenSession.ReceiverName("WiredCast") == "WiredCast-2" && FileShelf.PipeName != pipe,
                   "additional receiver uses independent name and transfer channel");
            ScreenSession.Configure(new[] { "--screen", "1" });
        }
    }
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        DockChanges();
        ResolutionLink();
        var sandbox = @"Software\WiredCast-Test-" + Guid.NewGuid().ToString("N");
        try
        {
            var entry = new StartupEntry(@"C:\Program Files\WiredCast\1.0.3\WiredCast.exe", sandbox);
            Expect(!entry.AllowSignIn(), "no scheduled launch without the Run entry");
            entry.Enabled = true;
            Expect(entry.Enabled && entry.AllowSignIn(), "startup enabled for both launch paths");
            entry.Enabled = false;
            using (var run = Registry.CurrentUser.OpenSubKey(sandbox + @"\Run"))
            using (var state = Registry.CurrentUser.OpenSubKey(sandbox + @"\Explorer\StartupApproved\Run", true))
            {
                var bytes = (byte[])state.GetValue("WiredCast");
                Expect(!entry.Enabled && !entry.AllowSignIn() && ((string)run.GetValue("WiredCast")).EndsWith("--background") &&
                       bytes[0] == 3 && BitConverter.ToInt64(bytes, 4) > 0, "startup disabled with command retained");
                bytes[0] = 2;
                state.SetValue("WiredCast", bytes);
                Expect(entry.Enabled, "read a startup change made outside the app");
                bytes[0] = 7;
                state.SetValue("WiredCast", bytes);
                bool refused = false;
                try { entry.Enabled = false; }
                catch (InvalidOperationException) { refused = true; }
                Expect(refused && !entry.AllowSignIn() && ((byte[])state.GetValue("WiredCast"))[0] == 7, "preserve unfamiliar startup policy");
            }
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(sandbox, false); }
        int pid;
        string token = Guid.NewGuid().ToString("N"), auto = Guid.Empty.ToString("D");
        Expect(UsbSharing.NetworkArguments(new[] { token, "123", auto, "0" }, out pid) ==
               "Network -Routing Auto -OwnerPid 123" && pid == 123, "fixed auto sharing action");
        string nic = Guid.NewGuid().ToString("D");
        Expect(UsbSharing.NetworkArguments(new[] { token, "456", nic, "1" }, out pid) ==
               "Network -Routing Auto -OwnerPid 456 -UpstreamId " + nic + " -WasStreaming",
               "automatic sharing preserves selected adapter");
        foreach (var invalid in new[] { new string[0], new[] { token, "0", auto, "0" },
                                        new[] { token, "123", "Ethernet", "0" },
                                        new[] { token, "123", auto, "Capture" },
                                        new[] { "invalid", "123", auto, "0" } })
        {
            bool rejected = false;
            try { UsbSharing.NetworkArguments(invalid, out pid); }
            catch (ArgumentException) { rejected = true; }
            Expect(rejected, "reject invalid service request");
        }
        var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
        var displayReport = serializer.Deserialize<Settings.ProbeReport>(
            "{\"product\":\"iPad15,3\",\"version\":\"27.2.1\",\"displays\":[" +
            "{\"display_id\":1,\"kind\":\"integrated\",\"state\":\"mode-present\",\"size\":[1640.0,2360.0]}," +
            "{\"display_id\":2,\"state\":\"inactive\",\"size\":[0,0]}]}");
        Expect(displayReport.Summary().Contains("1640 × 2360") && !displayReport.Summary().Contains("Display 2"),
               "diagnostics distinguish an active mode from a cached inactive slot");
        using (var page = Settings.DisplayPage())
        {
            var buttons = page.Controls.OfType<TableLayoutPanel>().Single().Controls
                .OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().ToArray();
            Expect(buttons.Single(b => b.Text.StartsWith("Create iPad")).Enabled == false &&
                   buttons.Single(b => b.Text.EndsWith("Diagnostics")).Enabled,
                   "display diagnostics cannot enable desktop creation");
        }
        try
        {
            WindowLayout();
            Drops();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            Environment.Exit(1);
        }
        DhcpRegression.Run();
        Expect(Settings.Sizes[Settings.QualityFor(8)] == "1280x720" &&
                   new[] { 16, 36, 82, 115, 1000 }.All(rate => Settings.Sizes[Settings.QualityFor(rate)] ==
                                                               "1920x1080"),
               "fast link tests stay within the H.264 receiver profiles");
        var retry = new RetryWindow();
        Expect(retry.Due(0, false), "initial connection without automatic recovery");
        retry.Started(0);
        Expect(!retry.Due(2, true) && retry.Due(3, true) && !retry.Due(3, false),
               "first retry delay and manual preference");
        retry.Started(3);
        Expect(!retry.Due(12, true) && retry.Due(13, true), "second retry delay");
        retry.Started(13);
        Expect(!retry.Due(42, true) && retry.Due(43, true), "third retry delay");
        retry.Started(43);
        Expect(!retry.Due(86400, true), "exhausted retries remain bounded");
        retry.Reset();
        Expect(retry.Due(86400, true), "explicit retry or new attachment reopens the budget");
        var devices = new[] { new NativeCapture.Device { id = "A", usb = 1 },
                              new NativeCapture.Device { id = "a", usb = 1, accessible = 1, name = "iPad" },
                              new NativeCapture.Device { id = "B", usb = 1 },
                              new NativeCapture.Device { id = "LAN", usb = 0 } };
        var unique = Receiver.Unique(devices, false);
        Expect(unique.Length == 2 && unique[0].name == "iPad" && unique[1].id == "B",
               "collapse duplicate IDs and keep distinct USB devices");
        var key = @"Software\WiredCast-Regression-" + Guid.NewGuid().ToString("N");
        try
        {
            var s = Settings.Load(key);
            Expect(s.Options.Valid() && s.Options.Reconnect && s.Fps == 60,
                   "defaults load without saved state");
            new Settings { Size = "1000x562", LinkedRatio = new Size(1920, 1080) }.Save(key);
            var linked = Settings.Load(key);
            Expect(linked.Size == "1000x562" && linked.LinkedRatio == new Size(1920, 1080),
                   "saved link keeps its unrounded ratio");
            using (var k = Registry.CurrentUser.OpenSubKey(key, true))
                k.SetValue("AirPlayLinkedRatio", "0x0");
            Expect(Settings.Load(key).LinkedRatio.IsEmpty && Settings.Load(key).Size == "1000x562",
                   "ignore damaged link without losing custom dimensions");
            foreach (string custom in new[] { "1600x900", "1440x1000", "1000x1440", "1080x1920" })
            {
                s.Size = custom;
                s.Save(key);
                var saved = Settings.Load(key);
                saved.ApplyToHost();
                Expect(saved.Size == custom && Environment.GetEnvironmentVariable("WIREDCAST_AIRPLAY_SIZE") == custom,
                       "preserve custom resolution through host launch " + custom);
            }
            foreach (string legacy in new[] { "2560x1440", "3840x2160", "1082x1082", "1601x900", "900x1601",
                                              "0x1080", "-2x720", "1600x900 -fps 120", "1280x", "1920x1080\n" })
            {
                using (var k = Registry.CurrentUser.CreateSubKey(key))
                {
                    k.SetValue("AirPlaySize", legacy);
                    k.SetValue("Volume", 45);
                }
                var migrated = Settings.Load(key);
                Expect(migrated.Size == "1920x1080" && migrated.Volume == 45,
                       "recover incompatible " + legacy.Trim() + " while preserving unrelated settings");
            }
            s.Options.Name = "Lab-iPad";
            s.Options.Color = RenderColor.PreferHdr;
            s.Options.Reconnect = false;
            s.Fps = 30;
            s.UsbDecoder = 2;
            s.Volume = 19;
            s.Vsync = true;
            s.AirPlayGpu = true;
            s.Extra = "-bt709 -al 0.25";
            s.Save(key);
            var t = Settings.Load(key);
            Expect(t.Options.Name == s.Options.Name && !t.Options.Reconnect &&
                       t.Options.Color == s.Options.Color && t.Fps == 30 && t.Volume == 19 &&
                       t.UsbDecoder == 2 && t.AirPlayGpu && t.Vsync && t.Extra == s.Extra,
                   "advanced settings survive reopening");
            t.Options.Name = "-invalid";
            Expect(!t.Options.Valid(), "invalid receiver name rejected");
            Expect(!Settings.Valid("-al 20") && !Settings.Valid("-n alternate") && Settings.Valid("-al 0.5"),
                   "custom argument validation");
            using (var k = Registry.CurrentUser.OpenSubKey(key, true))
            {
                k.SetValue("ConnectionOptions", "{");
                k.SetValue("FPS", 0);
            }
            var fallback = Settings.Load(key);
            Expect(fallback.Options.Name == "WiredCast" && fallback.Fps == 60 && fallback.Volume == 19,
                   "damaged settings recover independently");
            new Settings().Save(key);
            Expect(Settings.Load(key).Volume == 100 && Settings.Load(key).Options.Reconnect &&
                       Settings.Load(key).Size == "1920x1080",
                   "restore defaults persists");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKey(key, false);
        }
    }
}
