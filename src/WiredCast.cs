using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;

[assembly: System.Reflection.AssemblyProduct("WiredCast")]

internal sealed partial class WiredCast : Form
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetProp(IntPtr handle, string key, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetProp(IntPtr handle, string key);
    readonly FileShelf shelf;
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
        return "Connect your device\r\n\r\n1. Open Control Center on the device.\r\n" +
               "2. Tap Screen Mirroring.\r\n3. Select " + ScreenSession.ReceiverName(settings.Options.Name) +
               ".";
    }

    void PublishInputSurface(Panel panel, int mode, Receiver receiver)
    {
        if (!panel.IsHandleCreated)
            return;
        var h = panel.Handle;
        if (receiver != null && receiver.Active && (int)GetProp(h, "WiredCast.Mode") == mode &&
            (int)GetProp(h, "WiredCast.Width") == receiver.PictureWidth &&
            (int)GetProp(h, "WiredCast.Height") == receiver.PictureHeight)
        {
            // Do not invalidate the surface for every frame counter update.
            SetProp(h, "WiredCast.Frames", (IntPtr)(long)receiver.PictureFrames);
            return;
        }
        SetProp(h, "WiredCast.Mode", IntPtr.Zero);
        var waiting = panel.Controls[0];
        waiting.Visible = receiver == null || !receiver.Active;
        if (waiting.Visible)
        {
            waiting.Text = mode == 2 ? "Direct USB capture\r\n\r\n1. Connect and unlock the device.\r\n2. " +
                                           "Trust this PC on the device."
                                     : MirroringSteps();
        }
        if (receiver == null || !receiver.Active)
            return;
        PictureChanged(new Size(receiver.PictureWidth, receiver.PictureHeight));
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
    readonly Button detach = new Button { Text = "Open in another window", AutoSize = true };
    readonly Button add = new Button { Text = "Add device", AutoSize = true };
    readonly Label placeholder =
        new Label { Dock = DockStyle.Fill, ForeColor = Color.White, BackColor = Color.FromArgb(29, 36, 46),
                    TextAlign = ContentAlignment.MiddleCenter, Visible = false };
    readonly System.Collections.Generic.Dictionary<int, Process> children =
        new System.Collections.Generic.Dictionary<int, Process>();
    DeviceWindow popout;
    Size picture;

    internal void PictureChanged(Size size)
    {
        if (size.Width < 2 || size.Height < 2 || picture == size)
            return;
        bool turned = picture.IsEmpty || (picture.Width > picture.Height) != (size.Width > size.Height);
        picture = size;
        if (turned && popout != null)
            popout.FitOrientation(size);
    }

    // A separate owned window sits above the native Direct3D surface.
    // Layered, transparent hit testing lets pointer input reach the picture.
    internal sealed class WindowHint : Form
    {
        readonly Form preview;
        readonly Stopwatch elapsed = new Stopwatch();
        readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer { Interval = 25 };
        readonly IntPtr anchor;
        readonly string caption;
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out WindowRect box);

        internal WindowHint(Form owner, Font controlFont, IntPtr viewportHandle = default(IntPtr))
        {
            preview = owner;
            anchor = viewportHandle;
            caption = anchor == IntPtr.Zero ? "Alt+Enter for full screen" : "USB video is reserved for Device 1.";
            AccessibleName = caption;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Font = controlFont;
            BackColor = Color.FromArgb(255, 247, 180);
            ForeColor = Color.Black;
            DoubleBuffered = true;
            Opacity = .99;
            clock.Tick += delegate
            {
                double alpha = Alpha(elapsed.ElapsedMilliseconds);
                if (alpha <= 0)
                    Close();
                else
                {
                    if (anchor != IntPtr.Zero)
                        PositionHint(null, EventArgs.Empty);
                    if (alpha < .99)
                        Opacity = alpha;
                }
            };
        }

        internal static double Alpha(long ms)
        {
            return Math.Min(1, Math.Max(0, (3250 - ms) / 750.0));
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00080000 | 0x00000020 | 0x00000080;
                return cp;
            }
        }
        internal void Present()
        {
            preview.LocationChanged += PositionHint;
            preview.ClientSizeChanged += PositionHint;
            PositionHint(null, EventArgs.Empty);
            Show(preview);
            elapsed.Start();
            clock.Start();
        }
        void PositionHint(object sender, EventArgs e)
        {
            if (preview.WindowState == FormWindowState.Minimized || preview.IsDisposed)
                return;
            Rectangle box = preview.RectangleToScreen(preview.ClientRectangle);
            if (anchor != IntPtr.Zero)
            {
                // The selected receiver lays out its own viewport in another process.
                WindowRect bounds;
                if (!GetWindowRect(anchor, out bounds))
                    return;
                box = Rectangle.FromLTRB(bounds.left, bounds.top, bounds.right, bounds.bottom);
            }
            Size text = TextRenderer.MeasureText(caption, Font, Size.Empty, TextFormatFlags.NoPadding);
            int margin = Math.Max(10, text.Height * 2 / 3);
            int pad = Math.Max(1, text.Height / 10);
            Size size = new Size(text.Width + 6 * pad, text.Height + 2 * pad + 2);
            Bounds = new Rectangle(box.Left + margin, box.Bottom - size.Height - margin, size.Width, size.Height);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var box = ClientRectangle;
            ControlPaint.DrawBorder(e.Graphics, box, Color.Black, ButtonBorderStyle.Solid);
            TextRenderer.DrawText(e.Graphics, caption, Font, box, ForeColor,
                                  TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                clock.Dispose();
                preview.LocationChanged -= PositionHint;
                preview.ClientSizeChanged -= PositionHint;
            }
            base.Dispose(disposing);
        }
    }

    sealed class DeviceWindow : Form
    {
        Rectangle previous;
        FormWindowState previousState;
        bool full;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetProp(Handle, "WiredCast.KVM", (IntPtr)ScreenSession.Number);
            SetProp(Handle, "WiredCast.Preview", (IntPtr)(full ? 2 : 1));
        }
        internal void FitOrientation(Size video)
        {
            if (full || WindowState != FormWindowState.Normal || video.IsEmpty)
                return;
            // Keep the centre and long edge where the user placed them.
            // Never rotate the pixels again. The device sends upright frames.
            var work = Screen.FromControl(this).WorkingArea;
            var border = Size - ClientSize;
            double scale = Math.Min(Math.Max(ClientSize.Width, ClientSize.Height) /
                                        (double)Math.Max(video.Width, video.Height),
                                    Math.Min((work.Width - border.Width) / (double)video.Width,
                                             (work.Height - border.Height) / (double)video.Height));
            int w = Math.Max(MinimumSize.Width, (int)Math.Round(video.Width * scale) + border.Width);
            int h = Math.Max(MinimumSize.Height, (int)Math.Round(video.Height * scale) + border.Height);
            Bounds = new Rectangle(Math.Max(work.Left, Math.Min(work.Right - w, Left + (Width - w) / 2)),
                                   Math.Max(work.Top, Math.Min(work.Bottom - h, Top + (Height - h) / 2)), w, h);
        }
        internal void Toggle()
        {
            if (!full)
            {
                var monitor = Screen.FromControl(this).Bounds;
                previousState = WindowState;
                previous = previousState == FormWindowState.Normal ? Bounds : RestoreBounds;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = monitor;
            }
            else
            {
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = previous;
                WindowState = previousState;
            }
            full = !full;
            SetProp(Handle, "WiredCast.Preview", (IntPtr)(full ? 2 : 1));
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Alt | Keys.Enter) || (full && keyData == Keys.Escape))
            {
                if ((msg.LParam.ToInt64() & (1L << 30)) == 0)
                    Toggle();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        protected override void WndProc(ref Message msg)
        {
            if (msg.Msg == ScreenSession.TogglePreview)
            {
                if (ActiveForm == this && (msg.WParam == IntPtr.Zero || full))
                    Toggle();
                return;
            }
            base.WndProc(ref msg);
        }
    }

    void FitPreview()
    {
        // The active transport selects the surface. The tabs are not route selectors.
        if (popout == null)
            FitPicture(viewport.ClientSize);
    }

    void ToggleWindow()
    {
        if (popout != null)
        {
            popout.Close();
            return;
        }
        var window =
            new DeviceWindow { Text = ScreenSession.ReceiverName(settings.Options.Name) + "  ·  Window",
                       ClientSize = new Size(900, 625), MinimumSize = new Size(320, 240),
                       BackColor = Color.Black, StartPosition = FormStartPosition.CenterScreen };
        popout = window;
        window.FormClosing += delegate
        {
            // Reparent the same rendering HWND before the form is disposed.
            // The decoder and the USB sharing owner remain alive throughout.
            viewport.Controls.Add(views);
            placeholder.Visible = false;
            detach.Text = "Open in another window";
            popout = null;
            if (trayEnabled && !quitting && !closing && (Embedded || selectedSlot == 1))
                Present();
            FitPreview();
        };
        window.Resize += delegate
        {
            if (popout != null)
                FitPicture(window.ClientSize);
        };
        window.Show();
        window.Controls.Add(views);
        window.FitOrientation(picture);
        if (slot > 1)
        {
            var work = Screen.FromControl(window).WorkingArea;
            int offset = (slot - 1) * SystemInformation.CaptionHeight;
            window.Location = new Point(Math.Max(work.Left, Math.Min(work.Right - window.Width, window.Left + offset)),
                                        Math.Max(work.Top, Math.Min(work.Bottom - window.Height, window.Top + offset)));
        }
        FitPicture(window.ClientSize);
        placeholder.Text =
            "Your device is open in another window.\r\nClose that window or select Show preview here.";
        placeholder.Visible = true;
        detach.Text = "Show preview here";
        window.Activate();
        new WindowHint(window, Font).Present();
    }
    void FitPicture(Size area)
    {
        if (area.Width <= 0 || area.Height <= 0)
            return;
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
                windows.Remove(number);
                ForgetPane(number);
            }
            try
            {
                CreatePane(number);
                children[number] = Process.Start(
                    new ProcessStartInfo(Application.ExecutablePath,
                                         "--screen " + number + " --owner " +
                                             Process.GetCurrentProcess().Id + " --background") { UseShellExecute = false });
                pending = number;
                add.Enabled = false;
            }
            catch (Exception e)
            {
                ForgetPane(number);
                MessageBox.Show(this, e.Message, "Add device");
            }
            return;
        }
        MessageBox.Show(this,
                        "Remove a device before adding another. Up to eight receivers can run at once.",
                        "Add device");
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
    readonly Label route = new Label { Dock = DockStyle.Fill, Padding = new Padding(9, 7, 4, 0),
                                      AutoEllipsis = true, Text = "Checking connection…" };
    readonly TextBox network = new TextBox { Dock = DockStyle.Top, Visible = false,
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
    int sharingFailed;
    bool observedDirect;
    volatile bool cableNeedsRepair;
    double missingSince;
    readonly bool allowAutomaticMode;
    static bool Installed()
    {
        if (ScreenSession.Extra)
            return false;
        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                       "WiredCast", "1.0.3");
        return String.Equals(AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),
                             expected, StringComparison.OrdinalIgnoreCase);
    }
    readonly Button enableIpad = new Button { Text = "Enable device…", AutoSize = true, Visible = false };
    void PublishVideoTier()
    {
        int value = settings.Size == Settings.Sizes[0] && settings.Fps == 30 ? 1 :
                    settings.Size == Settings.Sizes[1] && settings.Fps == 60 ? 2 : 3;
        SetProp(Handle, "WiredCast.VideoTier", (IntPtr)value);
    }

    bool reviewing;
    void ReviewVideo(int tier)
    {
        if (closing || reviewing || ScreenSession.Extra || tier < 0 || tier >= Settings.Sizes.Length)
            return;
        if (settings.Size == Settings.Sizes[tier] && settings.Fps == (tier == 0 ? 30 : 60))
            return;
        reviewing = true;
        try
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Activate();
            int fps = tier == 0 ? 30 : 60;
            string size = Settings.Sizes[tier];
            string msg = "Recommended AirPlay request   " + size + " at " + fps +
                         " fps\r\nAirPlay may use a different route. The device chooses the final bitrate.";
            if (MessageBox.Show(this,
                                msg + ("\r\n\r\nApply and restart AirPlay? You may need to select WiredCast " +
                                       "again on the device."),
                                "Test link", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                var updated = Settings.Load();
                updated.Size = size;
                if (!updated.LinkedRatio.IsEmpty)
                    Settings.TryResolution(size, out updated.LinkedRatio);
                updated.Fps = fps;
                updated.Save();
                settings = updated;
                PublishVideoTier();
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
            reviewing = false;
        }
    }
    int modeRequest;
    void CompleteModeChange(int mode, Func<bool> run, bool service)
    {
        bool ok = false;
        try
        {
            ok = run();
            modeNotice = ok ? "USB connection ready" :
                service ? @"USB sharing failed. See %ProgramData%\WiredCast-Network\mode.log." :
                          "Could not change USB mode. See mode.log in WiredCast Logs.";
        }
        catch (Exception e)
        {
            modeNotice = "USB connection failed. " + e.Message;
        }
        finally
        {
            if (service && !ok)
                Interlocked.Exchange(ref sharingFailed, 1);
            changingMode = false;
            Interlocked.Exchange(ref refreshNetwork, 1);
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
        modeNotice = mode == 3 ? "Enabling the device in Windows" : "Switching USB mode";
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
        shelf = new FileShelf(watchClipboard: startReceivers);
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
            windowPending = false;
            ToggleWindow();
        };
        add.Click += delegate
        {
            RequestDevice();
        };
        Text = "WiredCast";
        if (ScreenSession.Extra)
        {
            selected = Transport.Lan;
            views.SelectedIndex = 1;
            network.Visible = false;
            route.Text = ScreenSession.ReceiverName(settings.Options.Name) + "    ·    AirPlay over LAN";
        }
        var control = new Button { Text = "KVM settings…", AutoSize = true };
        control.Click += delegate { OpenKvm(false); };
        var remove = new Button { Text = "Remove device", AutoSize = true };
        remove.Click += delegate
        {
            if (CanLeave())
                Quit();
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
        var advanced = new Button { Text = "Receiver settings…", AutoSize = true };
        advanced.Click += delegate
        {
            var updated = Settings.Edit(this, settings);
            if (updated != null)
            {
                settings = updated;
                PublishVideoTier();
                Text = "WiredCast";
                Interlocked.Exchange(ref retryUsb, 1);
                Interlocked.Exchange(ref retryLan, 1);
                wake.Set();
            }
        };
        var modeButton = new Button { Text = "USB connection…", AutoSize = true };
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
        shelf.Bind(usbSurface, p => InPicture(usbSurface, p));
        shelf.Bind(lanSurface, p => InPicture(lanSurface, p));
        bar.Controls.AddRange(ScreenSession.Extra
                                  ? new Control[] { detach, add, control, retry, shelf, remove }
                                  : new Control[] { detach, add, control, advanced, modeButton, retry,
                                                    enableIpad, enableUsb, devices, driver, shelf });
        devices.Visible = enableUsb.Visible = driver.Visible = selected == Transport.Direct;
        status.Text = "Waiting for the first video frame.";
        viewport.Controls.Add(placeholder);
        viewport.Controls.Add(views);
        viewport.Resize += delegate
        {
            if (popout == null)
                FitPreview();
        };
        body.Controls.Add(viewport);
        body.Controls.Add(network);
        if (!ScreenSession.Extra)
        {
            var header = new Panel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(2, 2, 8, 2) };
            var details = new Button { Text = "Connection details", AutoSize = true, Dock = DockStyle.Right };
            details.Click += delegate
            {
                network.Visible = !network.Visible;
                details.Text = network.Visible ? "Hide details" : "Connection details";
            };
            header.Controls.Add(route);
            header.Controls.Add(details);
            body.Controls.Add(header);
        }
        else
        {
            route.Dock = DockStyle.Top;
            route.Height = 36;
            body.Controls.Add(route);
        }
        body.Controls.Add(bar);
        line.Controls.Add(status);
        body.Controls.Add(line);
        ConfigureRibbon();
        Shown += delegate {
            dashboardOpened = true;
            InitializeSession(startReceivers);
            Interlocked.Exchange(ref refreshNetwork, 1);
            wake.Set();
        };
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (!quitting && trayEnabled && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            quitting = true;
            if (popout != null)
                popout.Close();
            CloseGroup();
            if (worker == null)
                return;
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= OnAddressChange;
            if (finished)
                return;
            e.Cancel = true;
            closing = true;
            Enabled = false;
            status.Text = "Closing receivers…";
            wake.Set();
        };
    }
    void OnAddressChange(object sender, EventArgs e)
    {
        if (closing || changingMode)
            return;
        Interlocked.Exchange(ref refreshNetwork, 1);
        wake.Set();
    }

    protected override void WndProc(ref Message message)
    {
        if (HandleDeviceMessage(ref message))
            return;
        if (message.Msg == ScreenSession.RecommendVideo)
        {
            ReviewVideo(unchecked((int)message.WParam.ToInt64()));
            return;
        }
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
    void UpdateUi(string usb, string lan, Choice[] choices, int page, string header, string summary = null)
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
            if (summary != null && route.Text != summary)
                route.Text = summary;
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
                var sharingRecovery = new SharingRecovery();
                double launched = RetryWindow.Now, healthySince = 0, lastVerbose = 0;
                string previousSignature = null, lastEvent = "";
                bool child = true, hadCable = false;
                NetworkStatus net = null;
                DateTime nextCheck = DateTime.MinValue;
                double nextEngineCheck = 0;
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
                            if (mode == 5 && Installed() && UsbSharing.Enabled())
                            {
                                var upstream = settings.Options.UpstreamId();
                                ThreadPool.QueueUserWorkItem(_ => CompleteModeChange(
                                    mode, () => UsbSharing.Connect(upstream, streaming), true));
                                continue;
                            }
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
                            ThreadPool.QueueUserWorkItem(_ => CompleteModeChange(mode, delegate {
                                using (task)
                                {
                                    task.WaitForExit();
                                    return task.ExitCode == 0;
                                }
                            }, false));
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
                        net = NetworkStatus.Read(options.Upstream);
                        nextCheck = DateTime.UtcNow.AddSeconds(!net.Known || (net.UsbLink && net.UsbIPv4 == null) ? 1 : 5);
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
                        nextEngineCheck = 0;
                        if (net.Known && !changingMode)
                        {
                            bool connected = net.Attached || net.UsbLink;
                            if (Interlocked.Exchange(ref sharingFailed, 0) != 0)
                                sharingRecovery.Failed(now);
                            if (sharingRecovery.Observe(connected ? net.UplinkKey : "", net.SharingConfigured,
                                                        now, options.Reconnect && UsbSharing.Enabled()))
                                automaticAttempt = false;
                            if (net.SharingConfigured)
                            {
                                automaticAttempt = true;
                                modeNotice = "";
                            }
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
                                               selected != Transport.Direct && selected != Transport.Lan &&
                                               (selected == Transport.Cable ||
                                                options.Cable == CableBehavior.ShareInternetAndMirror);
                        }
                        if (net.Known && allowAutomaticMode && (dashboardOpened || UsbSharing.Enabled()) &&
                            cableNeedsRepair && !automaticAttempt &&
                            !changingMode && net.UplinkKey.Length > 0)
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
                            missingSince != 0 && now - missingSince < 3)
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
                        nextEngineCheck = now + .1;
                    }
                    // Engine readiness used to wait for the next five-second
                    // network inventory. Probe the new process independently.
                    if (receive && lanError == null && now >= nextEngineCheck)
                    {
                        child = EngineRunning();
                        nextEngineCheck = now + (child ? 5 : .25);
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
                            child = false;
                            nextEngineCheck = now + .1;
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
                            "USB is carrying Ethernet. Choose " + options.Name + " in Screen Mirroring.";
                    if (net.IpadDisabled && usb.Choices.Length == 0)
                        usbText =
                            "Windows reports Code 22. Select Enable device… and approve the Windows prompt.";
                    string protocol = direct ? "Direct USB" : cable ? "AirPlay over USB-C" : "AirPlay over LAN";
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
                        ConnectionLog.Write("Video " + protocol + ", USB retries " + usb.Retries +
                                            ", host retries " + hostRetry.Attempts);
                        lastVerbose = now;
                    }
                    string summary = ScreenSession.ReceiverName(options.Name) + "    ·    " + protocol +
                                     (lan.Active || usb.Active ? "    ·    " + device : "") +
                                     (cable && net.SharingConfigured ? "    ·    Internet sharing ready" : "") +
                                     (modeNotice == "" ? "" : "    ·    " + modeNotice);
                    string header = net.Text;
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
                        ObserveMirror(!changingMode && active.Active);
                    });
                    if (cable)
                        usbText = net.UsbIPv4 == null ? "Waiting for the USB Ethernet address" : info;
                    UpdateUi(usbText, info,
                             usb.Choices
                                 .Select(d => new Choice { Id = d.id, Name = String.IsNullOrWhiteSpace(d.name)
                                                                                 ? "Apple USB device"
                                                                                 : d.name })
                                 .ToArray(),
                             page, header, summary);
                    // Sample frame progress promptly for input freshness and rotation.
                    // Video itself is rendered independently by the native decoder.
                    wake.WaitOne(active.Active ? 95 : receive ? 180 : 650);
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
        if (args.Contains("--fast-sign-in") && !new StartupEntry(Application.ExecutablePath).AllowSignIn())
            return;
        ReceiverJob.WaitForPrevious(args);
        ScreenSession.Configure(args);
        bool first;
        using (var guard = new Mutex(true, @"Local\WiredCast.Launcher" + ScreenSession.Suffix, out first))
        {
            if (!first)
            {
                if (!args.Contains("--background"))
                    WakeDashboard();
                return;
            }
            // A side-by-side build can reuse the installed AirPlay firewall rules.
            if (!ScreenSession.Extra && args.Contains("--installed-airplay"))
            {
                var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                             @"WiredCast\1.0.3\AirPlay\iPhoneMirror.UxPlayHost.exe");
                if (File.Exists(installed))
                    HostPath = installed;
            }
            ConnectionLog.Write(args.Contains("--fast-sign-in") ? "Starting at sign-in (scheduled task)." :
                                args.Contains("--background") ? "Starting in the background." : "Opening the main menu.");
            ReceiverJob.Attach();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ScreenSession.MigrateUserFiles();
            using (var form = new WiredCast(args.Contains("--no-usb"), args.Contains("--direct")))
            {
                if (args.Contains("--background"))
                {
                    form.InitializeSession(true);
                    ScreenSession.RunHidden(form);
                }
                else
                    Application.Run(form);
                if (form.restartRequested)
                {
                    try { ReceiverJob.Restart(Application.ExecutablePath, !form.dashboardOpened); }
                    catch (Exception e) { MessageBox.Show(e.Message, "Restart WiredCast"); }
                }
            }
        }
    }
}
