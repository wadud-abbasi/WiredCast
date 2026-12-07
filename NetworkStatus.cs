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

internal sealed class NetworkStatus {
    [DllImport("iphlpapi.dll")] static extern int GetBestInterface(uint dest,out uint index);
    public bool UsbLink;
    public bool IpadDisabled;
    public string Text;
    static string Type(NetworkInterface n){return n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211?"Wi-Fi":"Ethernet";}
    static Dictionary<string,string> Sharing(){
        try{
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"WiredCast","sharing.json");
            return new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(path));
        } catch {return null;}
    }
    public static NetworkStatus Read(){
        var result=new NetworkStatus();
        var local=new List<string>();
        try {
            int usbIndex=-1;
            using(var s=new ManagementObjectSearcher("SELECT InterfaceIndex,PNPDeviceID FROM Win32_NetworkAdapter WHERE NetEnabled=True"))
            using(var rows=s.Get())foreach(ManagementObject row in rows){
                string id=Convert.ToString(row["PNPDeviceID"]).ToUpperInvariant();
                if(id.StartsWith(@"USB\VID_05AC")&&id.Contains(@"&CDC_0D&MI_02\"))usbIndex=Convert.ToInt32(row["InterfaceIndex"]);
                row.Dispose();
            }
            uint best;GetBestInterface(0x01010101,out best);
            NetworkInterface client=null,source=null;string clientAddress="";
            foreach(var n in NetworkInterface.GetAllNetworkInterfaces().Where(a=>a.OperationalStatus==OperationalStatus.Up)){
                var ip=n.GetIPProperties();var v4=ip.GetIPv4Properties();if(v4==null)continue;
                var addresses=ip.UnicastAddresses.Where(x=>x.Address.AddressFamily==AddressFamily.InterNetwork).Select(x=>x.Address.ToString()).ToArray();
                if(v4.Index==usbIndex){client=n;clientAddress=String.Join(", ",addresses);continue;}
                if(v4.Index==best)source=n;
                if(ip.GatewayAddresses.Count>0 && addresses.Length>0 && (n.NetworkInterfaceType==NetworkInterfaceType.Ethernet || n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211))
                    local.Add(Type(n)+" · "+n.Name+" · "+String.Join(", ",addresses)+(v4.Index==best?" (default route)":""));
            }
            result.UsbLink=client!=null;
            string label="PC internet over USB: no iPad network link detected";
            if(!result.UsbLink){
                using(var s=new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_PnPEntity WHERE Present=True AND ConfigManagerErrorCode=22"))
                using(var rows=s.Get())foreach(ManagementObject row in rows){
                    var id=Convert.ToString(row["PNPDeviceID"]);
                    if(id.StartsWith(@"USB\VID_05AC&PID_12AB\",StringComparison.OrdinalIgnoreCase))result.IpadDisabled=true;
                    row.Dispose();
                }
                if(result.IpadDisabled)label="PC internet over USB: iPad USB device disabled in Windows (Code 22)";
            }
            if(client!=null){
                var config=Sharing();
                bool shared=config!=null && config.ContainsKey("PrivateId") && String.Equals(client.Id.Trim('{','}'),config["PrivateId"].Trim('{','}'),StringComparison.OrdinalIgnoreCase)
                    && clientAddress.Split(',').Any(a=>a.Trim()=="192.168.137.1");
                string peer=null;
                using(var s=new ManagementObjectSearcher(@"root\StandardCimv2","SELECT IPAddress,State,LinkLayerAddress FROM MSFT_NetNeighbor WHERE InterfaceIndex="+usbIndex+" AND AddressFamily=2"))
                using(var rows=s.Get())foreach(ManagementObject row in rows){
                    string ip=Convert.ToString(row["IPAddress"]);int st=Convert.ToInt32(row["State"]);
                    if(ip.StartsWith("192.168.137.")&&ip!="192.168.137.1"&&ip!="192.168.137.255"&&st>=2&&!String.IsNullOrWhiteSpace(Convert.ToString(row["LinkLayerAddress"])))peer=ip;
                    row.Dispose();
                }
                label=shared ? "PC internet over USB: "+config["Upstream"]+" shared · "+(peer==null?"waiting for iPad address":"iPad "+peer) :
                    "PC internet over USB: USB network detected · sharing unconfirmed";
            }
            result.Text=label+Environment.NewLine+"Laptop LAN: "+(local.Count>0?String.Join("    |    ",local):"no Ethernet or Wi-Fi gateway detected");
        } catch(Exception e){result.Text="PC internet over USB: status unavailable"+Environment.NewLine+"Laptop LAN: "+(local.Count>0?String.Join(", ",local):e.Message);}
        return result;
    }
}
