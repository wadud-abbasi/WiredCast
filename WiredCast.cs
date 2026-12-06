using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal sealed class WiredCast : Form
{
    // USB Mirror v0.4.1 native controls from src/main.cpp.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr window, int id);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    static extern IntPtr SendText(IntPtr h, uint msg, UIntPtr size, StringBuilder buffer, uint flags, uint timeout, out UIntPtr result);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    static extern IntPtr Query(IntPtr h, uint msg, UIntPtr w, IntPtr l, uint flags, uint timeout, out UIntPtr result);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    readonly Label lan = new Label(), usb = new Label();
    readonly CheckBox automatic = new CheckBox { Text = "Connect automatically when one USB device is available", Checked = true, AutoSize = true };
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1500 };
    bool requested;
    string lanError, usbError;
    static string ReadControl(IntPtr handle)
    {
        var text = new StringBuilder(512);
        UIntPtr result;
        SendText(handle, 13, (UIntPtr)512, text, 2, 200, out result);
        return text.ToString();
    }
    static bool Running(string name) { return Process.GetProcessesByName(name).Length != 0; }
    static void Launch(string file)
    {
        if (!File.Exists(file)) throw new FileNotFoundException("Missing " + file);
        Process.Start(new ProcessStartInfo(file) { WorkingDirectory = Path.GetDirectoryName(file), UseShellExecute = true });
    }
    void StartLan()
    {
        lanError = null;
        try {
            if (!Running("uxplay") && !Running("uxplay-windows"))
                Launch(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"uxplay-windows\uxplay-windows.exe"));
        } catch (Exception ex) { lanError = ex.Message; }
    }
    void StartUsb()
    {
        usbError = null;
        try {
            if (!Running("AppleMobileDeviceProcess") && !Running("AppleMobileDeviceService") &&
                !IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == 27015))
                Process.Start("explorer.exe", @"shell:AppsFolder\AppleInc.AppleDevices_nzyj5cx40ttqa!App");
            if (FindWindow("USBMirror.Control.v1", null) == IntPtr.Zero)
                Launch(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "USBMirror-0.4.1-win-x64.exe"));
        } catch (Exception ex) { usbError = ex.Message; }
    }
    void RefreshStatus(bool manual)
    {
        lan.Text = lanError ?? (Running("uxplay") ? "AirPlay receiver running" : "Waiting for UxPlay") + Environment.NewLine +
            String.Join(", ", NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType == NetworkInterfaceType.Ethernet && n.GetIPProperties().GatewayAddresses.Count > 0)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => n.Name + "  " + a.Address)));
        IntPtr main = FindWindow("USBMirror.Control.v1", "USB Mirror");
        IntPtr button = GetDlgItem(main, 102);
        string action = ReadControl(button);
        UIntPtr count = UIntPtr.Zero;
        bool listed = main != IntPtr.Zero && Query(GetDlgItem(main, 100), 0x146, UIntPtr.Zero, IntPtr.Zero, 2, 200, out count) != IntPtr.Zero;
        if (!listed) { requested = false; usb.Text = usbError ?? "Waiting for USB Mirror"; return; }
        if (count == UIntPtr.Zero) requested = false;
        else if (action == "Disconnect" || action == "Cancel reconnect") requested = true;
        else if (action == "Connect" && IsWindowEnabled(button) &&
                 (manual || (count.ToUInt64() == 1 && automatic.Checked && !requested)))
            requested = PostMessage(main, 0x111, (IntPtr)102, button);
        usb.Text = ReadControl(GetDlgItem(main, 116));
        if (String.IsNullOrWhiteSpace(usb.Text)) usb.Text = count == UIntPtr.Zero ? "Waiting for a trusted iPad" : "USB Mirror: " + action;
    }
    WiredCast()
    {
        Text = "WiredCast"; Font = new Font("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(530, 293); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false;
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };
        Controls.Add(panel);
        foreach (var section in new[] { Tuple.Create("Ethernet AirPlay", lan), Tuple.Create("USB-C capture", usb) }) {
            panel.Controls.Add(new Label { Text = section.Item1, AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
            section.Item2.Size = new Size(490, 48); panel.Controls.Add(section.Item2);
        }
        panel.Controls.Add(automatic);
        var buttons = new FlowLayoutPanel { AutoSize = true }; panel.Controls.Add(buttons);
        var retry = new Button { Text = "Connect USB", AutoSize = true };
        retry.Click += delegate { StartUsb(); RefreshStatus(true); }; buttons.Controls.Add(retry);
        var airplay = new Button { Text = "Start AirPlay", AutoSize = true };
        airplay.Click += delegate { StartLan(); RefreshStatus(false); }; buttons.Controls.Add(airplay);
        Shown += delegate { StartLan(); StartUsb(); RefreshStatus(false); timer.Start(); };
        timer.Tick += delegate { RefreshStatus(false); };
        FormClosed += delegate { timer.Dispose(); };
    }
    [STAThread] static void Main()
    {
        bool first;
        using (var single = new Mutex(true, @"Local\WiredCast.Launcher", out first)) {
            if (!first) return;
            Application.EnableVisualStyles(); Application.Run(new WiredCast());
        }
    }
}
