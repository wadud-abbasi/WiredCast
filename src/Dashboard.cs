using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// The decoder is process-global. Keep the main frame and ribbon in one
// process and give each additional receiver a borderless child pane.
internal sealed partial class WiredCast
{
    const int RegisterDevice = 0x8000 + 510, AddDevice = RegisterDevice + 1,
              ResizePane = RegisterDevice + 2, RevealMenu = RegisterDevice + 3,
              ExitDevice = RegisterDevice + 4, OpeningSettings = RegisterDevice + 5;
    readonly Panel body = new Panel { Name = "Body", Dock = DockStyle.Fill };
    readonly Dictionary<int, Panel> panes = new Dictionary<int, Panel>();
    IntPtr parentPane;
    bool Embedded { get { return slot > 1 && ScreenSession.Owner > 0; } }
    const int OpenSettings = OpeningSettings + 1;
    bool restartRequested;
#if PANEL_TEST
    static readonly string WakeName = @"Local\WiredCast.Test." + Process.GetCurrentProcess().Id;
#else
    const string WakeName = @"Local\WiredCast.OpenDashboard";
#endif
    readonly TabControl ribbon = new TabControl { Name = "DeviceTabs", Dock = DockStyle.Top, Height = 30 };
    readonly Dictionary<int, IntPtr> windows = new Dictionary<int, IntPtr>();
    readonly System.Windows.Forms.Timer monitor = new System.Windows.Forms.Timer { Interval = 180 };
    readonly int slot = ScreenSession.Number;
    NotifyIcon icon;
    EventWaitHandle openRequest;
    IntPtr primary;
    int selectedSlot = 1, pending;
    volatile bool dashboardOpened;
    bool rebuilding, initialized, trayEnabled, quitting, mirrored;
    bool windowPending;
    DateTime openingKvm;
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int command);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [StructLayout(LayoutKind.Sequential)]
    struct WindowRect { internal int left, top, right, bottom; }
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out WindowRect box);
    delegate bool WindowCallback(IntPtr h, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback handler, IntPtr data);

    static bool BelongsTo(IntPtr handle, int pid)
    {
        int actual;
        return handle != IntPtr.Zero && GetWindowThreadProcessId(handle, out actual) != 0 && actual == pid;
    }

    void ConfigureRibbon()
    {
        Controls.Add(body);
        if (Embedded)
        {
            TopLevel = false;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            MinimumSize = Size.Empty;
            return;
        }
        panes[1] = body;
        ribbon.Selecting += delegate(object sender, TabControlCancelEventArgs e)
        {
            if (!rebuilding && e.TabPage != null && (int)e.TabPage.Tag != selectedSlot)
                e.Cancel = !CanLeave();
        };
        ribbon.Selected += delegate(object sender, TabControlEventArgs e)
        {
            if (!rebuilding && e.TabPage != null)
                SelectDevice((int)e.TabPage.Tag);
        };
        selectedSlot = slot;
        DisplayTabs((1 << 1) | (1 << slot));
        Controls.Add(ribbon);
    }

    void DisplayTabs(int mask)
    {
        rebuilding = true;
        try
        {
            ribbon.SuspendLayout();
            foreach (TabPage page in ribbon.TabPages.Cast<TabPage>().ToArray())
                if ((mask & (1 << (int)page.Tag)) == 0)
                    page.Dispose();
            for (int i = 1; i <= ScreenSession.Limit; ++i)
            {
                if ((mask & (1 << i)) == 0 || ribbon.TabPages.ContainsKey(i.ToString()))
                    continue;
                var page = new TabPage("Device " + i) { Tag = i, Name = i.ToString() };
                var index = ribbon.TabPages.Cast<TabPage>().Count(t => (int)t.Tag < i);
                if (index == ribbon.TabCount || !ribbon.IsHandleCreated)
                    ribbon.TabPages.Add(page);
                else
                    ribbon.TabPages.Insert(index, page);
            }
            ribbon.SelectedTab = ribbon.TabPages[selectedSlot.ToString()];
            ribbon.Visible = ribbon.TabCount > 1;
        }
        finally
        {
            ribbon.ResumeLayout();
            rebuilding = false;
        }
    }

    string Blocker()
    {
        int number = Embedded ? slot : selectedSlot;
        var kvm = FindWindow(null, ScreenSession.ControllerTitleFor(number));
        IntPtr pane;
        return kvm != IntPtr.Zero && (IsWindowVisible(kvm) || !IsWindowEnabled(kvm)) ?
                "Close KVM settings and its dialogs." :
            DateTime.UtcNow < openingKvm && kvm == IntPtr.Zero ? "Wait for KVM settings to open." :
            !Enabled || reviewing || OwnedForms.Any(form => !(form is WindowHint)) ||
            (windows.TryGetValue(number, out pane) && !IsWindowEnabled(pane)) ?
                "Close the open settings window." : null;
    }

    bool CanLeave()
    {
        string reason = Blocker();
        if (reason == null)
            return true;
        MessageBox.Show(this, reason + "\r\nThen you can leave Device " + selectedSlot + ".", "WiredCast");
        return false;
    }

    void RequestDevice()
    {
        if (Embedded)
            PostMessage(primary, AddDevice, (IntPtr)slot, Handle);
        else if (pending == 0 && CanLeave())
            AddReceiver();
    }

    void CreatePane(int number)
    {
        var pane = new Panel { Dock = DockStyle.Fill, Visible = false, BackColor = Color.Black };
        panes.Add(number, pane);
        Controls.Add(pane);
        pane.BringToFront();
        SetProp(Handle, "WiredCast.Pane." + number, pane.Handle);
        pane.Resize += delegate {
            IntPtr h;
            if (windows.TryGetValue(number, out h))
                PostMessage(h, ResizePane, IntPtr.Zero, Handle);
        };
    }

    void ForgetPane(int number)
    {
        Panel pane;
        if (!panes.TryGetValue(number, out pane))
            return;
        panes.Remove(number);
        SetProp(Handle, "WiredCast.Pane." + number, IntPtr.Zero);
        pane.Dispose();
    }

    void ResizeEmbedded()
    {
        WindowRect box;
        if (GetClientRect(parentPane, out box) && box.right > 0 && box.bottom > 0)
            Bounds = new Rectangle(0, 0, box.right, box.bottom);
    }

    void UpdateTabs()
    {
        DisplayTabs(windows.Keys.Aggregate(0, (m, i) => m | (1 << i)));
    }

    WindowHint usbHint;
    void ShowUsbHint(IntPtr target)
    {
        if (usbHint != null)
            usbHint.Close();
        usbHint = null;
        if (target == IntPtr.Zero || !Visible || WindowState == FormWindowState.Minimized)
            return;
        usbHint = new WindowHint(this, Font, target);
        usbHint.FormClosed += delegate { usbHint = null; };
        usbHint.Present();
    }

    void SelectDevice(int number)
    {
        if (!windows.ContainsKey(number) || !panes.ContainsKey(number))
            return;
        int previous = selectedSlot;
        SuspendLayout();
        try
        {
            SetProp(Handle, "WiredCast.KVM", IntPtr.Zero);
            selectedSlot = number;
            if (panes.ContainsKey(previous) && previous != number)
                panes[previous].Hide();
            panes[number].Show();
            if (number > 1)
                PostMessage(windows[number], ResizePane, IntPtr.Zero, Handle);
            SetProp(Handle, "WiredCast.KVM", (IntPtr)number);
            if (ribbon.SelectedTab != ribbon.TabPages[number.ToString()])
                ribbon.SelectedTab = ribbon.TabPages[number.ToString()];
        }
        finally { ResumeLayout(true); }
        if (previous != number)
            ShowUsbHint(number == 1 ? IntPtr.Zero : GetProp(windows[number], "WiredCast.Viewport"));
    }

    void Present()
    {
        if (Embedded)
        {
            PostMessage(primary, RevealMenu, (IntPtr)slot, Handle);
            return;
        }
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
        FitPreview();
    }

    bool HandleDeviceMessage(ref Message m)
    {
        if (m.Msg < RegisterDevice || m.Msg > OpenSettings || !trayEnabled || quitting)
            return false;
        if (Embedded)
        {
            if (m.LParam == primary)
            {
                if (m.Msg == ResizePane)
                    ResizeEmbedded();
                if (m.Msg == OpenSettings)
                    OpenKvm(false);
                if (m.Msg == ExitDevice)
                    Quit();
            }
            return true;
        }
        int number = unchecked((int)m.WParam.ToInt64());
        Process child;
        if (!children.TryGetValue(number, out child) || child.HasExited || !BelongsTo(m.LParam, child.Id))
            return true;
        if (m.Msg == RegisterDevice && number == pending &&
            GetProp(m.LParam, "WiredCast.Receiver") == m.WParam &&
            GetParent(m.LParam) == panes[number].Handle)
        {
            windows[number] = m.LParam;
            pending = 0;
            add.Enabled = true;
            UpdateTabs();
            if (CanLeave())
                SelectDevice(number);
        }
        else if (selectedSlot == number && windows[number] == m.LParam)
        {
            if (m.Msg == AddDevice)
                RequestDevice();
            if (m.Msg == RevealMenu)
                Present();
            if (m.Msg == OpeningSettings)
                openingKvm = DateTime.UtcNow.AddMilliseconds(800);
        }
        return true;
    }

    static void WakeDashboard()
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            EventWaitHandle request;
            if (EventWaitHandle.TryOpenExisting(WakeName, out request))
            {
                using (request) request.Set();
                break;
            }
            Thread.Sleep(50);
        }
    }

    void MonitorGroup()
    {
        foreach (int i in children.Keys.ToArray())
        {
            if (!children[i].HasExited)
                continue;
            children[i].Dispose();
            children.Remove(i);
            windows.Remove(i);
            if (pending == i)
            {
                pending = 0;
                add.Enabled = true;
                MessageBox.Show("Could not start Device " + i + ". Close any standalone receiver and retry.", "WiredCast");
            }
            if (selectedSlot == i)
                SelectDevice(1);
            ForgetPane(i);
            UpdateTabs();
        }
        if (openRequest.WaitOne(0))
            Present();
    }

    void CreateTray()
    {
        openRequest = new EventWaitHandle(false, EventResetMode.AutoReset, WakeName);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open WiredCast", null, delegate { Present(); });
        var control = menu.Items.Add("KVM settings…", null, delegate {
            if (selectedSlot == 1)
                OpenKvm(false);
            else
                PostMessage(windows[selectedSlot], OpenSettings, IntPtr.Zero, Handle);
        });
        menu.Items.Add("Stop all KVM input", null, delegate {
            foreach (var pair in windows)
            {
                var controller = FindWindow(null, ScreenSession.ControllerTitleFor(pair.Key));
                int owner;
                if (controller != IntPtr.Zero && GetWindowThreadProcessId(pair.Value, out owner) != 0)
                    PostMessage(controller, ScreenSession.StopInput, (IntPtr)owner, IntPtr.Zero);
            }
        });
        menu.Items.Add(new ToolStripSeparator());
        var startup = new ToolStripMenuItem("Start WiredCast at sign-in");
        var entry = new StartupEntry(Application.ExecutablePath);
        menu.Opening += delegate {
            control.Text = windows.Count == 1 ? "KVM settings…" : "Device " + selectedSlot + " KVM settings…";
            try { startup.Checked = entry.Enabled; startup.Enabled = true; }
            catch (Exception) { startup.Enabled = false; }
        };
        startup.Click += delegate {
            try
            {
                entry.Enabled = !entry.Enabled;
                startup.Checked = entry.Enabled;
            }
            catch (Exception error) { MessageBox.Show(error.Message, "WiredCast startup"); }
        };
        menu.Items.Add(startup);
        var help = new ToolStripMenuItem("Help");
        menu.Items.Add(help);
        help.DropDownItems.Add("User guide", null, delegate {
            OpenUtility("https://github.com/wadud-abbasi/WiredCast/wiki", "");
        });
        help.DropDownItems.Add("Open logs folder", null, delegate {
            var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                    "WiredCast", "Logs");
            OpenUtility(logs, "");
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Restart WiredCast", null, delegate {
            restartRequested = true;
            Quit();
        });
        menu.Items.Add("Exit WiredCast", null, delegate { Quit(); });
        icon = new NotifyIcon { Icon = Icon, Text = "WiredCast", ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += delegate { Present(); };
        VisibleChanged += delegate { if (!Visible) ShowUsbHint(IntPtr.Zero); };
        monitor.Tick += delegate { MonitorGroup(); };
        monitor.Start();
    }

    static void OpenUtility(string path, string args)
    {
        try { using (Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = true })) {} }
        catch (Exception e) { MessageBox.Show(e.Message, "WiredCast"); }
    }

    void InitializeSession(bool live)
    {
        if (initialized)
            return;
        initialized = true;
        SetProp(Handle, "WiredCast.KVM", (IntPtr)slot);
        SetProp(Handle, "WiredCast.Receiver", (IntPtr)slot);
        PublishVideoTier();
        FitPreview();
        if (!live)
            return;
        InitializeGroup();
        IntPtr usb = usbSurface.Handle, lan = lanSurface.Handle;
        worker = new Thread(delegate() { Run(usb, lan); }) { Name = "Receivers", IsBackground = true };
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += OnAddressChange;
        worker.Start();
        OpenKvm(true, true);
    }

    void InitializeGroup()
    {
        trayEnabled = slot == 1 || ScreenSession.Owner > 0;
        if (slot == 1)
        {
            primary = windows[1] = Handle;
            CreateTray();
        }
        else if (trayEnabled)
        {
            EnumWindows(delegate(IntPtr h, IntPtr unused) {
                if (BelongsTo(h, ScreenSession.Owner) && GetProp(h, "WiredCast.Receiver") == (IntPtr)1)
                    primary = h;
                return primary == IntPtr.Zero;
            }, IntPtr.Zero);
            parentPane = GetProp(primary, "WiredCast.Pane." + slot);
            if (!BelongsTo(parentPane, ScreenSession.Owner) || GetParent(parentPane) != primary)
                throw new InvalidOperationException("Invalid main menu host.");
            SetParent(Handle, parentPane);
            if (GetParent(Handle) != parentPane)
                throw new InvalidOperationException("Could not attach device pane.");
            ResizeEmbedded();
            SetProp(Handle, "WiredCast.Viewport", viewport.Handle);
            Show();
            ShowWindow(Handle, 4);
            if (!PostMessage(primary, RegisterDevice, (IntPtr)slot, Handle))
                throw new InvalidOperationException("Main receiver is no longer available.");
        }
    }

    void Quit()
    {
        quitting = true;
        Close();
    }
    void CloseGroup()
    {
        monitor.Stop();
        if (icon != null)
        {
            icon.Visible = false;
            icon.ContextMenuStrip.Dispose();
            icon.Dispose();
            icon = null;
            openRequest.Dispose();
        }
        foreach (var pair in windows)
            if (pair.Key != 1)
                PostMessage(pair.Value, ExitDevice, IntPtr.Zero, Handle);
    }

    void ObserveMirror(bool active)
    {
        if (active && !mirrored)
        {
            windowPending = popout == null;
            OpenKvm(true);
        }
        mirrored = active;
        ShowConnectedWindow();
    }

    // Present a live connection once. Closing the window is an explicit
    // request to keep watching in the main menu until the next connection.
    void ShowConnectedWindow()
    {
        if (!mirrored || !windowPending || !Enabled || reviewing || quitting || closing)
            return;
        windowPending = false;
        if (popout != null)
            return;
        // Preserve the current menu visibility, including tray-only startup.
        ToggleWindow();
    }

    void OpenKvm(bool automatic, bool standby = false)
    {
        try
        {
            if (automatic && !ScreenSession.StartOnMirror())
                return;
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "kvm", "KVM.exe");
            if (!File.Exists(path))
                throw new FileNotFoundException("Install the KVM companion included with WiredCast.");
            if (!automatic)
            {
                openingKvm = DateTime.UtcNow.AddMilliseconds(800);
                if (Embedded)
                    PostMessage(primary, OpeningSettings, (IntPtr)slot, Handle);
            }
            string args = "tray --screen " + slot + " --owner " + Process.GetCurrentProcess().Id +
                          (standby ? " --standby" : automatic ? " --on-mirror" : "");
            using (Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = false })) {}
        }
        catch (Exception e)
        {
            if (automatic)
                ConnectionLog.Write("KVM startup failed. " + e.Message);
            else
                MessageBox.Show(this, e.Message, "KVM");
        }
    }
}

