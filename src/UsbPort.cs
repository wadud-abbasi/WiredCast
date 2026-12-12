using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

// usbioctl.h: compare the live port's driver key before allowing a port cycle.
internal static class UsbPort
{
    static Guid hubClass = new Guid("F18A0E88-C30C-11D0-8815-00A0C906BED8");
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_List_SizeW(out int length, ref Guid cls, string id, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_ListW(ref Guid cls, string id, [Out] char[] buffer, int length,
                                                    uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
                                            uint disposition, uint attributes, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inSize,
                                       [Out] byte[] output, int outSize, out int bytes, IntPtr overlap);
    internal static int Run(string[] args)
    {
        int port;
        if (args.Length != 4 || !int.TryParse(args[2], out port) || port < 1 || port > 255)
            return 2;
        try
        {
            int length;
            if (CM_Get_Device_Interface_List_SizeW(out length, ref hubClass, args[1], 0) != 0 || length < 3 ||
                length > 32768)
                throw new InvalidOperationException("USB hub interface unavailable.");
            char[] links = new char[length];
            if (CM_Get_Device_Interface_ListW(ref hubClass, args[1], links, length, 0) != 0)
                throw new InvalidOperationException("USB hub changed during lookup.");
            var names = new string(links).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
            if (names.Length != 1)
                throw new InvalidOperationException("USB hub identity is ambiguous.");
            using (var hub = CreateFile(names[0], 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (hub.IsInvalid)
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                var request = new byte[8];
                BitConverter.GetBytes(port).CopyTo(request, 0);
                var info = new byte[4096];
                int bytes;
                if (!DeviceIoControl(hub, 0x220420, request, 8, info, info.Length, out bytes, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                int size = BitConverter.ToInt32(info, 4);
                if (size < 10 || size > bytes ||
                    !String.Equals(Encoding.Unicode.GetString(info, 8, size - 8).TrimEnd('\0'), args[3],
                                   StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "The USB port does not match the selected iPad driver.");
                if (args[0] == "check-port")
                {
                    Console.WriteLine("iPad port and driver key match.");
                    return 0;
                }
                var reply = new byte[8];
                if (!DeviceIoControl(hub, 0x220444, request, 8, reply, 8, out bytes, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                if (bytes < 8 || BitConverter.ToUInt32(reply, 4) != 0)
                    throw new InvalidOperationException("The hub declined the port cycle.");
                return 0;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
