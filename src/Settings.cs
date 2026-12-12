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
    [DisplayName("Preview color mode"),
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
    internal string UpstreamArgument()
    {
        if (Upstream == "Automatic")
            return "";
        var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name == Upstream);
        if (nic == null)
            throw new InvalidOperationException("Selected internet uplink is unavailable.");
        return " -UpstreamId " + Guid.Parse(nic.Id).ToString("D");
    }
}
internal sealed class Settings
{
    const string Path = @"Software\WiredCast";
    // The packaged receiver uses an H.264 pipeline. Larger canvases can cause
    // iPadOS to send a codec this host cannot accept even on a fast connection.
    // Load also uses this allowlist, so old 1440p/4K settings fall back to 1080p.
    internal static readonly string[] Sizes = { "1280x720", "1920x1080" };
    internal static int QualityFor(double mbps)
    {
        return mbps >= 16 ? 1 : 0;
    }
    internal string Size = "1920x1080", Extra = "";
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
            if (Array.IndexOf(Sizes, res) >= 0)
                s.Size = res;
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
            form.Controls.Add(tabs);
            media.Controls.Add(layout);
            var options = old.Options.Copy();
            var grid = new PropertyGrid { Dock = DockStyle.Fill, SelectedObject = options,
                                          ToolbarVisible = false, PropertySort = PropertySort.Alphabetical };
            conn.Controls.Add(grid);
            var size = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            size.Items.AddRange(Sizes);
            size.SelectedItem = old.Size;
            var fps = new NumericUpDown { Minimum = 1, Maximum = 60, Value = old.Fps };
            var sync = new CheckBox { Text = "Synchronize AirPlay video to audio", Checked = old.Vsync,
                                      AutoSize = true };
            var extra = new TextBox { Text = old.Extra, Dock = DockStyle.Fill };
            var decoder = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            decoder.Items.AddRange(Decoders);
            decoder.SelectedIndex = old.UsbDecoder;
            var volume = new NumericUpDown { Minimum = 0, Maximum = 100, Value = old.Volume };
            var note = new Label {
                Text = "Apply restarts this receiver. The iPad chooses the final resolution and frame rate.",
                AutoSize = true
            };
            layout.Controls.Add(new Label { Text = "AirPlay resolution", AutoSize = true }, 0, 0);
            layout.Controls.Add(size, 1, 0);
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
                size.SelectedItem = fresh.Size;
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
            var result = new Settings { Size = (string)size.SelectedItem,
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
