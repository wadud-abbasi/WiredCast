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

    static void Save(Form window, string name)
    {
        window.PerformLayout();
        window.Refresh();
        Application.DoEvents();
        using (var picture = new Bitmap(window.Width, window.Height))
        {
            window.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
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
        output = args[0];
        Directory.CreateDirectory(output);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Program.Here = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "iPadKVM");
        using (var primary = new WiredCast(false, false, new Settings(), false))
        {
            Prepare(primary);
            primary.Controls.OfType<TextBox>().Single().Text =
                "Receiver    WiredCast    ·    Waiting for an iPad\r\nUSB sharing    Ready\r\nLocal network  " +
                "  Ethernet\r\nUSB driver    Apple USB Ethernet";
            Save(primary, "receiver");
            var button = primary.Controls.OfType<FlowLayoutPanel>().First().Controls.OfType<Button>().First(
                b => b.Text == "Open preview window");
            button.PerformClick();
            var detached = Application.OpenForms.Cast<Form>().Single(f => f != primary);
            detached.Location = primary.Location;
            Save(detached, "preview");
            detached.Close();
            var first = Mark(primary);
            Slot(2);
            using (var secondary = new WiredCast(false, false, new Settings(), false))
            {
                Prepare(secondary);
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
                    dialog.Controls.OfType<TabControl>().Single().SelectedIndex = 1;
                    Save(dialog, "recovery");
                    dialog.Close();
                };
                timer.Start();
                Settings.Edit(primary, new Settings());
            }
        }
        using (var tray = new Tray(false, new Options(), false))
        {
            Prepare(tray);
            var list = tray.Controls.Find("devices", true).OfType<ComboBox>().Single();
            list.Items.Add("Example iPad");
            list.SelectedIndex = 0;
            var tabs = tray.Controls.OfType<TabControl>().Single();
            foreach (TabPage page in tabs.TabPages)
            {
                tabs.SelectedTab = page;
                if (page.Text == "Clipboard")
                    page.Controls.Find("clipboard", true).OfType<CheckBox>().Single().Checked = true;
                Save(tray, page.Text.ToLowerInvariant());
            }
        }
    }
}
