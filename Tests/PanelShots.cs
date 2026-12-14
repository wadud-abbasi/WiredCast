using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Render actual forms with default preferences, no device discovery and no
// desktop capture. Also exercise the window identity checks in the KVM reader.
static class PanelShots
{
    static string output;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetProp(IntPtr handle, string name, IntPtr value);

    internal static void Save(Control window, string name)
    {
        window.PerformLayout();
        window.Refresh();
        Application.DoEvents();
        using (var picture = new Bitmap(window.Width, window.Height))
        {
            window.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
            // DrawToBitmap excludes owned windows. Include the transient reminder in this panel.
            if (name == "additional")
            {
                var hint = ((Form)window).OwnedForms.OfType<WiredCast.WindowHint>().Single();
                var rect = hint.Bounds;
                rect.Offset(-window.Left, -window.Top);
                hint.DrawToBitmap(picture, rect);
            }
            picture.Save(Path.Combine(output, name + ".png"), ImageFormat.Png);
        }
    }
    static void Prepare(Form form)
    {
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-24000, -24000);
        form.Show();
        Application.DoEvents();
    }
    static Control Mark(WiredCast form)
    {
        var panel = form.Controls.Find("surface", true).First(c => c.Visible);
        panel.Controls[0].Visible = false;
        SetProp(panel.Handle, "WiredCast.Width", (IntPtr)1200);
        SetProp(panel.Handle, "WiredCast.Height", (IntPtr)800);
        SetProp(panel.Handle, "WiredCast.Frames", (IntPtr)12);
        SetProp(panel.Handle, "WiredCast.Mode", (IntPtr)3);
        return panel;
    }
    static void CheckRoute(Control expected)
    {
        var v = Preview.Read(null);
        if (v == null || v.Panel != expected.Handle || v.Window != expected.FindForm().Handle)
            throw new Exception("Incorrect KVM route for screen " + ScreenSession.Number);
        Console.WriteLine("PASS KVM finds screen " + ScreenSession.Number + " in " + expected.FindForm().Text);
    }
    static void Slot(int value)
    {
        ScreenSession.Configure(new[] { "--screen", value.ToString() });
    }
    [STAThread]
    static void Main(string[] args)
    {
        if (args[0] == "--test-restart")
        {
            ReceiverJob.Attach();
            ReceiverJob.Restart(Application.ExecutablePath, true);
            return;
        }
        if (args[0] == "--restart-from")
        {
            ReceiverJob.WaitForPrevious(args);
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "restarted.txt"), args.Last());
            return;
        }
        if (args[0] == "--screen")
        {
            ScreenSession.Configure(args);
            Application.EnableVisualStyles();
            WiredCast.RunTestChild();
            return;
        }
        output = args[0];
        Directory.CreateDirectory(output);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Program.Here = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "kvm");
        WiredCast.CheckDashboard();
        using (var primary = new WiredCast(false, false, new Settings(), false))
        {
            Prepare(primary);
            primary.ShowExampleDevices();
            primary.Controls["Body"].Controls.OfType<TextBox>().Single().Text =
                "Receiver    WiredCast    ·    Waiting for a device\r\nUSB sharing    Ready\r\nLocal network  " +
                "  Ethernet\r\nUSB driver    Apple USB Ethernet";
            primary.Controls["Body"].Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<Label>())
                .Single(l => l.Text == "Checking connection…").Text =
                    "WiredCast    ·    AirPlay over USB-C    ·    Internet sharing ready";
            if (Preview.CanReview(1) || !Preview.CanReview(0))
                throw new Exception("Review must only be offered for a changed recommendation");
            Save(primary, "receiver");
            var button = primary.Controls["Body"].Controls.OfType<FlowLayoutPanel>().First().Controls.OfType<Button>().First(
                b => b.Text == "Open in another window");
            button.PerformClick();
            var detached = Application.OpenForms.Cast<Form>().Single(f => f != primary && !(f is WiredCast.WindowHint));
            var hint = detached.OwnedForms.OfType<WiredCast.WindowHint>().Single();
            if (!hint.Font.Equals(primary.Font) || hint.Font.Bold || detached.Text.Contains("Alt+Enter") || hint.Left <= detached.Left || hint.Bottom >= detached.Bottom)
                throw new Exception("Window hint must appear inside the lower-left corner");
            Save(hint, "preview-hint");
            detached.Location = primary.Location;
            Save(detached, "preview");
            Save(primary, "window-open");
            detached.Close();
            var first = Mark(primary);
            Slot(2);
            using (var secondary = new WiredCast(false, false, new Settings(), false))
            {
                Prepare(secondary);
                secondary.ShowExampleDevices();
                Save(secondary, "additional");
                var second = Mark(secondary);
                CheckRoute(second);
                Slot(1);
                CheckRoute(first);
                button.PerformClick();
                first.FindForm().Location = primary.Location;
                CheckRoute(first);
                Slot(2);
                CheckRoute(second);
                Slot(3);
                if (Preview.Read(null) != null)
                    throw new Exception("Unassigned receiver accepted");
                Slot(1);
                first.FindForm().Close();
                CheckRoute(first);
            }
            using (var timer = new Timer { Interval = 160 })
            {
                timer.Tick += delegate
                {
                    var dialog =
                        Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "WiredCast settings");
                    if (dialog == null)
                        return;
                    timer.Stop();
                    dialog.Location = primary.Location;
                    Save(dialog, "video");
                    var width = (NumericUpDown)dialog.Controls.Find("AirPlayWidth", true).Single();
                    var height = (NumericUpDown)dialog.Controls.Find("AirPlayHeight", true).Single();
                    var link = (CheckBox)dialog.Controls.Find("AirPlayLink", true).Single();
                    link.Checked = true;
                    width.Focus();
                    var input = width.Controls.OfType<TextBox>().Single();
                    foreach (string digits in new[] { "", "1", "12", "128", "1280" })
                    {
                        input.Text = digits;
                        if (!link.Checked || input.Text != digits)
                            throw new Exception("Linked editing overwrote the active field");
                    }
                    if (height.Value != 720)
                        throw new Exception("Typing a linked width did not update the height");
                    height.Focus();
                    height.Controls.OfType<TextBox>().Single().Text = "900";
                    if (width.Value != 1600)
                        throw new Exception("Typing a linked height did not update the width");
                    width.Focus();
                    Save(dialog, "video-linked");
                    width.UpButton();
                    if (width.Value != 1602 || height.Value != 902)
                        throw new Exception("Spinner did not preserve the original aspect ratio");
                    width.DownButton();
                    if (width.Value != 1600 || height.Value != 900)
                        throw new Exception("Spinner drifted from the original aspect ratio");
                    input.Text = "1919";
                    height.Focus();
                    if (width.Value != 1920 || height.Value != 1080)
                        throw new Exception("Linked commit did not round to an even size");
                    link.Checked = false;
                    width.Value = 1000;
                    height.Value = 1440;
                    dialog.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>()
                        .Single(b => b.Text == "Restore defaults").PerformClick();
                    if (width.Value != 1920 || height.Value != 1080)
                        throw new Exception("Restore defaults did not reset both AirPlay dimensions");
                    dialog.Controls.OfType<TabControl>().Single().SelectedIndex = 1;
                    Save(dialog, "recovery");
                    dialog.Controls.OfType<TabControl>().Single().SelectedIndex = 2;
                    Save(dialog, "displays");
                    dialog.Close();
                };
                timer.Start();
                Settings.Edit(primary, new Settings());
            }
        }
        using (var tray = new Tray(false, new Options(), false))
        {
            // The test controller uses an isolated lookup title while checking
            // tab locks. Use the shipping caption for the documentation.
            tray.Text = ScreenSession.Title + "  ·  KVM";
            Prepare(tray);
            if (!((CheckBox)tray.Controls.Find("StartOnMirror", true).Single()).Checked)
                throw new Exception("Expected automatic KVM on connection");
            var list = tray.Controls.Find("devices", true).OfType<ComboBox>().Single();
            list.Items.Add("Device 1 (example)");
            list.SelectedIndex = 0;
            var tabs = tray.Controls.OfType<TabControl>().Single();
            foreach (TabPage page in tabs.TabPages)
            {
                tabs.SelectedTab = page;
                if (page.Text == "Clipboard")
                    page.Controls.Find("clipboard", true).OfType<CheckBox>().Single().Checked = true;
                Save(tray, page.Text.ToLowerInvariant());
                if (page.Text == "Clipboard")
                {
                    var test = page.Controls.Find("LinkTest", true).Single().Controls.OfType<Button>().Single(b => b.Text == "Test link…");
                    var check = page.Controls.Find("clipboard", true).Single();
                    tray.LockOptions(true);
                    if (!test.Enabled || check.Enabled || !tabs.Enabled || !tray.Controls.Find("StartOnMirror", true).Single().Enabled)
                        throw new Exception("Link test must remain accessible while controlling the device");
                    tray.LockOptions(false);
                    if (!test.Enabled || !check.Enabled)
                        throw new Exception("Clipboard options did not unlock");
                }
            }
        }
    }
}
