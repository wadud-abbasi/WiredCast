using System;
using System.Globalization;
using System.Windows.Forms;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;

// Shared by the receiver, command-line helper and companion. Screen 1 keeps
// existing preferences, shortcut names and the original AirPlay identity.
internal static class ScreenSession
{
    internal const int TogglePreview = 0x8000 + 421;
    internal const int StopInput = 0x8000 + 423;
    internal const int RecommendVideo = 0x8000 + 422;
    internal static int QualityFor(double mbps) { return mbps >= 16 ? 1 : 0; }
    internal static int Owner { get; private set; }
    internal const int Limit = 8;
    internal static int Number { get; private set; }
    static ScreenSession()
    {
        Number = 1;
    }
    internal static bool Extra
    {
        get {
            return Number > 1;
        }
    }
    internal static string Suffix
    {
        get {
            return Extra ? "-" + Number : "";
        }
    }
    internal static string Title
    {
        get {
            return "WiredCast" + Suffix;
        }
    }
    internal static string ControllerTitle { get { return ControllerTitleFor(Number); } }
    internal static string ControllerTitleFor(int number)
    {
        string title = "WiredCast" + (number == 1 ? "" : "-" + number);
#if PANEL_TEST
        return title + "  ·  KVM test";
#else
        return title + "  ·  KVM";
#endif
    }
    internal static string ReceiverName(string name)
    {
        return name.Substring(0, Math.Min(name.Length, 48 - Suffix.Length)) + Suffix;
    }

    static readonly string Data = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WiredCast");

    // Run unelevated so the old environment and preferences stay with their owner.
    internal static void MigrateUserFiles()
    {
        string old = Path.Combine(Data, "iPadKVM"), current = Path.Combine(Data, "kvm");
        if (Directory.Exists(old) && !Directory.Exists(current))
            Directory.Move(old, current);
    }

    internal static bool StartOnMirror()
    {
        string file = Path.Combine(Data, "kvm", "options" + Suffix + ".json");
        try
        {
            return File.Exists(file) && HasSavedTarget(File.ReadAllText(file));
        }
        catch (Exception) { return false; }
    }

    internal static bool HasSavedTarget(string json)
    {
        var saved = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
        object value;
        if (saved.TryGetValue("StartOnMirror", out value) && !true.Equals(value))
            return false;
        if (!saved.TryGetValue("Device", out value) || !(value is string))
            return false;
        string code = (string)value;
        return code.Length == 16 && Array.TrueForAll(code.ToCharArray(), Uri.IsHexDigit);
    }

    // Application.Run(context) shows context.MainForm on entry, even if the
    // caller never called Show(). Keep the loop independent of window visibility.
    internal static void RunHidden(Form form)
    {
        using (var context = new ApplicationContext())
        {
            FormClosedEventHandler closed = delegate { context.ExitThread(); };
            form.FormClosed += closed;
            try { Application.Run(context); }
            finally { form.FormClosed -= closed; }
        }
    }

    internal static void Configure(string[] args)
    {
        int index = Array.IndexOf(args, "--screen");
        if (index < 0)
            return;
        int value;
        if (index + 1 >= args.Length ||
            !int.TryParse(args[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out value) ||
            value < 1 || value > Limit)
            throw new ArgumentException("Select a screen from 1 to " + Limit + ".");
        Number = value;
        int owner = Array.IndexOf(args, "--owner");
        if (owner >= 0 && owner + 1 < args.Length && int.TryParse(args[owner + 1], out value))
            Owner = value;
    }
}
