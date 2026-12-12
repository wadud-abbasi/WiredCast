using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

// One IPv4 lease on the private Apple network. Windows WinNAT handles routing.
internal static class UsbDhcp
{
    [StructLayout(LayoutKind.Sequential)]
    struct Buffer
    {
        public uint length;
        public IntPtr data;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Message
    {
        public IntPtr address;
        public int addressLength;
        public IntPtr buffers;
        public uint count;
        public Buffer control;
        public uint flags;
    }
    [DllImport("ws2_32.dll", SetLastError = true)]
    static extern int WSASendMsg(IntPtr socket, ref Message message, uint flags, out uint sent, IntPtr overlap,
                                 IntPtr callback);
    static void Option(List<byte> packet, byte code, byte[] value)
    {
        packet.Add(code);
        packet.Add((byte)value.Length);
        packet.AddRange(value);
    }
    internal static byte[] Respond(byte[] request, int length, byte[] host, byte[] client, byte[] dns,
                                   ref string tenant, out bool ack)
    {
        ack = false;
        if (length < 240 || length > request.Length || request[0] != 1 || request[1] != 1 || request[2] != 6 ||
            request[236] != 99 || request[237] != 130 || request[238] != 83 || request[239] != 99 ||
            BitConverter.ToUInt32(request, 24) != 0)
            return null;
        int kind = 0;
        byte[] wanted = null, server = null;
        for (int i = 240; i < length;)
        {
            int code = request[i++];
            if (code == 255)
                break;
            if (code == 0)
                continue;
            if (i >= length)
                return null;
            int size = request[i++];
            if (size > length - i)
                return null;
            if (code == 53 && size == 1)
                kind = request[i];
            if ((code == 50 || code == 54) && size == 4)
            {
                byte[] ip = new byte[4];
                Array.Copy(request, i, ip, 0, 4);
                if (code == 50)
                    wanted = ip;
                else
                    server = ip;
            }
            i += size;
        }
        if ((kind != 1 && kind != 3) || (server != null && !server.SequenceEqual(host)))
            return null;
        string mac = BitConverter.ToString(request, 28, 6);
        if (tenant != null && !String.Equals(tenant, mac, StringComparison.Ordinal))
            return null;
        bool renewal = BitConverter.ToUInt32(request, 12) != 0;
        if (kind == 3 && wanted == null && !renewal)
            return null;
        if (kind == 3 && wanted == null)
        {
            wanted = new byte[4];
            Array.Copy(request, 12, wanted, 0, 4);
        }
        bool nak = kind == 3 && !client.SequenceEqual(wanted);
        if (!nak)
            tenant = mac;
        var header = new byte[240];
        header[0] = 2;
        header[1] = 1;
        header[2] = 6;
        Array.Copy(request, 4, header, 4, 4);
        Array.Copy(request, 10, header, 10, 2);
        Array.Copy(request, 28, header, 28, 16);
        Array.Copy(request, 236, header, 236, 4);
        if (!nak)
            Array.Copy(client, 0, header, 16, 4);
        var output = new List<byte>(header);
        Option(output, 53, new byte[] { (byte)(kind == 1 ? 2 : nak ? 6 : 5) });
        Option(output, 54, host);
        if (!nak)
        {
            Option(output, 51, new byte[] { 0, 0, 2, 88 });
            Option(output, 1, new byte[] { 255, 255, 255, 0 });
            Option(output, 3, host);
            Option(output, 6, dns);
        }
        output.Add(255);
        while (output.Count < 300)
            output.Add(0);
        ack = kind == 3 && !nak;
        return output.ToArray();
    }
    internal static void Send(Socket socket, int index, byte[] host, IPEndPoint target, byte[] reply)
    {
        // IP_PKTINFO supplies both the source IP and outbound interface, including for broadcasts.
        var dst = new byte[16];
        dst[0] = 2;
        dst[2] = (byte)(target.Port >> 8);
        dst[3] = (byte)target.Port;
        Array.Copy(target.Address.GetAddressBytes(), 0, dst, 4, 4);
        var control = new byte[24];
        BitConverter.GetBytes(24L).CopyTo(control, 0);
        BitConverter.GetBytes(19).CopyTo(control, 12);
        host.CopyTo(control, 16);
        BitConverter.GetBytes(index).CopyTo(control, 20);
        var pins = new List<GCHandle>();
        IntPtr buffer = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Buffer)));
        try
        {
            foreach (var data in new[] { dst, reply, control })
                pins.Add(GCHandle.Alloc(data, GCHandleType.Pinned));
            Marshal.StructureToPtr(
                new Buffer { length = (uint)reply.Length, data = pins[1].AddrOfPinnedObject() }, buffer, false);
            var msg = new Message {
                address = pins[0].AddrOfPinnedObject(), addressLength = 16, buffers = buffer, count = 1,
                control = new Buffer { length = (uint)control.Length, data = pins[2].AddrOfPinnedObject() }
            };
            uint sent;
            if (WSASendMsg(socket.Handle, ref msg, 0, out sent, IntPtr.Zero, IntPtr.Zero) != 0)
                throw new SocketException(Marshal.GetLastWin32Error());
        }
        finally
        {
            foreach (var pin in pins)
                pin.Free();
            Marshal.FreeHGlobal(buffer);
        }
    }
    static int Main(string[] args)
    {
        try
        {
            if (args.Length != 6 || IntPtr.Size != 8)
                return 2;
            int index = int.Parse(args[0]);
            Guid adapter = Guid.Parse(args[1]);
            byte[] host = IPAddress.Parse(args[2]).GetAddressBytes(), client = (byte[])host.Clone();
            client[3] = 2;
            var servers = args[3]
                              .Split(',')
                              .Select(IPAddress.Parse)
                              .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                              .Take(3)
                              .ToArray();
            if (host.Length != 4 || host[3] != 1 || servers.Length == 0)
                return 2;
            byte[] dns = servers.SelectMany(a => a.GetAddressBytes()).ToArray();
            using (var owner = Process.GetProcessById(int.Parse(args[4]))) using (
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                var nic = NetworkInterface.GetAllNetworkInterfaces().Single(n => Guid.Parse(n.Id) == adapter);
                if (nic.GetIPProperties().GetIPv4Properties().Index != index)
                    return 2;
                socket.ExclusiveAddressUse = true;
                socket.EnableBroadcast = true;
                socket.ReceiveTimeout = 1500;
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);
                socket.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)28, 1);
                socket.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)29, index);
                socket.Bind(new IPEndPoint(IPAddress.Any, 67));
                var input = new byte[1500];
                string tenant = null;
                while (!owner.HasExited)
                {
                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    SocketFlags flags = SocketFlags.None;
                    IPPacketInformation info;
                    int size;
                    try
                    {
                        size =
                            socket.ReceiveMessageFrom(input, 0, input.Length, ref flags, ref remote, out info);
                    }
                    catch (SocketException e)
                    {
                        if (e.SocketErrorCode == SocketError.TimedOut)
                            continue;
                        throw;
                    }
                    if (info.Interface != index || ((IPEndPoint)remote).Port != 68 ||
                        flags.HasFlag(SocketFlags.Truncated))
                        continue;
                    if (nic.OperationalStatus != OperationalStatus.Up ||
                        nic.GetIPProperties().GetIPv4Properties().Index != index)
                        break;
                    bool ack;
                    var reply = Respond(input, size, host, client, dns, ref tenant, out ack);
                    if (reply == null)
                        continue;
                    Send(socket, index, host, new IPEndPoint(IPAddress.Broadcast, 68), reply);
                    if (ack)
                        File.WriteAllText(args[5], new IPAddress(client).ToString());
                }
            }
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
