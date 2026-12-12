using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// Fixed x64 libusb-win32 v1 ABI from lusb0_usb.h. This model was verified on PID 12AB.
internal static class ModeTool
{
    const string Dll = "libusb0.dll";
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    struct Node
    {
        public IntPtr next, previous;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)]
        public string path;
        public IntPtr first;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Descriptor
    {
        public byte length, type;
        public ushort version;
        public byte cls, sub, protocol, packet;
        public ushort vendor, product;
    }
    [DllImport(Dll)]
    static extern void usb_init();
    [DllImport(Dll)]
    static extern int usb_find_busses();
    [DllImport(Dll)]
    static extern int usb_find_devices();
    [DllImport(Dll)]
    static extern IntPtr usb_get_busses();
    [DllImport(Dll)]
    static extern IntPtr usb_open(IntPtr device);
    [DllImport(Dll)]
    static extern int usb_close(IntPtr handle);
    [DllImport(Dll)]
    static extern int usb_control_msg(IntPtr handle, int type, int request, int value, int index,
                                      [Out] byte[] data, int size, int timeout);
    static byte[] ReadDescriptor(IntPtr handle, int type, int index, int length)
    {
        byte[] bytes = new byte[length];
        if (usb_control_msg(handle, 0x80, 6, type << 8 | index, 0, bytes, length, 2000) != length ||
            bytes[1] != type)
            throw new InvalidOperationException("Incomplete USB descriptor.");
        return bytes;
    }

    // usbccgp consumes zero-based configuration indices. bConfigurationValue is a different field.
    static int Inspect(IntPtr handle, bool requestNetwork)
    {
        byte[] mode = new byte[4];
        if (usb_control_msg(handle, 0xc0, 0x45, 0, 0, mode, 4, 2000) != 4)
            return 4;
        int count = ReadDescriptor(handle, 1, 0, 18)[17];
        int initial = -1, network = -1;
        bool valeria = false;
        for (int i = 0; i < count; ++i)
        {
            byte[] header = ReadDescriptor(handle, 2, i, 9);
            int length = header[2] | header[3] << 8;
            if (length < 9)
                return 5;
            byte[] config = ReadDescriptor(handle, 2, i, length);
            bool mux = false, photos = false, ncm = false, data = false;
            for (int off = 0; off < length; off += config[off])
            {
                if (length - off < 2 || config[off] < 2 || config[off] > length - off)
                    return 5;
                if (config[off + 1] != 4)
                    continue;
                if (config[off] < 9)
                    return 5;
                int cls = config[off + 5], sub = config[off + 6], protocol = config[off + 7];
                mux |= cls == 255 && sub == 254 && protocol == 2;
                photos |= cls == 6 && sub == 1;
                ncm |= cls == 2 && sub == 13;
                data |= cls == 10;
                valeria |= cls == 255 && sub == 42;
            }
            if (mux && photos && header[4] == 2)
                initial = i;
            if (mux && ncm && data)
            {
                if (network >= 0)
                    return 5;
                network = i;
            }
        }
        Console.WriteLine("Mode={0} Count={1} Initial={2} Network={3} Valeria={4}", String.Join(".", mode),
                          count, initial, network, valeria);
        if (!requestNetwork)
            return 0;
        if (initial < 0 || network >= 0 || valeria || mode[0] != mode[1])
            return 5;
        return usb_control_msg(handle, 0xc0, 0x52, 0, 3, mode, 1, 2000) == 1 && mode[0] == 0 ? 0 : 6;
    }
    static int Main(string[] args)
    {
        if (args.Length > 0 && (args[0] == "cycle-port" || args[0] == "check-port"))
            return UsbPort.Run(args);
        if (args.Length != 1 || (args[0] != "get" && args[0] != "network"))
            return 2;
        usb_init();
        usb_find_busses();
        usb_find_devices();
        var found = new List<IntPtr>();
        for (IntPtr b = usb_get_busses(); b != IntPtr.Zero;)
        {
            var bus = (Node)Marshal.PtrToStructure(b, typeof(Node));
            for (IntPtr p = bus.first; p != IntPtr.Zero;)
            {
                var dev = (Node)Marshal.PtrToStructure(p, typeof(Node));
                var desc = (Descriptor)Marshal.PtrToStructure(IntPtr.Add(p, Marshal.SizeOf(typeof(Node))),
                                                              typeof(Descriptor));
                if (desc.vendor == 0x05ac && desc.product == 0x12ab)
                    found.Add(p);
                p = dev.next;
            }
            b = bus.next;
        }
        if (found.Count != 1)
        {
            Console.Error.WriteLine(
                found.Count == 0
                    ? "The USB backend exposes no supported iPad. Check its Windows driver state."
                    : "The USB backend exposes multiple matching entries. No configuration was selected.");
            return 2;
        }
        IntPtr handle = usb_open(found[0]);
        if (handle == IntPtr.Zero)
            return 3;
        try
        {
            return Inspect(handle, args[0] == "network");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 5;
        }
        finally
        {
            usb_close(handle);
        }
    }
}
