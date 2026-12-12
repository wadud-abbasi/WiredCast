using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Threading.Tasks;

sealed class Arrangement : Panel
{
    internal Options Cfg;
    internal Screen Selected;
    internal Action Changed;
    Rectangle tablet;
    Point drag, origin;
    float scale;
    Screen[] screens;
    Rectangle Box(Rectangle r)
    {
        return new Rectangle(origin.X + (int)(r.X * scale), origin.Y + (int)(r.Y * scale),
                             (int)(r.Width * scale), (int)(r.Height * scale));
    }
    internal Arrangement()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(235, 241, 247);
        screens = Screen.AllScreens;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Selected == null)
            return;
        var layout = new Layout(Cfg, Selected.Bounds, screens.Select(s => s.Bounds).ToArray());
        var pad = layout.Tablet(Cfg.Width, Cfg.Height);
        var full = screens.Aggregate(pad, (rect, s) => Rectangle.Union(rect, s.Bounds));
        if (!Capture)
        {
            scale = Math.Min((Width - 30f) / full.Width, (Height - 30f) / full.Height);
            origin = new Point((int)((Width - full.Width * scale) / 2 - full.Left * scale),
                               (int)((Height - full.Height * scale) / 2 - full.Top * scale));
        }
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var s in screens)
        {
            var box = Box(s.Bounds);
            box.Inflate(-1, -1);
            e.Graphics.FillRectangle(s == Selected ? Brushes.SteelBlue : Brushes.SlateGray, box);
            var label = s.DeviceName.Replace(@"\\.\DISPLAY", "Display ") + "\n" + s.Bounds.Width + " × " +
                        s.Bounds.Height;
            TextRenderer.DrawText(e.Graphics, label, Font, box, Color.White,
                                  TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        tablet = Box(pad);
        e.Graphics.FillRectangle(Brushes.Teal, tablet);
        TextRenderer.DrawText(e.Graphics, "iPad", Font, tablet, Color.White,
                              TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (tablet.Contains(e.Location))
        {
            drag = new Point(e.X - tablet.Left, e.Y - tablet.Top);
            Capture = true;
        }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Cursor = Capture || tablet.Contains(e.Location) ? Cursors.SizeAll : Cursors.Default;
        if (!Capture || scale <= 0)
            return;
        double x = (e.X - drag.X - origin.X) / scale, y = (e.Y - drag.Y - origin.Y) / scale;
        double best = double.MaxValue;
        Screen nearest = Selected;
        Side side = Cfg.Edge;
        int offset = Cfg.Offset;
        foreach (var s in screens)
            foreach (Side edge in Enum.GetValues(typeof(Side)))
            {
                var temp = Cfg.Copy();
                temp.Edge = edge;
                bool vertical = edge == Side.Left || edge == Side.Right;
                var r = s.Bounds;
                double f = vertical ? (y - r.Top) / r.Height : (x - r.Left) / r.Width;
                temp.Offset = Math.Max(1 - Cfg.Span, Math.Min(99, (int)Math.Round(f * 100)));
                var test = new Layout(temp, r, new Rectangle[0]).Tablet(Cfg.Width, Cfg.Height);
                if (screens.Any(m => m.Bounds.IntersectsWith(test)))
                    continue;
                double score = Math.Pow(x - test.Left, 2) + Math.Pow(y - test.Top, 2);
                if (score < best)
                {
                    best = score;
                    nearest = s;
                    side = edge;
                    offset = temp.Offset;
                }
            }
        Selected = nearest;
        Cfg.Display = nearest.DeviceName;
        Cfg.Edge = side;
        Cfg.Offset = offset;
        Changed();
        Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        Capture = false;
        Invalidate();
    }
}

sealed class Tray : Form
{
    readonly Options cfg;
    Process receiver;
    Mutex deviceLease, clipboardLease;

    internal static Mutex Reserve(string key, string error)
    {
        bool created;
        var mutex = new Mutex(false, @"Local\WiredCast.Control." + key, out created);
        if (created)
            return mutex;
        mutex.Dispose();
        throw new IOException(error);
    }
    void ReserveInput()
    {
        if (!Options.Apple(cfg.Input))
            return;
        deviceLease = Reserve(
            "Device." + cfg.Device,
            "This iPad is already controlled in another window. Stop that session or select another iPad.");
        if (cfg.ClipboardDevice != "")
            clipboardLease = Reserve(
                "Clipboard",
                "Another iPad is using Universal Clipboard. Turn sharing off here or stop the other session.");
    }
    void ReleaseInput(Worker previous)
    {
        var deviceLock = deviceLease;
        var clipboardLock = clipboardLease;
        deviceLease = clipboardLease = null;
        Action release = delegate
        {
            if (previous != null)
                previous.Join(Timeout.Infinite);
            if (clipboardLock != null)
                clipboardLock.Dispose();
            if (deviceLock != null)
                deviceLock.Dispose();
        };
        if (previous == null || previous.Join(100))
            release();
        else
            ThreadPool.QueueUserWorkItem(delegate { release(); });
    }
    readonly NotifyIcon icon = new NotifyIcon();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 220 };
    readonly ComboBox target = Choice(260), backend = Choice(180), device = Choice(210), monitor = Choice(185),
                      side = Choice(100), rate = Choice(95), escape = Choice(95);
    readonly NumericUpDown offset = Number(-199, 99), span = Number(10, 200), resistance = Number(0, 500),
                           speed = Number(1, 80);
    readonly CheckBox invert = Check("Invert scrolling"), command = Check("Swap Ctrl and Command"),
                      reconnect = Check("Reconnect automatically"), startup = Check("Open at sign-in");
    readonly TextBox port = new TextBox { Width = 90 };
    readonly CheckBox clipboard = Check("Universal Clipboard    ·    Share text, images and files");
    readonly CheckBox pasteMedia = Check("Paste dropped photos and videos into the open iPad app");
    readonly ComboBox folders = Choice(290);
    readonly Button findFolders = Button("Find apps");
    DropServer drops;
    sealed class Folder
    {
        public string Bundle = "", Name = "Clipboard only";
        public override string ToString()
        {
            return Name;
        }
    }
    void ResetFolders()
    {
        folders.Items.Clear();
        folders.Items.Add(new Folder());
        if (device.Text == cfg.Device && !String.IsNullOrEmpty(cfg.DropBundle))
            folders.Items.Add(new Folder { Bundle = cfg.DropBundle, Name = cfg.DropApp });
        folders.SelectedIndex = folders.Items.Count - 1;
    }
    async Task FindFolders()
    {
        if (worker != null || !Options.Apple((Backend)backend.SelectedIndex) || device.SelectedIndex < 0)
            return;
        var id = device.Text;
        var flag = Options.RouteFlag((Backend)backend.SelectedIndex);
        findFolders.Enabled = false;
        findFolders.Text = "Checking…";
        try
        {
            var output = await Task.Run(() => RunTool("destinations --device " + id + " " + flag));
            if (device.Text != id || worker != null)
                return;
            var line = output.Split('\n').FirstOrDefault(s => s.StartsWith("APPS "));
            if (line == null)
                throw new IOException("Unlock the selected iPad and try again.");
            var available =
                new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Deserialize<System.Collections.Generic.Dictionary<string, string>>(line.Substring(5));
            folders.Items.Clear();
            folders.Items.Add(new Folder());
            folders.SelectedIndex = 0;
            foreach (var app in available.OrderBy(x => x.Value))
            {
                var option = new Folder { Bundle = app.Key, Name = app.Value };
                folders.Items.Add(option);
                if (id == cfg.Device && app.Key == cfg.DropBundle)
                    folders.SelectedItem = option;
            }
            if (available.Count == 0)
                MessageBox.Show(this, "No compatible file-sharing apps. Use Clipboard only.",
                                "Document destination");
            else
                folders.DroppedDown = true;
        }
        catch (Exception e)
        {
            MessageBox.Show(this, e.Message, "Document destination");
        }
        finally
        {
            findFolders.Enabled = true;
            findFolders.Text = "Find apps";
        }
    }
    Task<string> SendDrop(string[] paths)
    {
        var active = worker;
        return active == null ? Task.FromResult("Start iPadKVM control") : active.Drop(paths);
    }
    readonly NumericUpDown wheelStep = Number(1, 40);
    readonly Label status =
        new Label { AutoSize = false, Dock = DockStyle.Top, Height = 58, Padding = new Padding(12, 8, 0, 0) };
    readonly Label latency =
        new Label { Dock = DockStyle.Bottom, Height = 32, Padding = new Padding(14, 4, 0, 0) };
    readonly Button start = Button("Start control"), stop = Button("Stop"), discover = Button("Discover"),
                    rotate = Button("Rotate");
    readonly Arrangement board = new Arrangement();
    readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
    readonly TextBox results = new TextBox { ReadOnly = true, Multiline = true,
                                             ScrollBars = ScrollBars.Vertical, Width = 650, Height = 166 };
    Worker worker;
    volatile CaptureInput capture;
    Thread thread;
    volatile bool reading;
    bool changing, exit, wasRemote;
    static ComboBox Choice(int w)
    {
        return new ComboBox { Width = w, DropDownStyle = ComboBoxStyle.DropDownList };
    }
    static Button Button(string name)
    {
        return new Button { Text = name, Height = 33, AutoSize = true, Padding = new Padding(6, 0, 6, 0) };
    }
    static CheckBox Check(string name)
    {
        return new CheckBox { Text = name, AutoSize = true };
    }
    static NumericUpDown Number(int min, int max)
    {
        return new NumericUpDown { Width = 70, Minimum = min, Maximum = max };
    }
    static Label Caption(string text)
    {
        return new Label { Text = text, AutoSize = true, Padding = new Padding(0, 5, 2, 0) };
    }
    static FlowLayoutPanel Row(params Control[] controls)
    {
        var row =
            new FlowLayoutPanel { Width = 680, Height = 41, WrapContents = false, Margin = Padding.Empty };
        row.Controls.AddRange(controls);
        return row;
    }
    FlowLayoutPanel Tab(string name)
    {
        var page = new TabPage(name) { BackColor = Color.White };
        tabs.TabPages.Add(page);
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                                          WrapContents = false, AutoScroll = true, Padding = new Padding(12) };
        page.Controls.Add(panel);
        return panel;
    }
    void Sync()
    {
        changing = true;
        monitor.SelectedItem = cfg.Display;
        side.SelectedIndex = (int)cfg.Edge;
        offset.Value = cfg.Offset;
        span.Value = cfg.Span;
        changing = false;
        board.Invalidate();
    }
    void UpdateLayout(object sender, EventArgs args)
    {
        if (changing || monitor.SelectedIndex < 0 || side.SelectedIndex < 0)
            return;
        cfg.Display = monitor.Text;
        cfg.Edge = (Side)side.SelectedIndex;
        cfg.Span = (int)span.Value;
        cfg.Offset = Math.Max(1 - cfg.Span, (int)offset.Value);
        board.Selected = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == cfg.Display);
        Sync();
    }
    Tray(bool auto) : this(auto, Options.Load(), true) {}
    internal Tray(bool auto, Options initial, bool startServices)
    {
        cfg = initial;
        if (ScreenSession.Extra && ScreenSession.Owner > 0)
            receiver = Process.GetProcessById(ScreenSession.Owner);
        Text = ScreenSession.ControllerTitle;
        Font = new Font("Segoe UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(756, 638);
        MinimumSize = new Size(740, 600);
        StartPosition = FormStartPosition.CenterScreen;
        var screens = Screen.AllScreens;
        board.Selected = screens.FirstOrDefault(s => s.DeviceName == cfg.Display) ??
                         screens.OrderBy(s => s.Bounds.Left).First();
        cfg.Display = board.Selected.DeviceName;
        board.Cfg = cfg;
        board.Width = 650;
        board.Height = 205;
        board.Changed = Sync;
        var top = Row(Caption("Control mode"), target, Caption("Input link"), backend);
        top.Dock = DockStyle.Top;
        top.Height = 50;
        top.Padding = new Padding(10, 6, 0, 0);
        target.Items.AddRange(new[] { "WiredCast preview", "Physical iPad edge" });
        target.SelectedIndex = ScreenSession.Extra || cfg.PreviewMode ? 0 : 1;
        target.Enabled = !ScreenSession.Extra;
        startup.Visible = !ScreenSession.Extra;
        backend.Items.AddRange(
            new[] { "USB cable", "Paired LAN", "Wired HID bridge", "Mock (tests only)", "Auto (USB first)" });
        backend.SelectedIndex = (int)cfg.Input;
        var general = Tab("Connection");
        var hint = new Label { Width = 645, Height = 72, Padding = new Padding(0, 8, 4, 0) };
        Action hintText = delegate
        {
            hint.Text = target.SelectedIndex == 0
                ? "1. Choose the trusted iPad shown in this window.\r\n" +
                  "2. Start control, then click the preview window and move over the picture.\r\n" +
                  "3. Move off the picture to return to Windows."
                : "1. Open Layout and place the iPad next to a Windows display.\r\n" +
                  "2. Start control and push the pointer through the shared edge.\r\n" +
                  "3. Cross the same edge in reverse to return to Windows.";
        };
        target.SelectedIndexChanged += delegate
        {
            hintText();
        };
        hintText();
        general.Controls.Add(hint);
        device.Name = "devices";
        clipboard.Name = "clipboard";
        var portLabel = Caption("Bridge port");
        general.Controls.Add(Row(Caption("Trusted iPad"), device, discover, portLabel, port));
        Action showPort = delegate
        {
            portLabel.Visible = port.Visible = backend.SelectedIndex == (int)Backend.Serial;
        };
        backend.SelectedIndexChanged += delegate
        {
            showPort();
        };
        showPort();
        port.Text = cfg.Port;
        rate.Items.AddRange(new[] { "125", "250", "500" });
        rate.SelectedItem = cfg.Rate.ToString();
        escape.Items.AddRange(new[] { "Esc", "F12" });
        escape.SelectedIndex = cfg.Escape == 27 ? 0 : 1;
        general.Controls.Add(Row(Caption("Motion rate (Hz)"), rate,
                                 Caption("Emergency release    Ctrl + Alt + Shift +"), escape));
        command.Checked = cfg.Command;
        invert.Checked = cfg.Invert;
        reconnect.Checked = cfg.Reconnect;
        startup.Checked = cfg.Startup;
        wheelStep.Value = cfg.WheelStep;
        general.Controls.Add(Row(command, invert, Caption("Scroll speed"), wheelStep));
        general.Controls.Add(Row(reconnect, startup));
        general.Controls.Add(
            new Label { Text =
                            "Auto uses USB first, then the same iPad over a paired network connection. " +
                            "Enable automatic reconnect to switch links. Start control saves these settings.",
                        Width = 644, Height = 65 });
        var sharing = Tab("Clipboard");
        sharing.Controls.Add(Row(clipboard));
        sharing.Controls.Add(
            new Label { Width = 640, Height = 82,
                        Text = "Only one iPad can share the Windows clipboard at a time. New copies replace " +
                               "the other clipboard even when another window is active. Stop control before " +
                               "copying sensitive information." });
        sharing.Controls.Add(Row(Caption("Save dropped documents"), folders, findFolders));
        sharing.Controls.Add(Row(pasteMedia));
        sharing.Controls.Add(
            new Label { Width = 640, Height = 104,
                        Text =
                            "1. Drag up to 32 files (32 MiB total) onto the picture.\r\n" +
                            "2. Paste in Files or choose an app above to save documents by name.\r\n" +
                            "3. To bring files back, copy in Files or Photos, then drag the button below into Explorer." });
        ResetFolders();
        pasteMedia.Checked = cfg.PasteMedia;
        findFolders.Click += async delegate
        {
            await FindFolders();
        };
        Action updateClipboard = delegate
        {
            clipboard.Enabled = Options.Apple((Backend)backend.SelectedIndex) && device.SelectedIndex >= 0;
            clipboard.Checked = clipboard.Enabled && device.Text != "" && cfg.ClipboardDevice == device.Text;
        };
        device.SelectedIndexChanged += delegate
        {
            updateClipboard();
            ResetFolders();
        };
        backend.SelectedIndexChanged += delegate
        {
            updateClipboard();
        };
        updateClipboard();
        var layout = Tab("Layout");
        monitor.Items.AddRange(screens.Select(s => s.DeviceName).ToArray());
        side.Items.AddRange(Enum.GetNames(typeof(Side)));
        layout.Controls.Add(
            Caption("1. Drag the teal iPad beside the monitor where you want the pointer to cross."));
        layout.Controls.Add(board);
        layout.Controls.Add(Row(monitor, side, Caption("Start %"), offset, Caption("Length %"), span, rotate));
        resistance.Value = cfg.Resistance;
        speed.DecimalPlaces = 1;
        speed.Minimum = .1m;
        speed.Maximum = 8;
        speed.Increment = .1m;
        speed.Value = (decimal)cfg.Speed;
        layout.Controls.Add(
            Row(Caption("Edge resistance (counts)"), resistance, Caption("Speed (pixels/count)"), speed));
        Sync();
        monitor.SelectedIndexChanged += UpdateLayout;
        side.SelectedIndexChanged += UpdateLayout;
        offset.ValueChanged += UpdateLayout;
        span.ValueChanged += UpdateLayout;
        rotate.Click += delegate
        {
            int n = cfg.Width;
            cfg.Width = cfg.Height;
            cfg.Height = n;
            board.Invalidate();
        };
        layout.Controls.Add(new Label {
            Width = 640, Height = 70,
            Text = "2. Adjust Start and Length to position the shared edge on the monitor.\r\n" +
                   "3. Increase resistance if the pointer crosses accidentally.\r\n" +
                   "4. Select Physical iPad edge above, then choose Start control."
        });
        var diag = Tab("Diagnostics");
        Button probe = Button("Check connection"), pointer = Button("Test pointer"),
               pair = Button("Pair LAN over USB");
        diag.Controls.Add(new Label {
            Width = 640, Height = 60,
            Text = "Stop control before testing. Check connection lists available Apple services. Pair LAN " +
                   "over USB authorizes this PC to control the selected iPad on your local network."
        });
        var setup = Button("Set up input…");
        var reveal = Button("Show Developer Mode…");
        var mount = Button("Mount image…");
        diag.Controls.Add(Row(setup, reveal, mount));
        setup.Click += async delegate
        {
            await SetupInput();
        };
        reveal.Click += async delegate
        {
            if (MessageBox.Show(this,
                                "Ask the selected USB iPad to show Developer Mode under Privacy & Security? " +
                                "You choose whether to enable it on the device.",
                                "Developer Mode", MessageBoxButtons.YesNo) == DialogResult.Yes)
                await Diagnostic("reveal-setting");
        };
        mount.Click += async delegate
        {
            if (MessageBox.Show(
                    this,
                    "Download the signed developer image and request a signing ticket from Apple? This " +
                    "shares the USB iPad’s personalization identifiers and nonce with Apple.",
                    "Mount developer image", MessageBoxButtons.YesNo) == DialogResult.Yes)
                await Diagnostic("mount-ddi");
        };
        diag.Controls.Add(Row(probe, pointer, pair));
        diag.Controls.Add(results);
        diag.Controls.Add(
            Caption("The pointer test moves across the screen center. It sends no touch or click."));
        probe.Click += async delegate
        {
            await Diagnostic("probe");
        };
        pointer.Click += async delegate
        {
            await Diagnostic("test-pointer");
        };
        pair.Click += async delegate
        {
            if (MessageBox.Show(this, "Authorize this PC for LAN control of the selected USB iPad?",
                                "Pair for LAN", MessageBoxButtons.YesNo) == DialogResult.Yes)
                await Diagnostic("pair-lan");
        };
        discover.Click += async delegate
        {
            await Discover();
        };
        backend.SelectedIndexChanged += async delegate
        {
            await Discover();
        };
        var hide = Button("Minimize to tray");
        var buttons = Row(start, stop, hide, new FileShelf(SendDrop));
        buttons.Dock = DockStyle.Bottom;
        buttons.Height = 52;
        buttons.Padding = new Padding(10, 4, 0, 0);
        Controls.Add(tabs);
        Controls.Add(top);
        Controls.Add(status);
        Controls.Add(latency);
        Controls.Add(buttons);
        status.Text = "Control is off    ·    Select a trusted iPad, then choose Start control.";
        stop.Enabled = false;
        hide.Click += delegate
        {
            Hide();
        };
        start.Click += delegate
        {
            BeginControl();
        };
        stop.Click += delegate
        {
            EndControl();
        };
        if (!startServices)
            return;
        icon.Icon = SystemIcons.Application;
        icon.Text = ScreenSession.Title + " · Windows";
        icon.Visible = true;
        icon.DoubleClick += delegate
        {
            Reveal();
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open iPadKVM", null, delegate { Reveal(); });
        menu.Items.Add("Stop input", null, delegate { EndControl(); });
        menu.Items.Add("Exit", null, delegate {
            exit = true;
            Close();
        });
        icon.ContextMenuStrip = menu;
        timer.Tick += delegate
        {
            if (receiver != null && receiver.HasExited)
            {
                exit = true;
                Close();
                return;
            }
            RefreshState();
        };
        timer.Start();
        Shown += async delegate
        {
            string selected = cfg.Device;
            await Discover();
            if (auto && worker == null && selected != "" && selected == device.Text && Options.Apple(cfg.Input))
                BeginControl();
        };
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (!exit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            if (drops != null)
                drops.Dispose();
            EndControl();
            timer.Stop();
            icon.Visible = false;
            icon.Dispose();
        };
    }
    void Reveal()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }
    const int ShowSettings = 0x8000 + 127;
    protected override void WndProc(ref Message message)
    {
        if (message.Msg == ShowSettings)
        {
            Reveal();
            return;
        }
        base.WndProc(ref message);
    }
    static string RunTool(string args)
    {
        var si = new ProcessStartInfo(Path.Combine(Program.Here, "ipadbridge.exe"),
                                      args) { CreateNoWindow = true, UseShellExecute = false,
                                              RedirectStandardOutput = true, RedirectStandardError = true };
        using (var proc = Process.Start(si))
        {
            var read = proc.StandardOutput.ReadToEndAsync();
            var errors = proc.StandardError.ReadToEndAsync();
            proc.WaitForExit();
            return read.Result + errors.Result;
        }
    }
    async Task SetupInput()
    {
        if (MessageBox.Show(this,
                            "Download the Python input runtime and Apple connection tools for this Windows " +
                            "account? This may take several minutes. No iPad settings will change.",
                            "Set up input", MessageBoxButtons.YesNo) != DialogResult.Yes)
            return;
        start.Enabled = backend.Enabled = tabs.Enabled = false;
        status.Text = "Preparing input tools. Keep this window open until setup finishes.";
        results.Text = "Downloading and checking dependencies…";
        try
        {
            var info = new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -ExecutionPolicy RemoteSigned -File \"" +
                    Path.Combine(Program.Here, "Setup-Transport.ps1") +
                    "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                              RedirectStandardError = true };
            using (var proc = Process.Start(info))
            {
                var log = proc.StandardOutput.ReadToEndAsync();
                var errors = proc.StandardError.ReadToEndAsync();
                await Task.Run(() => proc.WaitForExit());
                await Task.WhenAll(log, errors);
                if (proc.ExitCode != 0)
                    throw new IOException(errors.Result);
            }
            status.Text = "Input tools ready. Connect the iPad by USB and trust this PC.";
            await Discover();
        }
        catch (Exception e)
        {
            status.Text = "Setup could not finish. Review the details below and try again.";
            results.Text = e.Message;
        }
        finally
        {
            start.Enabled = backend.Enabled = tabs.Enabled = true;
        }
    }
    async Task Discover()
    {
        int index = backend.SelectedIndex;
        var mode = (Backend)index;
        port.Enabled = mode == Backend.Serial;
        device.Items.Clear();
        device.Enabled = Options.Apple(mode);
        if (!Options.Apple(mode))
        {
            discover.Enabled = false;
            return;
        }
        discover.Enabled = true;
        if (!File.Exists(Path.Combine(Program.Root, "runtime", "Scripts", "python.exe")))
        {
            status.Text =
                "First use    ·    Open Diagnostics and choose Set up input to install the connection tools.";
            return;
        }
        discover.Enabled = false;
        try
        {
            string output = await Task.Run(() => RunTool("list-devices " + Options.RouteFlag(mode)));
            if (backend.SelectedIndex != index)
                return;
            foreach (string s in output.Split('\n'))
            {
                if ((mode != Backend.LAN && s.StartsWith("USB ")) ||
                    (mode != Backend.USB && s.StartsWith("LAN ")))
                {
                    var id = s.Substring(4).Trim();
                    if (!device.Items.Contains(id))
                        device.Items.Add(id);
                }
            }
            if (device.Items.Contains(cfg.Device))
                device.SelectedItem = cfg.Device;
            else if (device.Items.Count == 1 && !ScreenSession.Extra && cfg.Device == "")
                device.SelectedIndex = 0;
            if (device.Items.Count == 0)
                status.Text = "Windows    ·    No matching iPad. Check Diagnostics.";
            if (device.Items.Count > 0)
            {
                status.Text = "Control is off    ·    Check the device code before starting control.";
                results.Text = "Available device codes" + Environment.NewLine + output.Trim();
            }
            else
                results.Text = output.Trim().Length == 0
                                   ? "Connect an unlocked iPad, trust this PC and select Discover."
                                   : output.Trim();
        }
        catch (Exception e)
        {
            status.Text = e.Message;
        }
        finally
        {
            discover.Enabled = true;
        }
    }
    internal static string DiagnosticSummary(string report)
    {
        var lines = report.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var visible =
            lines
                .Where(line => line.StartsWith("USB ") || line.StartsWith("RemotePairing ") ||
                               line.StartsWith("Developer Mode ") || line.StartsWith("ROUTE ") ||
                               line.StartsWith("Unlocked ") || line.StartsWith("ERROR ") ||
                               line.StartsWith("Requested ") || line.StartsWith("Mount request") ||
                               line.StartsWith("UniversalHID absent") || line.StartsWith("LAN record"))
                .Select(line => line.Replace("ROUTE ", "Control link    ")
                                    .Replace("ERROR ", "Action needed    ")
                                    .Replace("Unlocked ", "Display ready    ")
                                    .Replace("Developer Mode True", "Developer Mode    On")
                                    .Replace("Developer Mode False", "Developer Mode    Off"))
                .Distinct()
                .ToList();
        if (lines.Any(line => line.StartsWith("Unlocked ")))
            visible.Add("Keyboard and pointer services are available.");
        return visible.Count > 0 ? String.Join(Environment.NewLine, visible) : report.Trim();
    }

    async Task Diagnostic(string cmd)
    {
        if (worker != null || !Options.Apple((Backend)backend.SelectedIndex) || device.SelectedIndex < 0)
        {
            results.Text = "Stop input and select a trusted iPad on Connection.";
            return;
        }
        bool usb = cmd == "pair-lan" || cmd == "reveal-setting" || cmd == "mount-ddi";
        string args = cmd + " --device " + device.Text +
                      (usb ? "" : " " + Options.RouteFlag((Backend)backend.SelectedIndex)) +
                      (cmd == "test-pointer" ? " --dx 500"
                       : cmd == "mount-ddi"  ? " --apple-signing"
                                             : "");
        results.Text = "Checking iPad…";
        tabs.Enabled = start.Enabled = backend.Enabled = false;
        try
        {
            string report = await Task.Run(() => RunTool(args));
            results.Text = DiagnosticSummary(report);
        }
        catch (Exception e)
        {
            results.Text = e.Message;
        }
        finally
        {
            tabs.Enabled = start.Enabled = backend.Enabled = true;
        }
    }
    void BeginControl()
    {
        if (worker != null)
            return;
        try
        {
            if (Options.Apple((Backend)backend.SelectedIndex) && device.SelectedIndex < 0)
                throw new IOException("Select a trusted iPad first.");
            cfg.Input = (Backend)backend.SelectedIndex;
            cfg.Device = device.Text;
            cfg.Port = port.Text.ToUpperInvariant();
            cfg.ClipboardDevice = clipboard.Enabled && clipboard.Checked ? cfg.Device : "";
            var folder = folders.SelectedItem as Folder ?? new Folder();
            cfg.DropBundle = folder.Bundle;
            cfg.DropApp = folder.Name;
            cfg.PasteMedia = pasteMedia.Checked;
            cfg.PreviewMode = target.SelectedIndex == 0;
            cfg.Invert = invert.Checked;
            cfg.Command = command.Checked;
            cfg.WheelStep = (int)wheelStep.Value;
            cfg.Reconnect = reconnect.Checked;
            cfg.Startup = startup.Checked;
            cfg.Escape = escape.SelectedIndex == 0 ? 27 : 123;
            cfg.Resistance = (int)resistance.Value;
            cfg.Speed = (double)speed.Value;
            cfg.Rate = int.Parse(rate.Text);
            if (board.Selected == null)
                throw new IOException("Refresh monitor selection");
            ReserveInput();
            cfg.Save();
            if (!ScreenSession.Extra)
                using (var run =
                           Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (cfg.Startup)
                        run.SetValue("WiredCast.iPadKVM", "\"" + Application.ExecutablePath + "\" tray");
                    else
                        run.DeleteValue("WiredCast.iPadKVM", false);
                }
            var o = cfg.Copy();
            worker = new Worker(o);
            if (drops == null)
                drops = new DropServer(SendDrop);
            var layout =
                new Layout(o, board.Selected.Bounds, Screen.AllScreens.Select(s => s.Bounds).ToArray());
            var link = worker;
            thread = new Thread(delegate() {
                var engine = new CaptureInput(o, link, layout);
                capture = engine;
                engine.Run();
            }) { IsBackground = true, Name = "iPadKVM capture" };
            thread.SetApartmentState(ApartmentState.STA);
            worker.Start();
            thread.Start();
            tabs.Enabled = target.Enabled = backend.Enabled = start.Enabled = false;
            stop.Enabled = true;
        }
        catch (Exception e)
        {
            EndControl();
            status.Text = e.Message;
        }
    }
    void EndControl()
    {
        if (worker == null)
        {
            ReleaseInput(null);
            return;
        }
        if (capture != null)
            capture.StopRequested = true;
        worker.Stop();
        if (thread != null && thread.IsAlive)
            thread.Join(500);
        var old = worker;
        if (exit)
            old.Join(2200);
        ReleaseInput(old);
        capture = null;
        worker = null;
        thread = null;
        tabs.Enabled = backend.Enabled = start.Enabled = true;
        target.Enabled = !ScreenSession.Extra;
        stop.Enabled = false;
        status.Text = "Control is off    ·    Select a trusted iPad, then choose Start control.";
        UpdateIcon(false);
    }
    void UpdateIcon(bool remote)
    {
        if (wasRemote == remote)
            return;
        wasRemote = remote;
        icon.Text = ScreenSession.Title + (remote ? " · iPad" : " · Windows");
        icon.Icon = remote ? SystemIcons.Information : SystemIcons.Application;
    }
    void RefreshState()
    {
        var engine = capture;
        if (worker == null || engine == null)
            return;
        if (!thread.IsAlive)
        {
            var reason = engine.Problem;
            EndControl();
            status.Text = "Windows    ·    " + reason;
            return;
        }
        if (cfg.PreviewMode && !reading)
        {
            reading = true;
            ThreadPool.QueueUserWorkItem(delegate {
                try
                {
                    engine.Video = Preview.Read(engine.Video);
                }
                catch (Exception)
                {
                    engine.Video = null;
                }
                finally
                {
                    reading = false;
                }
            });
        }
        if (worker.Online && (cfg.Width != worker.Width || cfg.Height != worker.Height))
        {
            cfg.Width = worker.Width;
            cfg.Height = worker.Height;
            board.Invalidate();
        }
        UpdateIcon(engine.Remote);
        var v = engine.Video;
        string mode = cfg.PreviewMode ? (v == null  ? "Waiting for live preview"
                                         : !v.Fresh ? "Idle preview · move over the picture"
                                                    : v.Mode + "  " + v.Width + " × " + v.Height)
                                      : "Physical edge";
        status.Text =
            (engine.Remote ? "iPad" : "Windows") + "    ·    " + mode + Environment.NewLine + worker.Status;
        latency.Text = worker.Stats.ToString();
    }
    internal static void Run(bool auto)
    {
        bool first;
        using (var mutex = new Mutex(true, @"Local\WiredCast.iPadKVM" + ScreenSession.Suffix, out first))
        {
            if (!first)
            {
                var handle = FindWindow(null, ScreenSession.ControllerTitle);
                if (handle != IntPtr.Zero)
                {
                    ShowWindow(handle, 9);
                    PostMessage(handle, ShowSettings, IntPtr.Zero, IntPtr.Zero);
                    SetForegroundWindow(handle);
                }
                return;
            }
            Application.EnableVisualStyles();
            using (var form = new Tray(auto)) Application.Run(form);
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",
                                              CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string name);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr h, int cmd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr h);
}
