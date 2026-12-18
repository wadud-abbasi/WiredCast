using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

#if !PANEL_TEST
[assembly: System.Reflection.AssemblyProduct("WiredCast KVM")]
[assembly: System.Reflection.AssemblyVersion("1.0.3.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.3.0")]
#endif

static class Program
{
    internal static string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WiredCast", "kvm");
    internal static string Here = AppDomain.CurrentDomain.BaseDirectory;
    [DllImport("user32.dll")]
    static extern bool SetProcessDpiAwarenessContext(IntPtr context);

    internal static ProcessStartInfo Python(params string[] args)
    {
        foreach (string arg in args)
            if (!Regex.IsMatch(arg, @"^[a-zA-Z0-9-]+$"))
                throw new ArgumentException("Invalid command option");
        var python = Path.Combine(Root, "runtime", "Scripts", "python.exe");
        if (!File.Exists(python))
            throw new IOException("In KVM, open Diagnostics and select Set up input.");
        return new ProcessStartInfo(python, "-I -u -B \"" + Path.Combine(Here, "bridge.py") + "\" " +
                                                String.Join(" ", args)) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
    }
    static void SystemProbe()
    {
        using (var query = new ManagementObjectSearcher(
                   "SELECT Caption,Version,OSArchitecture FROM Win32_OperatingSystem")) foreach (var x in query
                                                                                                     .Get())
            Console.WriteLine("{0} {1} {2}", x["Caption"], x["Version"], x["OSArchitecture"]);
        using (var query = new ManagementObjectSearcher(
                   "SELECT DeviceID,Name,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE " +
                   "Present=True")) foreach (var x in query.Get())
        {
            string id = x["DeviceID"] as string ?? "";
            if (id.StartsWith(@"USB\VID_05AC") ||
                Regex.IsMatch("" + x["Name"], "UCSI|USB Function|USB Device.Side", RegexOptions.IgnoreCase))
                Console.WriteLine("{0} {1} CM={2}", id.Split('\\').ElementAtOrDefault(1), x["Name"],
                                  x["ConfigManagerErrorCode"]);
        }
        using (
            var
                query =
                    new ManagementObjectSearcher(
                        "SELECT DeviceID,DriverVersion,InfName,DeviceName FROM " +
                        "Win32_PnPSignedDriver")) foreach (var x in query.Get()) if (("" + x["DeviceID"])
                                                                                         .StartsWith(
                                                                                             @"USB\VID_05AC"))
            Console.WriteLine("{0} {1} {2}", x["DeviceName"], x["DriverVersion"], x["InfName"]);
        foreach (var screen in Screen.AllScreens)
            Console.WriteLine("{0} {1}", screen.DeviceName, screen.Bounds);
    }
    [STAThread]
    static int Main(string[] args)
    {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        try
        {
            ScreenSession.Configure(args);
            if (args.Length == 0 || args[0] != "self-test")
                ScreenSession.MigrateUserFiles();
            Environment.SetEnvironmentVariable("WIREDCAST_KVM_SUFFIX", ScreenSession.Suffix);
            if (args.Length == 0 || args[0] == "tray")
            {
                if (Path.GetFileNameWithoutExtension(Application.ExecutablePath)
                        .Equals("KVM", StringComparison.OrdinalIgnoreCase) ||
                    args.Length > 0)
                    Tray.Run(args.Contains("--start"), args.Contains("--on-mirror"), args.Contains("--standby"));
                else
                    Console.WriteLine("probe | list-devices | list-services | test-pointer --dx 100 --dy 0 | " +
                                      "test-click | test-scroll | test-keyboard | self-test");
                return 0;
            }
            if (args[0] == "guard")
            {
                CaptureInput.Guard(int.Parse(args[1]));
                return 0;
            }

            if (args[0] == "self-test")
            {
                Tests.Run();
                return 0;
            }
            if (args[0] == "test-link" && args.Length == 1)
            {
                var saved = Options.Load();
                if (!Options.Apple(saved.Input) || !Regex.IsMatch(saved.Device ?? "", "^[a-f0-9]{16}$"))
                    throw new IOException("Select a trusted device in KVM and start control first.");
                args = new[] { "test-link", "--device", saved.Device };
                string flag = Options.RouteFlag(saved.Input);
                if (flag != "")
                    args = args.Concat(new[] { flag }).ToArray();
            }

            if (args[0] == "preview")
            {
                var v = Preview.Read(null);
                if (v == null)
                {
                    Console.WriteLine("No active WiredCast picture");
                    return 2;
                }
                Console.WriteLine("{0} frame {1}   {2} x {3}    {4}", v.Mode, v.Frames, v.Width, v.Height,
                                  v.Picture);
                return 0;
            }
            if (args[0] == "probe")
                SystemProbe();
            using (var p = Process.Start(Python(args)))
            {
                p.StandardInput.Close();
                p.BeginErrorReadLine();
                p.OutputDataReceived += (o, e) =>
                {
                    if (e.Data != null)
                        Console.WriteLine(e.Data);
                };
                p.BeginOutputReadLine();
                if (!p.WaitForExit(args[0] == "mount-ddi" ? 300000 : 45000))
                {
                    p.Kill();
                    throw new TimeoutException("Device timed out");
                }
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
