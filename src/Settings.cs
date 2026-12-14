using System.ComponentModel;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

[TypeConverter(typeof(OptionLabels))]
internal enum CableBehavior
{
    ShareInternetAndMirror,
    DirectCaptureOnly
}
internal enum Projection
{
    Demo,
    AirPlay,
    Aisi
}
[TypeConverter(typeof(OptionLabels))]
internal enum RenderColor
{
    Automatic,
    SdrToneMap,
    PreferHdr
}
[TypeConverter(typeof(OptionLabels))]
internal enum LogDetail
{
    ErrorsOnly,
    Changes,
    Verbose
}
// Preserve enum values in stored preferences while showing readable choices.
internal sealed class OptionLabels : EnumConverter
{
    public OptionLabels(Type type) : base(type) {}
    static string Label(string key)
    {
        switch (key)
        {
        case "ShareInternetAndMirror":
            return "Share internet and mirror";
        case "DirectCaptureOnly":
            return "Direct USB capture only";
        case "PreferHdr":
            return "Prefer HDR";
        case "SdrToneMap":
            return "Tone map to SDR";
        case "ErrorsOnly":
            return "Errors only";
        case "Changes":
            return "Connection changes";
        default:
            return key;
        }
    }
    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value,
                                     Type destination)
    {
        if (destination == typeof(string) && value != null)
            return Label(value.ToString());
        return base.ConvertTo(context, culture, value, destination);
    }
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        foreach (string key in Enum.GetNames(EnumType))
            if (Label(key) == value as string)
                return Enum.Parse(EnumType, key);
        return base.ConvertFrom(context, culture, value);
    }
}
internal sealed class AdapterChoices : StringConverter
{
    public override bool GetStandardValuesSupported(ITypeDescriptorContext context)
    {
        return true;
    }
    public override bool GetStandardValuesExclusive(ITypeDescriptorContext context)
    {
        return true;
    }
    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context)
    {
        return new StandardValuesCollection(
            new[] { "Automatic" }
                .Concat(NetworkInterface.GetAllNetworkInterfaces()
                            .Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                                        n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                            .Select(n => n.Name))
                .ToArray());
    }
}
internal sealed class ConnectionOptions
{
    [DisplayName("Receiver name"), Description("The name shown in Screen Mirroring. Use 1–48 letters, digits " +
                                               "or hyphens, starting with a letter or digit.")]
    public string Name { get; set; }
    [DisplayName("Share internet from"),
     Description("Select the PC adapter with internet access. Automatic follows the preferred network route."),
     TypeConverter(typeof(AdapterChoices))]
    public string Upstream { get; set; }
    [DisplayName("USB-C connection"),
     Description("Share PC internet and mirror over the cable, or use direct capture only.")]
    public CableBehavior Cable { get; set; }
    [DisplayName("Direct USB projection"),
     Description("Leave Demo selected for normal use. Change the projection protocol only when direct USB " +
                 "capture cannot start.")]
    public Projection UsbMode { get; set; }
    [DisplayName("Video color mode"),
     Description("Use Automatic unless you need SDR tone mapping or prefer HDR on a compatible display.")]
    public RenderColor Color { get; set; }
    [DisplayName("Reconnect automatically"),
     Description("Retry after a network interruption. Select Retry to restart a receiver that has reached " +
                 "its retry limit.")]
    public bool Reconnect { get; set; }
    [Browsable(false)]
    public bool Follow { get; set; }
    [DisplayName("Connection log level"),
     Description("Choose Connection changes for routine use. Verbose adds stream health and retry counts. " +
                 "Errors only limits output to failures.")]
    public LogDetail Logging { get; set; }
    public ConnectionOptions()
    {
        Name = "WiredCast";
        Upstream = "Automatic";
        Reconnect = true;
        Follow = true;
        Logging = LogDetail.Changes;
    }
    internal ConnectionOptions Copy()
    {
        return (ConnectionOptions)MemberwiseClone();
    }
    internal bool Valid()
    {
        return Name != null && Regex.IsMatch(Name, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,47}\z") &&
               !String.IsNullOrWhiteSpace(Upstream) && Enum.IsDefined(typeof(CableBehavior), Cable) &&
               Enum.IsDefined(typeof(Projection), UsbMode) && Enum.IsDefined(typeof(RenderColor), Color) &&
               Enum.IsDefined(typeof(LogDetail), Logging);
    }
    internal Guid UpstreamId()
    {
        if (Upstream == "Automatic")
            return Guid.Empty;
        var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name == Upstream);
        if (nic == null)
            throw new InvalidOperationException("Selected internet uplink is unavailable.");
        return Guid.Parse(nic.Id);
    }
    internal string UpstreamArgument()
    {
        var id = UpstreamId();
        return id == Guid.Empty ? "" : " -UpstreamId " + id.ToString("D");
    }
}
internal sealed class ResolutionEditor : FlowLayoutPanel
{
    readonly NumericUpDown width = Dimension("Width");
    readonly NumericUpDown height = Dimension("Height");
    readonly CheckBox link = new CheckBox { Name = "AirPlayLink", Text = "Keep aspect ratio",
                                            AutoSize = true, Anchor = AnchorStyles.Left };
    Size basis;
    bool updating;

