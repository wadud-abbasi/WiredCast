using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;

internal static class DhcpRegression
{
    public static void Run()
    {
        byte[] host = { 192, 168, 226, 1 }, client = { 192, 168, 226, 2 }, dns = { 192, 168, 1, 1 };
        byte[] packet = new byte[300];
        packet[0] = 1;
        packet[1] = 1;
        packet[2] = 6;
        packet[28] = 2;
        byte[] options = { 99, 130, 83, 99, 53, 1, 1, 255 };
        options.CopyTo(packet, 236);
        string tenant = null;
        bool ack;
        var offer = UsbDhcp.Respond(packet, packet.Length, host, client, dns, ref tenant, out ack);
        if (offer == null || ack || offer[242] != 2 || !offer.Skip(16).Take(4).SequenceEqual(client))
            throw new Exception("Invalid DHCP offer");
        byte[] request = { 53, 1, 3, 54, 4, 192, 168, 226, 1, 50, 4, 192, 168, 226, 2, 255 };
        request.CopyTo(packet, 240);
        var reply = UsbDhcp.Respond(packet, packet.Length, host, client, dns, ref tenant, out ack);
        if (!ack || reply == null || reply[242] != 5)
            throw new Exception("Missing DHCP acknowledgement");
        packet[248] = 9;
        if (UsbDhcp.Respond(packet, packet.Length, host, client, dns, ref tenant, out ack) != null)
            throw new Exception("Answered another server's request");
        packet[248] = 1;
        packet[28] = 4;
        if (UsbDhcp.Respond(packet, packet.Length, host, client, dns, ref tenant, out ack) != null)
            throw new Exception("Accepted an additional client");
        packet[28] = 2;
        if (UsbDhcp.Respond(packet, 246, host, client, dns, ref tenant, out ack) != null)
            throw new Exception("Accepted a truncated option");
        int index = NetworkInterface.LoopbackInterfaceIndex;
        using (var receiver = new Socket(
                   AddressFamily.InterNetwork, SocketType.Dgram,
                   ProtocolType.Udp)) using (var sender = new Socket(AddressFamily.InterNetwork,
                                                                     SocketType.Dgram, ProtocolType.Udp))
        {
            receiver.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)28, 1);
            receiver.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)29, index);
            receiver.ReceiveTimeout = 3000;
            receiver.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            sender.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            UsbDhcp.Send(sender, index, IPAddress.Loopback.GetAddressBytes(),
                         (IPEndPoint)receiver.LocalEndPoint, reply);
            var output = new byte[512];
            int n = receiver.Receive(output);
            if (!output.Take(n).SequenceEqual(reply))
                throw new Exception("DHCP socket round trip failed");
        }
        Console.WriteLine("PASS DHCP offer, acknowledgement, client isolation, malformed options and scoped " +
                          "Windows socket round trip");
    }
}
