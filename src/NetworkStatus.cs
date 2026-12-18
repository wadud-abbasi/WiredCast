using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

internal sealed class NetworkStatus
{
    [DllImport("iphlpapi.dll")]
    static extern int GetBestInterface(uint dest, out uint index);
    public bool UsbLink, Attached, SharingConfigured, Known;
    public string UplinkKey = "";
    public uint DiscoveryIndex, LanIndex;
    public string UsbIPv4, UsbIPv6, LanIPv4, LanIPv6;
    static string Address(NetworkInterface adapter, bool ipv6)
    {
        var ip = adapter.GetIPProperties()
                     .UnicastAddresses
                     .Where(a => a.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred)
                     .Select(a => a.Address)
                     .FirstOrDefault(a => ipv6 ? a.IsIPv6LinkLocal
                                               : a.AddressFamily == AddressFamily.InterNetwork &&
                                                     !a.ToString().StartsWith("169.254."));
        return ip == null ? null : ip.ToString().Split('%')[0];
    }
    public bool IpadDisabled;
    public string Driver = "No supported USB device detected";
    public string Signature = "";
    public string Text;
    static string Type(NetworkInterface n)
    {
        return n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Ethernet";
    }
    static Dictionary<string, string> Sharing(string folder, string file)
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), folder, file);
            return new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }
    static bool SameId(string left, string right)
    {
        return String.Equals(left.Trim('{', '}'), right.Trim('{', '}'), StringComparison.OrdinalIgnoreCase);
    }
    static string Addresses(NetworkInterface n)
    {
        var all = n.GetIPProperties().UnicastAddresses.Select(a => a.Address).ToArray();
        return String.Join(
            " / ", new[] { AddressFamily.InterNetwork, AddressFamily.InterNetworkV6 }.Select(
                       f =>
                       {
                           var items = all.Where(a => a.AddressFamily == f).Select(a => a.ToString()).ToArray();
                           return (f == AddressFamily.InterNetwork ? "IPv4 " : "IPv6 ") +
                                  (items.Length == 0 ? "Unknown" : String.Join(", ", items));
                       }));
    }
    public static NetworkStatus Read(string selection = "Automatic")
    {
        var result = new NetworkStatus();
        var local = new List<string>();
        var routes = new List<string>();
        try
        {
            int usbIndex = -1;
            using (var s = new ManagementObjectSearcher("SELECT InterfaceIndex,PNPDeviceID FROM " +
                                                        "Win32_NetworkAdapter WHERE NetEnabled=True")) using (
                var rows = s.Get()) foreach (ManagementObject row in rows)
            {
                string id = Convert.ToString(row["PNPDeviceID"]).ToUpperInvariant();
                if (id.StartsWith(@"USB\VID_05AC&PID_12AB&") && id.Contains(@"&CDC_0D&MI_02\"))
                {
                    if (usbIndex >= 0)
                        throw new InvalidOperationException("Multiple active Apple USB adapters.");
                    usbIndex = Convert.ToInt32(row["InterfaceIndex"]);
                }
                row.Dispose();
            }
            using (var s = new ManagementObjectSearcher(
                       @"SELECT PNPDeviceID,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Present=True " +
                       @"AND PNPDeviceID LIKE 'USB\\VID_05AC%'")) using (var rows =
                                                                             s.Get()) foreach (ManagementObject
                                                                                                   row in rows)
            {
                string id = Convert.ToString(row["PNPDeviceID"]);
                if (!id.StartsWith(@"USB\VID_05AC&PID_12AB\", StringComparison.OrdinalIgnoreCase))
                    continue;
                result.Attached = true;
                int code = Convert.ToInt32(row["ConfigManagerErrorCode"]);
                result.IpadDisabled = code == 22;
                result.Driver = code == 0 ? "Apple composite driver ready"
                                          : "Apple USB driver Code " + code + (code == 22 ? " (disabled)" : "");
            }
            uint best;
            GetBestInterface(0x01010101, out best);
            NetworkInterface client = null, selected = null;
            string dnsServers = "";
            var adapters = NetworkInterface.GetAllNetworkInterfaces();
            foreach (var n in adapters.Where(a => a.OperationalStatus == OperationalStatus.Up))
            {
                var ip = n.GetIPProperties();
                var v4 = n.Supports(NetworkInterfaceComponent.IPv4) ? ip.GetIPv4Properties() : null;
                var index = v4 == null ? -1 : v4.Index;
                if (index >= 0 && index == usbIndex)
                {
                    client = n;
                    continue;
                }
                if (ip.GatewayAddresses.Count > 0 &&
                    (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                     n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211))
                {
                    var gateway = ip.GatewayAddresses.FirstOrDefault(
                        g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                             !g.Address.Equals(IPAddress.Any));
                    if (gateway != null && Address(n, false) != null &&
                        (selection == "Automatic" ? index == best : n.Name == selection))
                    {
                        selected = n;
                        // A new network on the same dock can retain the adapter GUID.
                        // Include the gateway and DNS supplied to our USB DHCP server.
                        dnsServers = String.Join(",", ip.DnsAddresses.Where(
                            a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                            .Take(3).Select(a => a.ToString()));
                        result.UplinkKey = n.Id + "|" + gateway.Address + "|" + dnsServers;
                    }
                    if (index == best)
                    {
                        result.LanIndex = best;
                        result.LanIPv4 = Address(n, false);
                        result.LanIPv6 = Address(n, true);
                    }
                    routes.Add(n.Id + " " + Addresses(n));
                    local.Add(Type(n) + " · " + n.Name + " · " + Addresses(n) + " · " + (n.Speed / 1000000) +
                              " Mbps" + (index == best ? " (default)" : ""));
                }
            }
            result.UsbLink = client != null;
            result.DiscoveryIndex = client != null ? (uint)usbIndex : best;
            string label = "No device network link detected";
            if (client != null)
            {
                result.UsbIPv4 = Address(client, false);
                result.UsbIPv6 = Address(client, true);
                var nat = Sharing("WiredCast-Network", "winnat.json");
                string natId;
                bool usingNat =
                    nat != null && nat.TryGetValue("PrivateId", out natId) && SameId(client.Id, natId);
                var config = usingNat ? nat : (Sharing("WiredCast-Network", "sharing.json") ??
                                               Sharing("WiredCast", "sharing.json"));
                string privateId, publicId;
                NetworkInterface upstream = null;
                if (config != null && config.TryGetValue("PrivateId", out privateId) &&
                    SameId(client.Id, privateId) && config.TryGetValue("PublicId", out publicId))
                    upstream = selected != null && SameId(selected.Id, publicId) ? selected : null;
                bool dhcp = result.UsbIPv4 != null &&
                            IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(
                                ep => ep.Port == 67 && (ep.Address.ToString() == result.UsbIPv4 ||
                                                        (usingNat && ep.Address.Equals(IPAddress.Any))));
                result.SharingConfigured = upstream != null && dhcp &&
                                           upstream.GetIPProperties().GatewayAddresses.Any(
                                               g => g.Address.AddressFamily == AddressFamily.InterNetwork);
                if (usingNat)
                {
                    string ready, gateway, owner, dns;
                    using (var process = System.Diagnostics.Process.GetCurrentProcess())
                    {
                        result.SharingConfigured =
                            result.SharingConfigured && nat.TryGetValue("Ready", out ready) &&
                            (!nat.TryGetValue("DnsServers", out dns) || dns == dnsServers) &&
                            String.Equals(ready, "true", StringComparison.OrdinalIgnoreCase) &&
                            nat.TryGetValue("HostAddress", out gateway) && gateway == result.UsbIPv4 &&
                            nat.TryGetValue("OwnerPid", out owner) && owner == process.Id.ToString() &&
                            File.Exists(Path.Combine(
                                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                "WiredCast-Network", "usb-lease.txt"));
                    }
                }
                if (result.SharingConfigured)
                    label = (usingNat ? "WinNAT" : "ICS") + " and DHCP on " + upstream.Name;
                else
                    label = dhcp ? "USB DHCP active, check the uplink" : "USB connected, waiting for DHCP";
                label += " · " + client.Name + " · USB host " + Addresses(client);
                if (client.Speed >= 1000000)
                    label += " · " + (client.Speed / 1000000) + " Mbps";
                var peers = new List<string>();
                using (
                    var s = new ManagementObjectSearcher(
                        @"root\StandardCimv2",
                        "SELECT IPAddress,State,LinkLayerAddress FROM MSFT_NetNeighbor WHERE InterfaceIndex=" +
                            usbIndex)) using (var rows = s.Get()) foreach (ManagementObject row in rows)
                {
                    IPAddress address;
                    var state = Convert.ToInt32(row["State"]);
                    if (state < 2 || state > 5 ||
                        !IPAddress.TryParse(Convert.ToString(row["IPAddress"]), out address) ||
                        String.IsNullOrWhiteSpace(Convert.ToString(row["LinkLayerAddress"])))
                        continue;
                    if (address.IsIPv6Multicast || address.Equals(IPAddress.Broadcast) ||
                        address.ToString().EndsWith(".255"))
                        continue;
                    peers.Add(address.ToString());
                }
                label +=
                    " · Possible device address    " + (peers.Count == 0 ? "Unknown" : String.Join(", ", peers));
            }
            result.Known = true;
            result.Signature = best + "|" + usbIndex + "|" + String.Join("|", routes.OrderBy(x => x));
            result.Text =
                "USB sharing    " + label + Environment.NewLine + "Local network    " +
                (local.Count > 0 ? String.Join("    |    ", local) : "no Ethernet or Wi-Fi gateway detected") +
                Environment.NewLine + "USB driver    " + result.Driver;
        }
        catch (Exception e)
        {
            result.Text = "USB sharing    Status unavailable" + Environment.NewLine + "Local network    " +
                          (local.Count > 0 ? String.Join(", ", local) : e.Message);
        }
        return result;
    }
}