    static NumericUpDown Dimension(string name)
    {
        return new NumericUpDown { Name = "AirPlay" + name, AccessibleName = "AirPlay " + name + " in pixels",
                                   Maximum = 9999, Increment = 2, Width = 82 };
    }

    internal ResolutionEditor(Settings settings)
    {
        AutoSize = true;
        WrapContents = false;
        Margin = Padding.Empty;
        Controls.Add(new Label { Text = "Width", AutoSize = true, Anchor = AnchorStyles.Left });
        Controls.Add(width);
        Controls.Add(new Label { Text = "Height", AutoSize = true, Anchor = AnchorStyles.Left });
        Controls.Add(height);
        Controls.Add(link);
        link.CheckedChanged += delegate
        {
            if (!link.Checked)
                basis = Size.Empty;
            else if (basis.IsEmpty && !Read(out basis))
                link.Checked = false;
        };
        foreach (var field in new[] { width, height })
        {
            field.TextChanged += delegate
            {
                if (updating)
                    return;
                Size valid;
                link.Enabled = link.Checked || Read(out valid);
                int value;
                if (field.ContainsFocus && int.TryParse(field.Text, out value) && value > 0)
                    Adjust(field, value, false);
            };
            field.ValueChanged += delegate
            {
                if (!updating)
                    Adjust(field, (int)field.Value, true);
            };
        }
        ResetTo(settings);
    }

    internal Size LinkedRatio { get { return basis; } }

    internal bool Read(out Size pixels)
    {
        return Settings.TryResolution(width.Text + "x" + height.Text, out pixels);
    }

    internal void ResetTo(Settings settings)
    {
        link.Checked = false;
        Size pixels;
        if (!Settings.TryResolution(settings.Size, out pixels))
            Settings.TryResolution(Settings.DefaultResolution, out pixels);
        link.Enabled = true;
        width.Value = pixels.Width;
        height.Value = pixels.Height;
        basis = settings.LinkedRatio;
        link.Checked = !basis.IsEmpty;
    }

    // Always scale from the dimensions captured when Link was checked. Using the
    // last rounded pair instead would make the aspect ratio drift after edits.
    internal static Size ScaleFrom(Size original, int value, bool byWidth)
    {
        int side = byWidth ? original.Width : original.Height;
        double scale = Even(value) / (double)side;
        scale = Math.Min(scale, 1920.0 / Math.Max(original.Width, original.Height));
        scale = Math.Min(scale, 1080.0 / Math.Min(original.Width, original.Height));
        return new Size(Even(original.Width * scale), Even(original.Height * scale));
    }

    static int Even(double value)
    {
        return Math.Max(2, 2 * (int)Math.Round(value / 2, MidpointRounding.AwayFromZero));
    }

