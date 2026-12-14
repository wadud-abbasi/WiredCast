using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Linq;
using System.Windows.Forms;

// Exercise the real message loop and receiver processes without native capture,
// connections, saved settings or input hooks.
internal sealed partial class WiredCast
{
    static ProcessStartInfo lastUtility;

    internal void ShowExampleDevices()
    {
        DisplayTabs((1 << 1) | (1 << 2) | (1 << 3));
        if (slot > 1)
        {
            UpdateUi("", "Waiting for Screen Mirroring", new Choice[0], 1, "", "WiredCast-2    ·    AirPlay over LAN");
            Application.DoEvents();
            if (route.Text.Contains("USB"))
                throw new Exception("USB reminder must not appear in the LAN header");
            ShowUsbHint(viewport.Handle);
            var blue = viewport.RectangleToScreen(viewport.ClientRectangle);
            if (!blue.Contains(usbHint.Bounds) || usbHint.Left - blue.Left > 30 ||
                blue.Bottom - usbHint.Bottom > 30 || usbHint.Font.Bold)
                throw new Exception("USB hint must sit inside the lower left of the preview");
        }
    }

    static WiredCast TestForm()
    {
        return new WiredCast(false, false, new Settings(), false) {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-24000, -24000)
        };
    }

    internal static void RunTestChild()
    {
        using (var child = TestForm())
        {
            child.InitializeSession(false);
            child.InitializeGroup();
            child.ToggleWindow();
            child.popout.Location = child.Location;
            ScreenSession.RunHidden(child);
        }
    }

    static void Until(Func<bool> done, string name)
    {
        var elapsed = Stopwatch.StartNew();
        while (!done())
        {
            Application.DoEvents();
            if (elapsed.ElapsedMilliseconds > 6000)
                throw new Exception("Timed out during " + name);
            Thread.Sleep(12);
        }
        Console.WriteLine("PASS " + name);
    }

    internal static void CheckDashboard()
    {
        foreach (Form form in new Form[] { TestForm(), new Tray(false, new Options(), false) })
        using (form)
        {
            form.ShowInTaskbar = false;
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-24000, -24000);
            bool visible = false;
            form.VisibleChanged += delegate { visible |= form.Visible; };
            var h = form.Handle;
            form.BeginInvoke((Action)delegate { form.Close(); });
            ScreenSession.RunHidden(form);
            if (visible)
                throw new Exception("Background launch showed " + form.Text);
            Console.WriteLine("PASS no visible window on message loop entry for " + form.GetType().Name);
        }
        using (var main = TestForm())
        {
            main.InitializeSession(false);
            main.InitializeGroup();
            try
            {
                if (main.Text != "WiredCast" || main.Visible || !main.icon.Visible)
                    throw new Exception("Expected tray-only startup");
                main.mirrored = main.windowPending = true;
                main.ShowConnectedWindow();
                if (main.Visible || main.popout == null || !main.popout.Visible ||
                    !main.popout.Text.EndsWith("  ·  Window"))
                    throw new Exception("An active mirror should open the window alone");
                main.popout.Close();
                main.ShowConnectedWindow();
                if (main.popout != null || !main.Visible || main.views.FindForm() != main)
                    throw new Exception("Closing the window must restore the main menu preview");
                main.Hide();
                var menu = main.icon.ContextMenuStrip;
                menu.Show(main, new Point(0, 0));
                try
                {
                    // The harness is outside Program Files. Illustrate a default installation.
                    menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Start WiredCast at sign-in").Checked = true;
                    if (menu.Items.OfType<ToolStripMenuItem>().Any(i => i.Text == "Open Startup apps" ||
                        i.Text.Contains("KVM settings")))
                        throw new Exception("Unexpected tray shortcut");
                    PanelShots.Save(menu, "tray");
                    var help = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Help");
                    help.ShowDropDown();
                    PanelShots.Save(help.DropDown, "help");
                    help.HideDropDown();
                    var links = help.DropDownItems.OfType<ToolStripMenuItem>().ToArray();
                    string[] pages = { "", "/Frequently-asked-questions", "/Documentation" };
                    if (links.Length != pages.Length + 1 || links.Last().Text != "Open logs folder")
                        throw new Exception("Unexpected Help layout");
                    for (int i = 0; i < pages.Length; i++)
                    {
                        lastUtility = null;
                        links[i].PerformClick();
                        if (lastUtility == null || !lastUtility.UseShellExecute ||
                            lastUtility.FileName != "https://github.com/wadud-abbasi/WiredCast/wiki" + pages[i])
                            throw new Exception("Help did not target the correct wiki page");
                    }
                    Console.WriteLine("PASS all three Help links use the default HTTPS handler");
                }
                finally { menu.Close(); }
                ScreenSession.Configure(new[] { "--screen", "1", "--owner", Process.GetCurrentProcess().Id.ToString() });
                using (var managed = new Tray(false, new Options(), true))
                {
                    var handle = managed.Handle;
                    if (managed.HasTrayIcon || !main.icon.Visible)
                        throw new Exception("Receiver-managed KVM must share the main icon");
                    menu.Items.Cast<ToolStripItem>().Single(i => i.Text == "Stop all KVM input").PerformClick();
                    Until(() => managed.ReceivedStop, "shared tray stops managed KVM without a second icon");
                    managed.CloseForTest();
                }
                ScreenSession.Configure(new[] { "--screen", "1", "--owner", "0" });
                WakeDashboard();
                Until(() => main.Visible, "launch restores the hidden dashboard");
                var original = main.Handle;
                var bounds = main.Bounds;
                bool hidden = false;
                main.VisibleChanged += delegate { hidden |= !main.Visible; };
                main.detach.PerformClick();
                if (hidden || !main.Visible || main.popout == null || !main.popout.Visible)
                    throw new Exception("Manual opening hid the main menu");
                main.detach.PerformClick();
                main.windowPending = true;
                main.ShowConnectedWindow();
                if (hidden || !main.Visible || main.popout == null || !main.popout.Visible)
                    throw new Exception("First frame hid the open main menu");
                main.popout.Close();
                Console.WriteLine("PASS one-device menu stays open during manual and automatic window opening");
                main.add.PerformClick();
                Until(() => main.windows.ContainsKey(2), "registration");
                Until(() => main.selectedSlot == 2, "selection");
                Until(() => main.windows.ContainsKey(2) && main.ribbon.TabCount == 2 &&
                            main.Visible && IsWindowVisible(main.windows[2]), "new device gets its own tab");
                Until(delegate {
                    WindowRect box;
                    return GetClientRect(main.windows[2], out box) &&
                           box.right == main.panes[2].Width && box.bottom == main.panes[2].Height;
                }, "embedded device fills its panel");
                IntPtr secondWindow = IntPtr.Zero;
                Until(delegate {
                    EnumWindows(delegate(IntPtr h, IntPtr unused) {
                        if (BelongsTo(h, main.children[2].Id) && IsWindowVisible(h) &&
                            GetProp(h, "WiredCast.Preview") != IntPtr.Zero)
                            secondWindow = h;
                        return secondWindow == IntPtr.Zero;
                    }, IntPtr.Zero);
                    return secondWindow != IntPtr.Zero;
                }, "second device window is visible");
                if (GetParent(main.windows[2]) != main.panes[2].Handle ||
                    GetProp(main.Handle, "WiredCast.KVM") != (IntPtr)2 || main.body.Visible)
                    throw new Exception("Additional receiver must be embedded in the selected tab");
                if (main.usbHint == null || !main.usbHint.Visible || main.Blocker() != null)
                    throw new Exception("A new LAN tab needs a non-blocking USB reminder");
                main.ribbon.SelectedIndex = 0;
                Until(() => main.Visible && !IsWindowVisible(main.windows[2]) && main.usbHint == null,
                      "switch back to primary clears the USB hint");
                main.windowPending = true;
                main.ShowConnectedWindow();
                if (main.Blocker() != null || !main.Visible || !main.popout.Visible || !IsWindowVisible(secondWindow))
                    throw new Exception("Separate windows should allow switching tabs");
                main.popout.Close();
                main.mirrored = main.windowPending = false;
                Console.WriteLine("PASS automatic window, close to preview and independent tabs");
                using (var kvm = new Tray(false, new Options(), false))
                {
                    kvm.StartPosition = FormStartPosition.Manual;
                    kvm.Location = main.Location;
                    kvm.Show();
                    if (main.Blocker() == null)
                        throw new Exception("Open KVM did not lock tab selection");
                    kvm.Close();
                }
                if (main.Blocker() != null)
                    throw new Exception("Tab did not unlock");
                main.ToggleWindow();
                main.ribbon.SelectedIndex = 1;
                Until(() => main.Visible && IsWindowVisible(main.windows[2]), "ribbon selection");
                if (main.usbHint == null)
                    throw new Exception("Returning to a LAN tab should show the USB reminder once");
                Until(() => main.usbHint == null, "USB reminder fades without closing the device window");
                if (!main.popout.Visible || !IsWindowVisible(secondWindow))
                    throw new Exception("Tab switch hid a device window");
                main.popout.Close();
                if (!main.Visible || main.selectedSlot != 2 || !IsWindowVisible(secondWindow))
                    throw new Exception("Closing a background window changed the selected tab");
                Console.WriteLine("PASS both windows stay visible and close independently");
                PostMessage(main.windows[2], ExitDevice, IntPtr.Zero, main.Handle);
                Until(() => main.children.Count == 0 && main.Visible && !main.ribbon.Visible,
                      "closing an extra receiver restores the primary");
                if (hidden || main.Handle != original || main.Bounds != bounds)
                    throw new Exception("Tab navigation replaced, hid or moved the main menu");
                Console.WriteLine("PASS same main window and bounds throughout tab switches");
                main.Close();
                if (main.Visible || main.IsDisposed)
                    throw new Exception("Expected close to hide the dashboard");
            }
            finally { main.Quit(); }
        }
    }
}
