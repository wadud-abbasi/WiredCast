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
            var toggle = type.GetMethod("OpenPreview", flags);
            foreach (Control control in new Control[] { form, views.Parent, views, views.TabPages[0],
                                                        views.TabPages[1] })
                GC.KeepAlive(control.Handle);
            var original = form.Bounds;
            var usb = views.TabPages[0].Controls[0].Handle;
            var lan = views.TabPages[1].Controls[0].Handle;
            toggle.Invoke(form, null);
            var window = (Form)type.GetField("popout", flags).GetValue(form);
            Expect(form.Bounds == original && window != form && window.Visible,
                   "separate preview preserves dashboard");
            foreach (int index in new[] { 1, 0 })
            {
                views.SelectedIndex = index;
                window.ClientSize = new Size(1150 + index * 50, 730 + index * 70);
                Application.DoEvents();
                var panel = views.SelectedTab.Controls[0];
                Expect(panel.Handle == (index == 0 ? usb : lan),
                       "detached preview keeps native surface " + index);
                Expect(panel.RectangleToScreen(panel.ClientRectangle) ==
                           window.RectangleToScreen(window.ClientRectangle),
                       "preview fills separate window after resize " + index);
            }
            window.Close();
            Expect(views.FindForm() == form && views.SelectedTab.Controls[0].Handle == usb,
                   "closing preview restores original surface");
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
            foreach (string legacy in new[] { "2560x1440", "3840x2160" })
            {
                using (var k = Registry.CurrentUser.CreateSubKey(key))
                {
                    k.SetValue("AirPlaySize", legacy);
                    k.SetValue("Volume", 45);
                }
                var migrated = Settings.Load(key);
                Expect(migrated.Size == "1920x1080" && migrated.Volume == 45,
                       "recover incompatible " + legacy + " while preserving unrelated settings");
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
            Expect(Settings.Load(key).Volume == 100 && Settings.Load(key).Options.Reconnect,
                   "restore defaults persists");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKey(key, false);
        }
    }
}