// Keep the Run command registered. Explorer and Task Manager store its
// per-user enabled state separately. Leave unfamiliar policy records alone.
internal sealed class StartupEntry
{
    const string Name = "WiredCast";
    readonly string command, runPath, statePath;

    internal StartupEntry(string path, string root = @"Software\Microsoft\Windows\CurrentVersion")
    {
        command = "\"" + path + "\" --background";
        runPath = root + @"\Run";
        statePath = root + @"\Explorer\StartupApproved\Run";
    }

    static bool ReadState(RegistryKey key)
    {
        object value = key == null ? null : key.GetValue(Name);
        if (value == null)
            return true;
        var bytes = value as byte[];
        if (bytes == null || bytes.Length != 12 ||
            (BitConverter.ToInt32(bytes, 0) != 2 && BitConverter.ToInt32(bytes, 0) != 3))
            throw new InvalidOperationException("Manage this entry in Windows Startup apps.");
        return bytes[0] == 2;
    }

    // The fast sign-in task must honor the very same per-user setting as Explorer.
    internal bool AllowSignIn()
    {
        try { return Enabled; }
        catch (Exception) { return false; }
    }

    public bool Enabled
    {
        get
        {
            using (var run = Registry.CurrentUser.OpenSubKey(runPath))
            using (var state = Registry.CurrentUser.OpenSubKey(statePath))
                return run != null && String.Equals(run.GetValue(Name) as string, command,
                                                     StringComparison.OrdinalIgnoreCase) && ReadState(state);
        }
        set
        {
            using (var run = Registry.CurrentUser.CreateSubKey(runPath))
            using (var state = Registry.CurrentUser.CreateSubKey(statePath))
            {
                object current = run.GetValue(Name);
                if (current != null && !String.Equals(current as string, command, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("A different WiredCast startup entry already exists.");
                ReadState(state);
                var record = new byte[12];
                record[0] = value ? (byte)2 : (byte)3;
                if (!value)
                    BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(record, 4);
                state.SetValue(Name, record, RegistryValueKind.Binary);
                // Re-publish the same command so an open Startup apps view can refresh.
                run.SetValue(Name, command, RegistryValueKind.String);
            }
            if (Enabled != value)
                throw new InvalidOperationException("Windows could not update WiredCast in Startup apps.");
        }
    }
}
