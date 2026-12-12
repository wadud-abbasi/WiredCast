using System;
using System.Runtime.InteropServices;
using System.Text;

internal static class Bonjour
{
    [StructLayout(LayoutKind.Sequential)]
    struct PollFd
    {
        public IntPtr socket;
        public short events, returned;
    }
    delegate void Reply(IntPtr sd, uint flags, uint index, int error, IntPtr name, IntPtr host, ushort port,
                        ushort length, IntPtr txt, IntPtr context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dnssd.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    static extern int DNSServiceResolve(out IntPtr sd, uint flags, uint index, string name, string type,
                                        string domain, Reply reply, IntPtr context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dnssd.dll")]
    static extern int DNSServiceRefSockFD(IntPtr sd);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dnssd.dll")]
    static extern int DNSServiceProcessResult(IntPtr sd);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dnssd.dll")]
    static extern void DNSServiceRefDeallocate(IntPtr sd);
    [DllImport("ws2_32.dll")]
    static extern int WSAPoll(ref PollFd fds, uint count, int milliseconds);

    internal static bool Matches(byte[] txt, string id)
    {
        for (int offset = 0; offset < txt.Length;)
        {
            int size = txt[offset++];
            if (size > txt.Length - offset)
                return false;
            if (String.Equals(Encoding.UTF8.GetString(txt, offset, size), "deviceid=" + id,
                              StringComparison.OrdinalIgnoreCase))
                return true;
            offset += size;
        }
        return false;
    }
    internal sealed class Record
    {
        public string Host;
        public ushort Port;
        public byte[] Data;
    }
    internal static Record Lookup(uint index, string name, string type, out string status)
    {
        Record found = null;
        Reply callback = delegate(IntPtr sd, uint flags, uint iface, int error, IntPtr label, IntPtr host,
                                  ushort port, ushort len, IntPtr txt, IntPtr context)
        {
            if (error != 0 || (index != 0 && iface != index))
                return;
            var record = new Record { Host = Marshal.PtrToStringAnsi(host), Port = port, Data = new byte[len] };
            if (len > 0)
                Marshal.Copy(txt, record.Data, 0, len);
            found = record;
        };
        IntPtr service;
        if (DNSServiceResolve(out service, 0, index, name, type, "local.", callback, IntPtr.Zero) != 0)
        {
            status = "Bonjour resolver unavailable";
            return null;
        }
        try
        {
            status = ReadReply(service) ? "Bonjour responded" : "Bonjour advertisement missing";
            return found;
        }
        finally
        {
            DNSServiceRefDeallocate(service);
            GC.KeepAlive(callback);
        }
    }
    static bool ReadReply(IntPtr service)
    {
        var fd = new PollFd { socket = new IntPtr(DNSServiceRefSockFD(service)), events = 0x0100 };
        int ready = WSAPoll(ref fd, 1, 3500);
        return ready > 0 && DNSServiceProcessResult(service) == 0;
    }
    delegate void Registered(IntPtr sd, uint flags, int error, IntPtr name, IntPtr type, IntPtr domain,
                             IntPtr context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dnssd.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    static extern int DNSServiceRegister(out IntPtr sd, uint flags, uint index, string name, string type,
                                         string domain, string host, ushort port, ushort length, byte[] txt,
                                         Registered callback, IntPtr context);

    internal sealed class Registration : IDisposable
    {
        IntPtr service;
        Registered callback;
        public static Registration Create(uint index, string name, string type, Record source)
        {
            var lease = new Registration();
            bool accepted = false;
            lease.callback = delegate(IntPtr sd, uint flags, int error, IntPtr instance, IntPtr regType,
                                      IntPtr domain, IntPtr context)
            {
                accepted = error == 0;
            };
            // NoAutoRename. A collision must never create an additional receiver name.
            if (DNSServiceRegister(out lease.service, 8, index, name, type, "local.", null, source.Port,
                                   (ushort)source.Data.Length, source.Data, lease.callback, IntPtr.Zero) != 0)
                return null;
            if (ReadReply(lease.service) && accepted)
                return lease;
            lease.Dispose();
            return null;
        }
        public void Dispose()
        {
            if (service != IntPtr.Zero)
            {
                DNSServiceRefDeallocate(service);
                service = IntPtr.Zero;
            }
            GC.KeepAlive(callback);
        }
    }
}
