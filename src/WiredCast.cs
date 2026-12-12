using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;

internal sealed class WiredCast : Form
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetProp(IntPtr handle, string key, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetProp(IntPtr handle, string key);
    readonly FileShelf shelf = new FileShelf();
    static bool InPicture(Panel panel, Point cursor)
    {
        if (!panel.Visible || !panel.IsHandleCreated || GetProp(panel.Handle, "WiredCast.Mode") == IntPtr.Zero)
            return false;
        int w = (int)GetProp(panel.Handle, "WiredCast.Width"),
            h = (int)GetProp(panel.Handle, "WiredCast.Height");
        if (w <= 0 || h <= 0)
            return false;
        var box = panel.ClientRectangle;
        double scale = Math.Min(box.Width / (double)w, box.Height / (double)h);
        var size = new Size((int)Math.Round(scale * w), (int)Math.Round(scale * h));
        return new Rectangle(new Point((box.Width - size.Width) / 2, (box.Height - size.Height) / 2), size)
            .Contains(panel.PointToClient(cursor));
    }
    string MirroringSteps()
    {
        return "Connect your iPad\r\n\r\n1. Open Control Center on the iPad.\r\n" +
               "2. Tap Screen Mirroring.\r\n3. Select " + ScreenSession.ReceiverName(settings.Options.Name) +
               ".";
    }

    void PublishInputSurface(Panel panel, int mode, Receiver receiver)
    {
        if (!panel.IsHandleCreated)
            return;
        var h = panel.Handle;
        SetProp(h, "WiredCast.Mode", IntPtr.Zero);
        var waiting = panel.Controls[0];
        waiting.Visible = receiver == null || !receiver.Active;
        if (waiting.Visible)
        {
            waiting.Text = mode == 2 ? "Direct USB capture\r\n\r\n1. Connect and unlock the iPad.\r\n2. " +
                                           "Trust this PC on the iPad."
                                     : MirroringSteps();
        }
        if (receiver == null || !receiver.Active)
            return;
        SetProp(h, "WiredCast.Width", (IntPtr)receiver.PictureWidth);
        SetProp(h, "WiredCast.Height", (IntPtr)receiver.PictureHeight);
        SetProp(h, "WiredCast.Frames", (IntPtr)(long)receiver.PictureFrames);
        SetProp(h, "WiredCast.Mode", (IntPtr)mode);
    }
    readonly TabControl views = new TabControl();
    readonly Panel viewport = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
    readonly FlowLayoutPanel bar =
        new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 54, Padding = new Padding(6),
                              WrapContents = false, AutoScroll = true };
    readonly Panel line = new Panel { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(7, 0, 0, 0) };
    readonly Button detach = new Button { Text = "Open preview window", AutoSize = true };
    readonly Button add = new Button { Text = "Add iPad…", AutoSize = true };
    readonly Label placeholder =
        new Label { Dock = DockStyle.Fill, ForeColor = Color.White, BackColor = Color.FromArgb(29, 36, 46),
                    TextAlign = ContentAlignment.MiddleCenter, Visible = false };
    readonly System.Collections.Generic.Dictionary<int, Process> children =
        new System.Collections.Generic.Dictionary<int, Process>();
    Form popout;

    void FitPreview()
    {
        if (ScreenSession.Extra)
            FitPicture(viewport.ClientSize);
        else
            views.Bounds = viewport.ClientRectangle;
    }

    void OpenPreview()
    {
        if (popout != null)
        {
            popout.Close();
            return;
        }
        var window =
            new Form { Text = ScreenSession.ReceiverName(settings.Options.Name) + "  ·  Live preview",
                       ClientSize = new Size(900, 625), MinimumSize = new Size(320, 240),
                       BackColor = Color.Black, StartPosition = FormStartPosition.CenterScreen };
        popout = window;
        window.FormClosing += delegate
        {
            // Reparent the same rendering HWND before the form is disposed.
            // The decoder and the USB sharing owner remain alive throughout.
            viewport.Controls.Add(views);
            placeholder.Visible = false;
            detach.Text = "Open preview window";
            popout = null;
            FitPreview();
        };
        window.Resize += delegate
        {
            if (popout != null)
                FitPicture(window.ClientSize);
        };
        window.Show();
        SetProp(window.Handle, "WiredCast.KVM", (IntPtr)ScreenSession.Number);
        window.Controls.Add(views);
        FitPicture(window.ClientSize);
        placeholder.Text =
            "Preview opened in a separate window.\r\nClose it or select Return preview to bring it back.";
        placeholder.Visible = true;
        detach.Text = "Return preview";
        window.Activate();
    }
    void FitPicture(Size area)
    {
        var page = views.DisplayRectangle;
        views.Bounds = new Rectangle(-page.X, -page.Y, area.Width + views.Width - page.Width,
                                     area.Height + views.Height - page.Height);
    }

    void AddReceiver()
    {
        for (int number = 2; number <= ScreenSession.Limit; number++)
        {
            Process previous;
            if (children.TryGetValue(number, out previous))
            {
                if (!previous.HasExited)
                    continue;
                previous.Dispose();
                children.Remove(number);
            }
            try
            {
                children[number] = Process.Start(
                    new ProcessStartInfo(Application.ExecutablePath,
                                         "--screen " + number + " --owner " +
                                             Process.GetCurrentProcess().Id) { UseShellExecute = false });
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, "Add iPad");
            }
            return;
        }
        MessageBox.Show(this,
                        "Close a preview before adding another iPad. Up to eight receivers can run at once.",
                        "Add iPad");
    }

    readonly Panel usbSurface = new Panel { BackColor = Color.Black, Dock = DockStyle.Fill };
    readonly Panel lanSurface = new Panel { BackColor = Color.Black, Dock = DockStyle.Fill };
    readonly Label status = new Label { AutoSize = true, Padding = new Padding(4, 8, 4, 0) };
    readonly ComboBox devices = new ComboBox { Width = 170, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CheckBox enableUsb = new CheckBox { Text = "USB capture", Checked = true, AutoSize = true,
                                                 Padding = new Padding(2, 5, 4, 0) };
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    volatile bool closing, finished, usbEnabled = true;
    volatile string preferred = "";
    int retryUsb, retryLan;
    Thread worker;
    string usbStatus = "Starting USB capture", lanStatus = "Starting AirPlay";
    bool selecting;
    volatile string modeNotice = "";
    readonly TextBox network = new TextBox { Dock = DockStyle.Top,
                                             Height = 105,
                                             Multiline = true,
                                             ReadOnly = true,
                                             ScrollBars = ScrollBars.Vertical,
                                             Text = "Checking USB internet and laptop LAN…" };
    volatile Settings settings;
    volatile bool changingMode;
    int refreshNetwork;
    enum Transport
    {
        Automatic,
        Cable,
        Direct,
        Lan
    }
    volatile Transport selected = Transport.Automatic;
    bool updatingPage;
    readonly Button driver = new Button { Text = "Driver setup", AutoSize = true };
    volatile bool automaticAttempt;
    bool observedDirect;
    volatile bool cableNeedsRepair;
    double missingSince;
    readonly bool allowAutomaticMode;
    static bool Installed()
    {
        if (ScreenSession.Extra)
            return false;
        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                       "WiredCast", "0.4.0");
        return String.Equals(AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),
                             expected, StringComparison.OrdinalIgnoreCase);
    }
    readonly Button enableIpad = new Button { Text = "Enable iPad…", AutoSize = true, Visible = false };
    readonly Button testLink = new Button { Text = "Test link…", AutoSize = true };
    volatile string linkSummary = "";
    static Tuple<string, double[]> MeasureLink()
    {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "iPadKVM", "ipadbridge.exe");
        var start = new ProcessStartInfo(path, "test-link") { UseShellExecute = false, CreateNoWindow = true,
                                                              RedirectStandardOutput = true,
                                                              RedirectStandardError = true };
        using (var p = Process.Start(start))
        {
            var output = p.StandardOutput.ReadToEndAsync();
            var errors = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(49000))
            {
                p.Kill();
                throw new TimeoutException("The iPad did not respond to the speed test.");
            }
            var speed = output.Result.Split('\n').FirstOrDefault(s => s.StartsWith("SPEED "));
            if (p.ExitCode != 0 || speed == null)
            {
                string error = output.Result.Split('\n').LastOrDefault(s => s.StartsWith("ERROR "));
                throw new IOException(error ?? (errors.Result.Trim() == ""
                                                    ? "Speed test failed. Check the iPadKVM connection."
                                                    : errors.Result.Trim()));
            }
            var rates = speed.Trim()
                            .Split(' ')
                            .Skip(1)
                            .Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture))
                            .ToArray();
            if (rates.Length != 3 || rates.Any(x => !(x > 0 && x < 1000000)))
                throw new IOException("Invalid speed test result.");
            var route = output.Result.Split('\n').FirstOrDefault(s => s.StartsWith("ROUTE "));
            return Tuple.Create(route == null ? "KVM" : route.Substring(6).Trim(), rates);
        }
    }
    async void TestLink()
    {
        testLink.Enabled = false;
        testLink.Text = "Testing…";
        try
        {
            var measurement = await System.Threading.Tasks.Task.Run((Func<Tuple<string, double[]>>)MeasureLink);
            var rates = measurement.Item2;
            if (closing || IsDisposed)
                return;
            int tier = Settings.QualityFor(rates[2]);
            int fps = tier == 0 ? 30 : 60;
            string size = Settings.Sizes[tier];
            linkSummary = String.Format("{0} link test   {1:0.0} Mbps to iPad · {2:0.0} Mbps from iPad",
                                        measurement.Item1, rates[0], rates[1]);
            string msg = linkSummary + "\r\n\r\nRecommended AirPlay request   " + size + " at " + fps +
                         " fps\r\n" +
                         ("This receiver supports H.264 up to 1080p. AirPlay can use a different route from " +
                          "iPadKVM. The iPad chooses the actual resolution and bitrate.");
            if (settings.Size == size && settings.Fps == fps)
            {
                MessageBox.Show(this, msg + "\r\n\r\nThis request is already active.", "Test link");
                return;
            }
            if (MessageBox.Show(this,
                                msg + ("\r\n\r\nApply and restart AirPlay? You may need to select WiredCast " +
                                       "again on the iPad."),
                                "Test link", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                var updated = Settings.Load();
                updated.Size = size;
                updated.Fps = fps;
                updated.Save();
                settings = updated;
                Interlocked.Exchange(ref retryLan, 1);
                wake.Set();
            }
        }
        catch (Exception e)
        {
            if (!closing)
                MessageBox.Show(this, e.Message, "Test link");
        }
        finally
        {
            if (!IsDisposed)
            {
                testLink.Enabled = true;
                testLink.Text = "Test link…";
            }
        }
    }
    int modeRequest;
    void CompleteModeChange(Process task, int mode)
    {
        using (task)
        {
            task.WaitForExit();
            bool ok = task.ExitCode == 0;
            modeNotice = ok ? "USB mode applied" : "Could not change USB mode. See mode.log in WiredCast Logs.";
            Interlocked.Exchange(ref refreshNetwork, 1);
            changingMode = false;
            if (!closing && mode == 2 && ok)
            {
                BeginInvoke((Action)delegate {
                    enableUsb.Checked = true;
                    Interlocked.Exchange(ref retryUsb, 1);
                });
            }
            wake.Set();
        }
    }

    void ChangeMode(int mode)
    {
        if (changingMode)
            return;
        modeNotice = mode == 3 ? "Enabling the iPad in Windows" : "Switching USB mode";
        if (mode == 1 || mode == 4 || mode == 5)
            selected = Transport.Cable;
        if (mode == 2)
            selected = Transport.Direct;
        changingMode = true;
        enableUsb.Checked = false;
        Interlocked.Exchange(ref modeRequest, mode);
        wake.Set();
    }

    WiredCast(bool pauseUsb, bool directOnly) : this(pauseUsb, directOnly, Settings.Load(), true) {}
    internal WiredCast(bool pauseUsb, bool directOnly, Settings initial, bool startReceivers)
    {
        settings = initial;
        if (directOnly)
            selected = Transport.Direct;
        allowAutomaticMode = Installed() && !pauseUsb && !directOnly;
        enableUsb.Checked = !pauseUsb;
        usbEnabled = !pauseUsb;
        Text = "WiredCast";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1170, 720);
        MinimumSize = new Size(620, 390);
        foreach (var item in new[] { Tuple.Create("USB-C", usbSurface),
                                     Tuple.Create("LAN AirPlay", lanSurface) })
        {
            var page = new TabPage(item.Item1);
            page.Padding = new Padding(0);
            page.Controls.Add(item.Item2);
            views.TabPages.Add(page);
            var waiting = new Label { BackColor = Color.FromArgb(24, 33, 45),
                                      ForeColor = Color.WhiteSmoke,
                                      Dock = DockStyle.Fill,
                                      TextAlign = ContentAlignment.MiddleCenter,
                                      Font = new Font("Segoe UI", 13),
                                      Text = MirroringSteps() };
            item.Item2.Name = "surface";
            item.Item2.Controls.Add(waiting);
        }
        detach.Click += delegate
        {
            OpenPreview();
        };
        add.Click += delegate
        {
            AddReceiver();
        };
        Text = ScreenSession.ReceiverName(settings.Options.Name) + "  ·  " +
               (ScreenSession.Extra ? "LAN preview" : "Receiver");
        if (ScreenSession.Extra)
        {
            selected = Transport.Lan;
            views.SelectedIndex = 1;
            network.Visible = false;
            ClientSize = new Size(870, 625);
        }
        var control = new Button { Text = "iPadKVM settings…", AutoSize = true };
        control.Click += delegate
        {
            try
            {
                var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "iPadKVM", "iPadKVM.exe");
                if (!File.Exists(path))
                    path =
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                     @"WiredCast\iPadKVM\App\iPadKVM.exe");
                if (!File.Exists(path))
                    throw new FileNotFoundException("Install the iPadKVM companion included with WiredCast.");
                Process.Start(
                    new ProcessStartInfo(path, "tray --screen " + ScreenSession.Number + " --owner " +
                                                   Process.GetCurrentProcess().Id) { UseShellExecute = false });
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, "iPadKVM");
            }
        };
        var retry = new Button { Text = "Retry", AutoSize = true };
        driver.Click += delegate
        {
            try
            {
                Process.Start(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "USBMirror.Driver.exe"));
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, "Driver setup");
            }
        };
        retry.Click += delegate
        {
            if (changingMode)
                return;
            if (cableNeedsRepair)
            {
                ChangeMode(5);
                return;
            }
            Interlocked.Exchange(ref retryUsb, 1);
            Interlocked.Exchange(ref retryLan, 1);
            wake.Set();
        };
        enableUsb.CheckedChanged += delegate
        {
            usbEnabled = enableUsb.Checked;
            wake.Set();
        };
        devices.DisplayMember = "Name";
        devices.SelectedIndexChanged += delegate
        {
            if (selecting)
                return;
            var choice = devices.SelectedItem as Choice;
            preferred = choice == null ? "" : choice.Id;
            Interlocked.Exchange(ref retryUsb, 1);
            wake.Set();
        };
        views.SelectedIndexChanged += delegate
        {
            if (ScreenSession.Extra && views.SelectedIndex == 0)
            {
                views.SelectedIndex = 1;
                return;
            }
            bool usb = views.SelectedIndex == 0;
            if (!updatingPage)
                wake.Set();
            status.Text = usb ? usbStatus : lanStatus;
        };
        var advanced = new Button { Text = "Settings…", AutoSize = true };
        advanced.Click += delegate
        {
            var updated = Settings.Edit(this, settings);
            if (updated != null)
            {
                settings = updated;
                Text = ScreenSession.ReceiverName(updated.Options.Name) + "  ·  Receiver";
                Interlocked.Exchange(ref retryUsb, 1);
                Interlocked.Exchange(ref retryLan, 1);
                wake.Set();
            }
        };
        var modeButton = new Button { Text = "USB mode…", AutoSize = true };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Automatic connection", null, delegate {
            selected = Transport.Automatic;
            automaticAttempt = false;
            wake.Set();
        });
        enableIpad.Click += delegate
        {
            ChangeMode(3);
        };
        menu.Items.Add("Use Safe ICS over USB", null, delegate { ChangeMode(1); });
        menu.Items.Add("Use WinNAT over USB…", null, delegate { ChangeMode(4); });
        menu.Items.Add("Return to direct USB capture", null, delegate { ChangeMode(2); });
        modeButton.Click += delegate
        {
            menu.Show(modeButton, 0, modeButton.Height);
        };
        MinimumSize = new Size(850, 420);
        testLink.Click += delegate
        {
            TestLink();
        };
        shelf.Bind(usbSurface, p => InPicture(usbSurface, p));
        shelf.Bind(lanSurface, p => InPicture(lanSurface, p));
        bar.Controls.AddRange(ScreenSession.Extra
                                  ? new Control[] { control, detach, shelf, retry }
                                  : new Control[] { control, detach, add, shelf, testLink, modeButton, advanced,
                                                    retry, enableIpad, enableUsb, devices, driver });
        devices.Visible = enableUsb.Visible = driver.Visible = selected == Transport.Direct;
        status.Text = "Waiting for the first video frame.";
        viewport.Controls.Add(placeholder);
        viewport.Controls.Add(views);
        viewport.Resize += delegate
        {
            if (popout == null)
                FitPreview();
        };
        Controls.Add(viewport);
        Controls.Add(network);
        Controls.Add(bar);
        line.Controls.Add(status);
        Controls.Add(line);
        Shown += delegate
        {
            SetProp(Handle, "WiredCast.KVM", (IntPtr)ScreenSession.Number);
            FitPreview();
            if (!startReceivers)
                return;
            // Create both HWNDs on the UI thread before starting native capture.
            IntPtr usb = usbSurface.Handle, lan = lanSurface.Handle;
            worker = new Thread(delegate() { Run(usb, lan); }) { Name = "Receivers", IsBackground = true };
            worker.Start();
        };
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (popout != null)
                popout.Close();
            foreach (var receiver in children.Values)
            {
                try
                {
                    if (!receiver.HasExited)
                        receiver.CloseMainWindow();
                }
                catch (InvalidOperationException)
                {
                }
            }
            if (finished || worker == null)
                return;
            e.Cancel = true;
            closing = true;
            Enabled = false;
            status.Text = "Closing receivers…";
            wake.Set();
        };
    }
    protected override void WndProc(ref Message message)
    {
        const int powerBroadcast = 0x218, resumeAutomatic = 18;
        if (message.Msg == powerBroadcast && message.WParam.ToInt32() == resumeAutomatic && !closing)
        {
            automaticAttempt = false;
            Interlocked.Exchange(ref refreshNetwork, 1);
            wake.Set();
        }
        base.WndProc(ref message);
    }
    sealed class Choice
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }
    void UpdateUi(string usb, string lan, Choice[] choices, int page, string header)
    {
        if (closing)
            return;
        BeginInvoke((Action)delegate {
            if (closing)
                return;
            usbStatus = usb;
            lanStatus = lan;
            if (page >= 0 && views.SelectedIndex != page)
            {
                updatingPage = true;
                try
                {
                    views.SelectedIndex = page;
                }
                finally
                {
                    updatingPage = false;
                }
            }
            bool direct = selected == Transport.Direct ||
                          (selected == Transport.Automatic &&
                           settings.Options.Cable == CableBehavior.DirectCaptureOnly && page == 0);
            devices.Visible = enableUsb.Visible = driver.Visible = direct;
            if (header != null && network.Text != header)
                network.Text = header;
            status.Text = views.SelectedIndex == 0 ? usb : lan;
            if (!devices.Items.Cast<Choice>().Select(c => c.Id).SequenceEqual(choices.Select(c => c.Id)))
            {
                selecting = true;
                devices.Items.Clear();
                devices.Items.AddRange(choices);
                devices.SelectedItem =
                    choices.FirstOrDefault(c => c.Id == preferred) ?? (choices.Length == 1 ? choices[0] : null);
                selecting = false;
            }
        });
    }
    static string HostPath =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"AirPlay\iPhoneMirror.UxPlayHost.exe");
    static bool EngineRunning()
    {
        string target = Path.Combine(Path.GetDirectoryName(HostPath), "uxplay.exe");
        // Each receiver has its own two-level host process tree. A sibling
        // receiver must never mask a failed player in this window.
        int owner = Process.GetCurrentProcess().Id;
        var hosts = new System.Collections.Generic.HashSet<int>();
        var players = new System.Collections.Generic.Dictionary<int, int>();
        try
        {
            using (var search = new System.Management.ManagementObjectSearcher(
                       "SELECT Name,ProcessId,ParentProcessId FROM Win32_Process WHERE Name='uxplay.exe' OR " +
                       "Name='iPhoneMirror.UxPlayHost.exe'")) using (var rows = search.Get())
            {
                foreach (System.Management.ManagementObject row in rows)
                {
                    int parent = Convert.ToInt32(row["ParentProcessId"]);
                    int pid = Convert.ToInt32(row["ProcessId"]);
                    if (parent == owner)
                        hosts.Add(pid);
                    if (String.Equals((string)row["Name"], "uxplay.exe", StringComparison.OrdinalIgnoreCase))
                        players[pid] = parent;
                }
            }
            return players.Any(player => hosts.Contains(player.Value) || player.Value == owner);
        }
        catch (System.Management.ManagementException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        foreach (var p in Process.GetProcessesByName("uxplay"))
            using (p)
            {
                try
                {
                    if (String.Equals(p.MainModule.FileName, target, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
                catch (InvalidOperationException)
                {
                }
            }
        return false;
    }
    string StartAirPlay()
    {
        settings.ApplyToHost();
        Environment.SetEnvironmentVariable("WIREDCAST_SCREEN", ScreenSession.Number.ToString());
        // The host only accepts a few startup triples. ApplyToHost passes the
        // independently negotiated AirPlay size and frame rate to UxPlay.
        int rc = NativeCapture.im_wireless_receiver_start_ex(ScreenSession.ReceiverName(settings.Options.Name),
                                                             HostPath, 1920, 1080, 60);
        return rc == 0 ? null : "AirPlay receiver could not start (" + rc + "). Select Retry.";
    }
    void Run(IntPtr usbView, IntPtr lanView)
    {
        bool initialized = false;
        var discovery = new Discovery();
        try
        {
            string data = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WiredCast", "Logs");
            Directory.CreateDirectory(data);
            Environment.SetEnvironmentVariable("IPHONE_MIRROR_LOG_FILE",
                                               Path.Combine(data, "capture" + ScreenSession.Suffix + ".log"));
            if (NativeCapture.im_api_version() != 18 || NativeCapture.im_initialize() != 0)
                throw new InvalidOperationException("Capture runtime initialization failed.");
            initialized = true;
            using (var usb = new Receiver(false, usbView)) using (
                var cableAir = new Receiver(true, usbView)) using (var lanAir = new Receiver(true, lanView))
            {
                var lan = lanAir;
                string binding = null, lanError = null;

                var hostRetry = new RetryWindow();
                double launched = RetryWindow.Now, healthySince = 0, lastVerbose = 0;
                string previousSignature = null, lastEvent = "";
                bool child = true, wasReady = false, hadCable = false;
                NetworkStatus net = null;
                DateTime nextCheck = DateTime.MinValue;
                while (!closing)
                {
                    if (Interlocked.Exchange(ref retryUsb, 0) != 0)
                        usb.Reset();
                    bool restart = Interlocked.Exchange(ref retryLan, 0) != 0;
                    int mode = Interlocked.Exchange(ref modeRequest, 0);
                    if (mode != 0)
                    {
                        bool sharing = mode == 1 || mode == 4 || mode == 5;
                        if (sharing)
                            automaticAttempt = true;
                        bool streaming = usb.Active || observedDirect;
                        usb.Reset();
                        lan.Reset();
                        NativeCapture.im_wireless_receiver_stop();
                        binding = null;
                        try
                        {
                            string script =
                                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "InternetMode.ps1");
                            string routing = mode == 4 ? "WinNAT" : mode == 5 ? "Auto" : "ICS";
                            string action = sharing ? "Network -Routing " + routing +
                                                          settings.Options.UpstreamArgument() +
                                                          (streaming ? " -WasStreaming" : "") + " -OwnerPid " +
                                                          Process.GetCurrentProcess().Id
                                            : mode == 3 ? "Enable"
                                                        : "Capture";
                            var start = new ProcessStartInfo("powershell.exe", "-NoProfile -File \"" + script +
                                                                                   "\" -Mode " + action) {
                                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                            };
                            var task = Process.Start(start);
                            ThreadPool.QueueUserWorkItem(
                                _ => CompleteModeChange(task, mode));
                        }
                        catch (Exception e)
                        {
                            changingMode = false;
                            modeNotice = e.Message;
                            BeginInvoke((Action)delegate { enableUsb.Checked = selected == Transport.Direct; });
                        }
                    }
                    if (usb.Active)
                        observedDirect = true;
                    var now = RetryWindow.Now;
                    var options = settings.Options;
                    if (Interlocked.Exchange(ref refreshNetwork, 0) != 0 || DateTime.UtcNow >= nextCheck)
                    {
                        net = NetworkStatus.Read();
                        nextCheck = DateTime.UtcNow.AddSeconds(5);
                        bool disabled = net.IpadDisabled;
                        BeginInvoke((Action)delegate {
                            enableIpad.Visible = disabled;
                            enableIpad.Enabled = !changingMode;
                        });
                        if (previousSignature != null && previousSignature != net.Signature)
                        {
                            hostRetry.Reset();
                            if (!usb.Active)
                                usb.Reset();
                            if (!net.UsbLink && !lan.Active && options.Reconnect)
                                restart = true;
                        }
                        previousSignature = net.Signature;
                        child = EngineRunning();
                        if (net.Known && !changingMode)
                        {
                            bool connected = net.Attached || net.UsbLink;
                            if ((connected && !hadCable) || (wasReady && !net.SharingConfigured))
                                automaticAttempt = false;
                            if (net.SharingConfigured)
                            {
                                automaticAttempt = true;
                                modeNotice = "";
                            }
                            wasReady = net.SharingConfigured;
                            if (!connected && hadCable)
                            {
                                missingSince = now;
                                observedDirect = false;
                                modeNotice = "";
                            }
                            if (connected)
                                missingSince = 0;
                            hadCable = connected;
                            cableNeedsRepair = connected && !net.SharingConfigured && !net.IpadDisabled &&
                                               selected != Transport.Direct &&
                                               (selected == Transport.Cable ||
                                                options.Cable == CableBehavior.ShareInternetAndMirror);
                        }
                        if (net.Known && allowAutomaticMode && cableNeedsRepair && !automaticAttempt &&
                            !changingMode && net.HasUplink)
                        {
                            automaticAttempt = true;
                            BeginInvoke((Action)delegate {
                                if (!closing && !changingMode && cableNeedsRepair &&
                                    selected != Transport.Direct)
                                {
                                    var intent = selected;
                                    ChangeMode(5);
                                    selected = intent;
                                }
                            });
                        }
                    }
                    var transport = selected;
                    if (transport == Transport.Automatic)
                    {
                        if (!net.Known || net.Attached || net.UsbLink || changingMode ||
                            missingSince != 0 && now - missingSince < 15)
                            transport = options.Cable == CableBehavior.DirectCaptureOnly ? Transport.Direct
                                                                                         : Transport.Cable;
                        else
                            transport = Transport.Lan;
                    }
                    bool cable = transport == Transport.Cable;
                    bool direct = transport == Transport.Direct;
                    bool scoped = cable || net.UsbLink;
                    uint index = cable ? net.DiscoveryIndex : net.LanIndex;
                    string ip4 = cable ? net.UsbIPv4 : net.LanIPv4, ip6 = cable ? net.UsbIPv6 : net.LanIPv6;
                    bool receive =
                        !direct && !changingMode && net.Known && (!scoped || (index != 0 && ip4 != null));
                    string desired = receive
                                         ? (scoped ? transport + "|" + index + "|" + ip4 + "|" + ip6 : "LAN")
                                         : "Waiting";
                    if (binding != desired || restart)
                    {
                        lan.Reset();
                        NativeCapture.im_wireless_receiver_stop();
                        discovery.Dispose();
                        discovery = new Discovery();
                        hostRetry.Reset();
                        healthySince = 0;
                        lan = cable ? cableAir : lanAir;
                        Environment.SetEnvironmentVariable("WIREDCAST_USB_INDEX",
                                                           scoped ? index.ToString() : null);
                        Environment.SetEnvironmentVariable("WIREDCAST_USB_IPV4", scoped ? ip4 : null);
                        Environment.SetEnvironmentVariable("WIREDCAST_USB_IPV6", scoped ? ip6 : null);
                        lanError = receive ? StartAirPlay() : null;
                        binding = desired;
                        launched = now;
                        child = false;
                    }
                    if (receive && child)
                        discovery.Poll(ScreenSession.ReceiverName(options.Name), index, now,
                                       options.Reconnect && !scoped);
                    usb.Fps = lan.Fps = (uint)settings.Fps;
                    usb.Decoder = (uint)settings.UsbDecoder;
                    usb.Projection = (uint)options.UsbMode;
                    usb.Color = lan.Color = (uint)options.Color;
                    usb.Automatic = lan.Automatic = options.Reconnect;
                    usb.Volume = lan.Volume = settings.Volume;
                    int running = 0, ready = 0;
                    if (receive && lanError == null)
                        NativeCapture.im_wireless_receiver_get_status(out running, out ready);
                    if (ready != 0 && child)
                        lan.Poll(true, "");
                    else
                        lan.Reset();
                    usb.Poll(direct && usbEnabled && !net.UsbLink && !changingMode &&
                                 !(options.Follow && lan.Active),
                             preferred);
                    bool missing = lanError != null || running == 0 || !child ||
                                   (!lan.Active && discovery.Missing && now - launched >= 35);
                    if (receive && missing)
                    {
                        healthySince = 0;
                        if (options.Reconnect && now - launched > 10 && hostRetry.Due(now, true) &&
                            hostRetry.Attempts < 3)
                        {
                            hostRetry.Started(now);
                            lan.Reset();
                            NativeCapture.im_wireless_receiver_stop();
                            lanError = StartAirPlay();
                            launched = now;
                            discovery.Dispose();
                            discovery = new Discovery();
                            ConnectionLog.Write("AirPlay receiver restart " + hostRetry.Attempts + " of 3");
                        }
                    }
                    else if (healthySince == 0)
                        healthySince = now;
                    else if (now - healthySince >= 90)
                        hostRetry.Reset();
                    string info = lanError ?? (ready != 0     ? lan.Message
                                               : running != 0 ? "Starting AirPlay…"
                                                              : "AirPlay stopped. Select Retry.");
                    if (!lan.Active && lanError == null && running != 0 && ready == 0)
                        info = "Waiting for a connection to " + ScreenSession.ReceiverName(options.Name) + ".";
                    string usbText = usb.Message;
                    if (net.UsbLink)
                        usbText =
                            "USB is carrying Ethernet. Choose " + options.Name + " in iPad Screen Mirroring.";
                    if (net.IpadDisabled && usb.Choices.Length == 0)
                        usbText =
                            "Windows reports Code 22. Select Enable iPad… and approve the Windows prompt.";
                    string protocol = lan.Active   ? (cable ? "AirPlay over USB-C" : "LAN AirPlay")
                                      : usb.Active ? "Direct USB"
                                                   : "No active video";
                    string device = lan.Active ? lan.DeviceLabel : usb.DeviceLabel;
                    string health = protocol + " · " + discovery.Status + " · " +
                                    (child ? "receiver running" : "receiver absent");
                    if (lastEvent != health)
                    {
                        if (options.Logging != LogDetail.ErrorsOnly || !child || discovery.Missing)
                            ConnectionLog.Write(health);
                        lastEvent = health;
                    }
                    if (options.Logging == LogDetail.Verbose && now - lastVerbose > 15)
                    {
                        ConnectionLog.Write("Preview " + protocol + ", USB retries " + usb.Retries +
                                            ", host retries " + hostRetry.Attempts);
                        lastVerbose = now;
                    }
                    string header = "Receiver    " + ScreenSession.ReceiverName(options.Name) + "    ·    " +
                                    protocol + (lan.Active || usb.Active ? "    ·    " + device : "") +
                                    Environment.NewLine + net.Text +
                                    (linkSummary == "" ? "" : Environment.NewLine + linkSummary) +
                                    (modeNotice == "" ? "" : Environment.NewLine + modeNotice);
                    if (options.Logging == LogDetail.Verbose)
                        header += Environment.NewLine + discovery.Status + "    ·    Retries    USB " +
                                  usb.Retries + "    AirPlay " + hostRetry.Attempts + "    Stream " +
                                  lan.Retries;
                    int page = transport == Transport.Lan ? 1 : 0;
                    var active = direct ? usb : lan;
                    int inputMode = direct ? 2 : cable ? 1 : 3;
                    BeginInvoke((Action)delegate {
                        if (closing)
                            return;
                        PublishInputSurface(usbSurface, inputMode,
                                            inputMode == 3 || changingMode ? null : active);
                        PublishInputSurface(lanSurface, inputMode,
                                            inputMode != 3 || changingMode ? null : active);
                    });
                    if (cable)
                        usbText = net.UsbIPv4 == null ? "Waiting for the iPad USB Ethernet address" : info;
                    UpdateUi(usbText, info,
                             usb.Choices
                                 .Select(d => new Choice { Id = d.id, Name = String.IsNullOrWhiteSpace(d.name)
                                                                                 ? "Apple USB device"
                                                                                 : d.name })
                                 .ToArray(),
                             page, header);
                    wake.WaitOne(900);
                }
            }
        }
        catch (Exception ex)
        {
            if (!closing)
                UpdateUi(ex.Message, ex.Message, new Choice[0], -1, null);
        }
        finally
        {
            discovery.Dispose();
            if (initialized)
            {
                NativeCapture.im_wireless_receiver_stop();
                NativeCapture.im_shutdown();
            }
            finished = true;
            if (closing)
                BeginInvoke((Action)Close);
        }
    }
    [DllImport("user32.dll")]
    static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [STAThread]
    static void Main(string[] args)
    {
        SetProcessDpiAwarenessContext((IntPtr)(-4));
        ScreenSession.Configure(args);
        bool first;
        using (var guard = new Mutex(true, @"Local\WiredCast.Launcher" + ScreenSession.Suffix, out first))
        {
            if (!first)
                return;
            // A side-by-side build can reuse the installed AirPlay firewall rules.
            if (!ScreenSession.Extra && args.Contains("--installed-airplay"))
            {
                var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                             @"WiredCast\0.4.0\AirPlay\iPhoneMirror.UxPlayHost.exe");
                if (File.Exists(installed))
                    HostPath = installed;
            }
            ReceiverJob.Attach();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new WiredCast(args.Contains("--no-usb"), args.Contains("--direct")));
        }
    }
}