    void Adjust(NumericUpDown source, int value, bool commit)
    {
        if (updating || basis.IsEmpty)
            return;
        updating = true;
        try
        {
            Size next = ScaleFrom(basis, value, source == width);
            // Leave the active text alone while the user is typing.
            if (commit || source != width)
                width.Value = next.Width;
            if (commit || source != height)
                height.Value = next.Height;
        }
        finally { updating = false; }
    }
}

internal sealed class Settings
{
    const string Path = @"Software\WiredCast";
    // The packaged receiver uses an H.264 pipeline. Larger canvases can cause
    // iPadOS to send a codec this host cannot accept even on a fast connection.
    // Link tests recommend these two sizes. Manual requests can use other dimensions.
    internal const string DefaultResolution = "1920x1080";
    internal static readonly string[] Sizes = { "1280x720", DefaultResolution };
    static bool ValidResolution(int width, int height)
    {
        // Keep the I420 canvas even and the H.264 limits independent of orientation.
        return width > 0 && height > 0 && width % 2 == 0 && height % 2 == 0 &&
               Math.Max(width, height) <= 1920 && Math.Min(width, height) <= 1080;
    }
    internal static bool TryResolution(string text, out Size pixels)
    {
        pixels = System.Drawing.Size.Empty;
        var match = Regex.Match(text ?? "", @"\A([1-9][0-9]{0,3})x([1-9][0-9]{0,3})\z");
        if (!match.Success)
            return false;
        int width = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        int height = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        if (!ValidResolution(width, height))
            return false;
        pixels = new Size(width, height);
        return true;
    }
    internal static int QualityFor(double mbps)
    {
        return ScreenSession.QualityFor(mbps);
    }
    internal string Size = DefaultResolution, Extra = "";
    internal Size LinkedRatio;
    internal int Fps = 60;
    internal int UsbDecoder, Volume = 100;
    internal static readonly string[] Decoders = { "Automatic", "Prefer GPU (hardware acceleration)",
                                                   "Software compatibility" };
    internal bool Vsync, AirPlayGpu;
    internal ConnectionOptions Options = new ConnectionOptions();
    internal static Settings Load(string path = Path)
    {
        var s = new Settings();
        using (var key = Registry.CurrentUser.OpenSubKey(path))
        {
            if (key == null)
                return s;
            var extended = key.GetValue("ConnectionOptions") as string;
            if (extended != null)
            {
                try
                {
                    var o = new JavaScriptSerializer().Deserialize<ConnectionOptions>(extended);
                    if (o != null && o.Valid())
                        s.Options = o;
                }
                catch (ArgumentException)
                {
                }
                catch (InvalidOperationException)
                {
                }
            }
            string res = key.GetValue("AirPlaySize") as string;
            Size pixels;
            if (TryResolution(res, out pixels))
            {
                s.Size = res;
                Size ratio;
                if (TryResolution(key.GetValue("AirPlayLinkedRatio") as string, out ratio) &&
                    (ResolutionEditor.ScaleFrom(ratio, pixels.Width, true) == pixels ||
                     ResolutionEditor.ScaleFrom(ratio, pixels.Height, false) == pixels))
                    s.LinkedRatio = ratio;
            }
            int fps;
            if (int.TryParse(Convert.ToString(key.GetValue("FPS")), out fps) && fps >= 1 && fps <= 60)
                s.Fps = fps;
            s.Vsync = Convert.ToString(key.GetValue("VSync")) == "1";
            s.AirPlayGpu = Convert.ToString(key.GetValue("AirPlayGpu")) == "1";
            int value;
            if (int.TryParse(Convert.ToString(key.GetValue("UsbDecoder")), out value) && value >= 0 &&
                value < Decoders.Length)
                s.UsbDecoder = value;
            if (int.TryParse(Convert.ToString(key.GetValue("Volume")), out value) && value >= 0 && value <= 100)
                s.Volume = value;
            string flags = key.GetValue("Extra") as string ?? "";
            if (Valid(flags))
                s.Extra = flags;
        }
        return s;
    }
    internal void Save(string path = Path)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(path))
        {
            k.SetValue("AirPlaySize", Size);
            k.SetValue("AirPlayLinkedRatio", LinkedRatio.IsEmpty ? "" :
                       String.Format(CultureInfo.InvariantCulture, "{0}x{1}", LinkedRatio.Width, LinkedRatio.Height));
            k.SetValue("FPS", Fps);
            k.SetValue("VSync", Vsync ? 1 : 0);
            k.SetValue("Extra", Extra);
            k.SetValue("UsbDecoder", UsbDecoder);
            k.SetValue("Volume", Volume);
            k.SetValue("AirPlayGpu", AirPlayGpu ? 1 : 0);
            k.SetValue("ConnectionOptions", new JavaScriptSerializer().Serialize(Options));
        }
    }
    internal static bool Valid(string flags)
    {
        string[] tokens = flags.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length; i++)
        {
            switch (tokens[i])
            {
            case "-o":
            case "-nofreeze":
            case "-nohold":
            case "-bt709":
            case "-avdec":
                break;
            case "-al":
                double t;
                if (++i == tokens.Length ||
                    !double.TryParse(tokens[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                                     out t) ||
                    t < 0 || t > 5)
                    return false;
                break;
            default:
                return false;
            }
        }
        return flags.Length <= 400;
    }
    internal void ApplyToHost()
    {
        string cache = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WiredCast", "Cache");
        System.IO.Directory.CreateDirectory(cache);
        Environment.SetEnvironmentVariable(
            "GST_REGISTRY", System.IO.Path.Combine(cache, "gst" + ScreenSession.Suffix + ".bin"));
        using (var hash = System.Security.Cryptography.SHA256.Create())
        {
            var bytes = hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(
                Environment.MachineName + "|" +
                System.Security.Principal.WindowsIdentity.GetCurrent().User.Value + ScreenSession.Suffix));
            Environment.SetEnvironmentVariable("WIREDCAST_DEVICE_ID",
                                               "02:" + BitConverter.ToString(bytes, 0, 5).Replace('-', ':'));
        }
        Environment.SetEnvironmentVariable("WIREDCAST_AIRPLAY_SIZE", Size);
        Environment.SetEnvironmentVariable("WIREDCAST_FPS", Fps.ToString(CultureInfo.InvariantCulture));
        Environment.SetEnvironmentVariable("WIREDCAST_VSYNC", Vsync ? "0" : "no");
        Environment.SetEnvironmentVariable("WIREDCAST_EXTRA", Extra);
        Environment.SetEnvironmentVariable("WIREDCAST_AIRPLAY_DECODER", AirPlayGpu ? "decodebin" : null);
    }
    internal sealed class ProbeReport
    {
        public string error { get; set; }
        public string product { get; set; }
        public string version { get; set; }
        public string device { get; set; }
        public ProbeDisplay[] displays { get; set; }

        public string Summary()
        {
            if (!String.IsNullOrEmpty(error))
                return error;
            if (displays == null)
                return "The probe returned no display inventory.";
            var lines = displays.Where(d => d.state == "mode-present").Select(
                d => String.Format("Display {0}    {1}    {2} × {3}    {4} Hz    {5}", d.display_id,
                                   d.kind, d.size[0], d.size[1], d.hz, d.orientation));
            return product + "    iPadOS " + version + "    USB device " + device + Environment.NewLine +
                   String.Join(Environment.NewLine, lines);
        }
    }

    internal sealed class ProbeDisplay
    {
        public int display_id { get; set; }
        public string kind { get; set; }
        public string state { get; set; }
        public double[] size { get; set; }
        public double hz { get; set; }
        public string orientation { get; set; }
    }

    static string ReadUsbDisplays()
    {
        var path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                                          "kvm", "WiredCast.Probe.exe");
        if (!System.IO.File.Exists(path))
            return "The display probe is missing. Build WiredCast with the probe included.";
        using (var process = Process.Start(new ProcessStartInfo(path, "probe-display-streams") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        }))
        {
            string json = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (String.IsNullOrEmpty(json))
                return "The probe exited without a report. Check KVM input setup.";
            return new JavaScriptSerializer().Deserialize<ProbeReport>(json).Summary();
        }
    }

    internal static TabPage DisplayPage()
    {
        var tab = new TabPage("iPad displays") { Padding = new Padding(12) };
        var content = new TableLayoutPanel { ColumnCount = 1, RowCount = 5, Dock = DockStyle.Fill };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 4; i++)
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        tab.Controls.Add(content);
        content.Controls.Add(new Label { AutoSize = true, Dock = DockStyle.Fill,
            Text = "Choose Open in another window in the main menu to view the mirrored display." });
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        var check = new Button { Text = "External Display Diagnostics", AutoSize = true };
        actions.Controls.Add(check);
        actions.Controls.Add(new Button { Text = "Create iPad Extended Display", AutoSize = true, Enabled = false });
        content.Controls.Add(actions);
        content.Controls.Add(new Label { AutoSize = true, Dock = DockStyle.Fill,
            Text = "The tested CoreDevice outputs mirror the iPad. iPadOS offered no way to move apps to them. " +
                   "Resolution, orientation, arrangement and disconnect controls require an independent desktop." });
        content.Controls.Add(new Label { AutoSize = true, Dock = DockStyle.Fill,
            Text = "USB-only check   ·   Reads one trusted iPad. Choose Cancel to exit without restarting.",
            Margin = new Padding(3, 12, 3, 5) });
        var output = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill,
                                   ScrollBars = ScrollBars.Vertical,
                                   Text = "Check active display IDs, dimensions and refresh rates. A wireless " +
                                          "display can appear here even when AirPlay travels over USB." };
        content.Controls.Add(output);
        check.Click += async delegate
        {
            check.Enabled = false;
            output.Text = "Reading display information over USB…";
            string result;
            try { result = await System.Threading.Tasks.Task.Run(() => ReadUsbDisplays()); }
            catch (Exception e) { result = "Display check failed. " + e.Message; }
            if (tab.IsDisposed) return;
            output.Text = result;
            check.Enabled = true;
        };
        return tab;
    }

    internal static Settings Edit(IWin32Window owner, Settings old)
    {
        using (var form = new Form { Text = "WiredCast settings", ClientSize = new Size(650, 400),
                                     Font = new Font("Segoe UI", 10),
                                     FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false,
                                     MinimizeBox = false, StartPosition = FormStartPosition.CenterParent })
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 9,
                                                Padding = new Padding(12) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 196));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var media = new TabPage("Video and audio");
            var conn = new TabPage("Connection and recovery");
            tabs.TabPages.Add(media);
            tabs.TabPages.Add(conn);
            tabs.TabPages.Add(DisplayPage());
            form.Controls.Add(tabs);
            media.Controls.Add(layout);
            var options = old.Options.Copy();
            var grid = new PropertyGrid { Dock = DockStyle.Fill, SelectedObject = options,
                                          ToolbarVisible = false, PropertySort = PropertySort.Alphabetical };
            conn.Controls.Add(grid);
            var resolution = new ResolutionEditor(old);
            Size pixels = System.Drawing.Size.Empty;
            var fps = new NumericUpDown { Minimum = 1, Maximum = 60, Value = old.Fps };
            var sync = new CheckBox { Text = "Synchronize AirPlay video to audio", Checked = old.Vsync,
                                      AutoSize = true };
            var extra = new TextBox { Text = old.Extra, Dock = DockStyle.Fill };
            var decoder = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            decoder.Items.AddRange(Decoders);
            decoder.SelectedIndex = old.UsbDecoder;
            var volume = new NumericUpDown { Minimum = 0, Maximum = 100, Value = old.Volume };
            var note = new Label {
                Text = "Keep aspect ratio scales both sides together. Rotation is automatic.\r\n" +
                       "Use even numbers up to 1920 × 1080 in either orientation for H.264 video.\r\n" +
                       "Apply restarts this receiver. The device chooses the final resolution and frame rate.",
                AutoSize = true
            };
            layout.Controls.Add(new Label { Text = "AirPlay resolution (px)", AutoSize = true }, 0, 0);
            layout.Controls.Add(resolution, 1, 0);
            layout.Controls.Add(new Label { Text = "Frame rate (fps)", AutoSize = true }, 0, 1);
            layout.Controls.Add(fps, 1, 1);
            layout.Controls.Add(new Label { Text = "Playback timing", AutoSize = true }, 0, 2);
            layout.Controls.Add(sync, 1, 2);
            layout.Controls.Add(new Label { Text = "Optional AirPlay flags", AutoSize = true }, 0, 3);
            layout.Controls.Add(extra, 1, 3);
            layout.Controls.Add(new Label { Text = "Direct USB decoder", AutoSize = true }, 0, 4);
            layout.Controls.Add(decoder, 1, 4);
            layout.Controls.Add(new Label { Text = "Playback volume (%)", AutoSize = true }, 0, 5);
            layout.Controls.Add(volume, 1, 5);
            var gpu =
                new CheckBox { Text = "Prefer GPU when available", AutoSize = true, Checked = old.AirPlayGpu };
            layout.Controls.Add(new Label { Text = "AirPlay decoder", AutoSize = true }, 0, 6);
            layout.Controls.Add(gpu, 1, 6);
            layout.Controls.Add(note, 0, 7);
            layout.SetColumnSpan(note, 2);
            var actions = new FlowLayoutPanel { AutoSize = true };
            var apply = new Button { Text = "Apply", AutoSize = true };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            var defaults = new Button { Text = "Restore defaults", AutoSize = true };
            defaults.Click += delegate
            {
                var fresh = new Settings();
                resolution.ResetTo(fresh);
                fps.Value = fresh.Fps;
                sync.Checked = false;
                extra.Clear();
                gpu.Checked = false;
                decoder.SelectedIndex = 0;
                volume.Value = 100;
                options = fresh.Options;
                grid.SelectedObject = options;
            };
            var sound = new Button { Text = "Windows audio output", AutoSize = true };
            sound.Click += delegate
            {
                Process.Start(new ProcessStartInfo("ms-settings:apps-volume") { UseShellExecute = true });
            };
            actions.Dock = DockStyle.Bottom;
            actions.Controls.Add(apply);
            actions.Controls.Add(cancel);
            actions.Controls.Add(defaults);
            actions.Controls.Add(sound);
            form.Controls.Add(actions);
            form.CancelButton = cancel;
            apply.Click += delegate
            {
                if (!resolution.Read(out pixels))
                {
                    tabs.SelectedTab = media;
                    MessageBox.Show(form, "Enter two positive, even pixel counts. The longer side can be up " +
                                          "to 1920 pixels and the shorter side up to 1080 pixels.",
                                    "AirPlay resolution", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    resolution.SelectNextControl(null, true, true, true, false);
                    return;
                }
                if (!options.Valid())
                {
                    MessageBox.Show(form, "Review the receiver name and connection settings.");
                    return;
                }
                if (!Valid(extra.Text))
                {
                    MessageBox.Show(form, "Check the supported flags and audio latency range.");
                    return;
                }
                form.DialogResult = DialogResult.OK;
            };
            if (form.ShowDialog(owner) != DialogResult.OK)
                return null;
            var result = new Settings { Size = String.Format(CultureInfo.InvariantCulture, "{0}x{1}",
                                                            pixels.Width, pixels.Height),
                                        LinkedRatio = resolution.LinkedRatio,
                                        Fps = (int)fps.Value,
                                        Vsync = sync.Checked,
                                        Extra = extra.Text.Trim(),
                                        UsbDecoder = decoder.SelectedIndex,
                                        Volume = (int)volume.Value };
            result.AirPlayGpu = gpu.Checked;
            result.Options = options;
            result.Save();
            return result;
        }
    }
}
