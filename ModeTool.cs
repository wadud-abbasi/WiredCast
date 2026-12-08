using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// Fixed x64 libusb-win32 v1 ABI from lusb0_usb.h. This model was verified on PID 12AB.
internal static class ModeTool {
    const string Dll="libusb0.dll";
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Ansi)]
    struct Node {public IntPtr next,previous;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=512)]public string path;public IntPtr first;}
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    struct Descriptor {public byte length,type;public ushort version;public byte cls,sub,protocol,packet;public ushort vendor,product;}
    [DllImport(Dll)]static extern void usb_init();
    [DllImport(Dll)]static extern int usb_find_busses();
    [DllImport(Dll)]static extern int usb_find_devices();
    [DllImport(Dll)]static extern IntPtr usb_get_busses();
    [DllImport(Dll)]static extern IntPtr usb_open(IntPtr device);
    [DllImport(Dll)]static extern int usb_close(IntPtr handle);
    [DllImport(Dll)]static extern int usb_control_msg(IntPtr handle,int type,int request,int value,int index,[Out]byte[] data,int size,int timeout);
    static int Main(string[] args){
        if(args.Length>0&&(args[0]=="cycle-port"||args[0]=="check-port"))return UsbPort.Run(args);
        if(args.Length!=1 || (args[0]!="get" && args[0]!="network"))return 2;
        usb_init();usb_find_busses();usb_find_devices();
        var found=new List<IntPtr>();
        for(IntPtr b=usb_get_busses();b!=IntPtr.Zero;){
            var bus=(Node)Marshal.PtrToStructure(b,typeof(Node));
            for(IntPtr p=bus.first;p!=IntPtr.Zero;){
                var dev=(Node)Marshal.PtrToStructure(p,typeof(Node));
                var desc=(Descriptor)Marshal.PtrToStructure(IntPtr.Add(p,Marshal.SizeOf(typeof(Node))),typeof(Descriptor));
                if(desc.vendor==0x05ac && desc.product==0x12ab)found.Add(p);
                p=dev.next;
            } b=bus.next;
        }
        if(found.Count!=1){Console.Error.WriteLine(found.Count==0?"The USB backend exposes no supported iPad. Check its Windows driver state.":"The USB backend exposes multiple matching entries. No configuration was selected.");return 2;}
        IntPtr handle=usb_open(found[0]);if(handle==IntPtr.Zero)return 3;
        try{
            byte[] data=new byte[4];if(usb_control_msg(handle,192,0x45,0,0,data,4,2000)!=4)return 4;
            Console.WriteLine("USB mode "+String.Join(".",data));
            if(args[0]=="get")return 0;
            if(data[0]==5 && data[1]==3)return 0;
            if(data[0]!=3 || data[1]!=3)return 5;
            return usb_control_msg(handle,192,0x52,0,3,data,1,2000)==1 && data[0]==0 ? 0 : 6;
        }finally{usb_close(handle);}
    }
}
