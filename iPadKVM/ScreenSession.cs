using System;
using System.Globalization;

// Shared by the receiver, command-line helper and companion. Screen 1 keeps
// existing preferences, shortcut names and the original AirPlay identity.
internal static class ScreenSession
{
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
    internal static string ControllerTitle
    {
        get {
            return Title + "  ·  iPadKVM";
        }
    }
    internal static string ReceiverName(string name)
    {
        return name.Substring(0, Math.Min(name.Length, 48 - Suffix.Length)) + Suffix;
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
