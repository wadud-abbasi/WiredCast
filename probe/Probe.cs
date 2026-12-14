using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal static class Probe
{
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    static List<object> UsbDevices()
    {
        var devices = new List<object>();
        using (var query = new ManagementObjectSearcher(
            @"SELECT Name, PNPDeviceID, Service, ConfigManagerErrorCode FROM Win32_PnPEntity
              WHERE PNPDeviceID LIKE 'USB\\VID_05AC%' OR Service='usbvideo'"))
        using (var rows = query.Get())
        foreach (ManagementObject row in rows)
        using (row)
        {
            string id = Convert.ToString(row["PNPDeviceID"]);
            if (!id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase)) continue;
            devices.Add(new { hardware = id.Split('\\')[1], name = row["Name"],
                              driver = row["Service"], code = row["ConfigManagerErrorCode"] });
        }
        return devices;
    }

    static Dictionary<string, string> Txt(byte[] data)
    {
        var result = new Dictionary<string, string>();
        for (int offset = 0; offset < data.Length;)
        {
            int len = data[offset++];
            if (len > data.Length - offset) throw new InvalidDataException("Truncated Bonjour TXT record");
            string field = Encoding.UTF8.GetString(data, offset, len);
            offset += len;
            int split = field.IndexOf('=');
            if (split < 1) continue;
            string key = field.Substring(0, split);
            if (key == "model" || key == "features" || key == "srcvers" || key == "flags")
                result[key] = field.Substring(split + 1);
        }
        return result;
    }

    static List<object> ReceiverConnections(NetworkStatus usb)
    {
        var result = new List<object>();
        foreach (Process process in Process.GetProcessesByName("uxplay"))
        using (process)
        using (var query = new ManagementObjectSearcher(@"root\StandardCimv2",
            "SELECT LocalAddress,LocalPort FROM MSFT_NetTCPConnection WHERE State=5 AND OwningProcess=" + process.Id))
        using (var rows = query.Get())
        foreach (ManagementObject row in rows)
        using (row)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(Convert.ToString(row["LocalAddress"]), out ip)) continue;
            bool bound = ip.ToString() == usb.UsbIPv4 ||
                         (ip.IsIPv6LinkLocal && ip.ToString().Split('%')[0] == usb.UsbIPv6 &&
                          (ip.ScopeId == 0 || ip.ScopeId == usb.DiscoveryIndex));
            result.Add(new { pid = process.Id, port = row["LocalPort"], usb_address = bound });
        }
        return result;
    }

    static int Network(string[] args)
    {
        bool airplay = args[0] == "probe-airplay-extension";
        if (args.Length != 1 && !(airplay && args.Length == 3 && args[1] == "--receiver" &&
                                  Regex.IsMatch(args[2], @"^[\p{L}\p{N} ._-]{1,63}$")))
            throw new ArgumentException("Expected probe-usb-network or probe-airplay-extension [--receiver NAME]");
        var status = NetworkStatus.Read();
        var report = new Dictionary<string, object>();
        report["command"] = args[0];
        report["interfaces"] = NetworkInterface.GetAllNetworkInterfaces().Select(n => new {
            name = n.Name, type = n.NetworkInterfaceType.ToString(), state = n.OperationalStatus.ToString(),
            index = n.Supports(NetworkInterfaceComponent.IPv4) ? n.GetIPProperties().GetIPv4Properties().Index : -1
        }).ToArray();
        report["devices"] = UsbDevices();
        report["extended_desktop_verified"] = false;
        if (!status.Known || !status.UsbLink || status.DiscoveryIndex == 0)
            report["error"] = !status.Known ? status.Text : "No active iPad USB NCM adapter. LAN discovery skipped.";
        else
        {
            report["usb_index"] = status.DiscoveryIndex;
            report["usb_ipv4"] = status.UsbIPv4;
            report["usb_ipv6"] = status.UsbIPv6;
            report["uxplay_established_tcp"] = ReceiverConnections(status);
            if (airplay)
            {
                string reason;
                string name = args.Length == 3 ? args[2] : "WiredCast";
                var record = Bonjour.Lookup(status.DiscoveryIndex, name, "_airplay._tcp", out reason);
                report["receiver"] = name;
                report["discovery"] = reason;
                if (record == null) report["error"] = reason + " on the USB adapter. LAN discovery skipped.";
                else
                {
                    report["txt"] = Txt(record.Data);
                    report["port"] = (ushort)IPAddress.NetworkToHostOrder((short)record.Port);
                }
                report["blocker"] = "AirPlay discovery does not establish interactive iPadOS window support.";
            }
        }
        Console.WriteLine(Json.Serialize(report));
        return report.ContainsKey("error") ? 1 : 0;
    }

    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0 || args[0] == "--help")
            {
                Console.WriteLine("WiredCast.Probe probe-usb-network | probe-airplay-extension [--receiver NAME]");
                Console.WriteLine("WiredCast.Probe probe-device | list-services | list-displays | probe-display-streams");
                Console.WriteLine("WiredCast.Probe test-external-display | test-concurrent-streams " +
                                  "[--live [--secondary | --display ID] [--preview]]");
                Console.WriteLine("Device commands accept --device FINGERPRINT. Only --live starts temporary video.");
                return 0;
            }
            if (args[0] == "probe-usb-network" || args[0] == "probe-airplay-extension")
                return Network(args);
            if (args.Any(a => !Regex.IsMatch(a, @"\A[a-zA-Z0-9-]+\z")))
                throw new ArgumentException("Invalid option. See --help.");
            var python = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                      @"WiredCast\kvm\runtime\Scripts\python.exe");
            if (!File.Exists(python))
                throw new FileNotFoundException("In KVM Diagnostics, select Set up input to install the probe runtime.");
            var start = new ProcessStartInfo(python, "-I -B -u - " + String.Join(" ", args)) {
                UseShellExecute = false, RedirectStandardInput = true
            };
            using (var script = Assembly.GetExecutingAssembly().GetManifestResourceStream("display_probe.py"))
            using (var child = Process.Start(start))
            {
                using (var input = child.StandardInput.BaseStream) script.CopyTo(input);
                child.WaitForExit();
                return child.ExitCode;
            }
        }
        catch (Exception error)
        {
            Console.WriteLine(Json.Serialize(new { error = error.Message, extended_desktop_verified = false }));
            return 1;
        }
    }
}
