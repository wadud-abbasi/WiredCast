using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

internal static class NativeCapture
{
    const string Dll = "iPhoneMirror.Core.dll";
    // The pinned x64 C ABI uses UTF-16 inline arrays and default 8-byte packing.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct Device
    {
        public uint size, version, deviceId, port;
        public int state, usb, paired, accessible;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string product;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string os;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string transport;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=192)] public string status;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Options
    {
        public uint size, version, width, height, fps;
        public int audio;
        public float volume;
        public uint hpdWidth, hpdHeight, mode, decoder, color;
    }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    internal struct Status
    {
        public uint size, version;
        public int state;
        public uint width, height;
        public double fps, latency;
        public ulong frames, packets;
        public uint rate, channels;
        public int failure, stage, error;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=192)] public string message;
    }
    [DllImport(Dll)] internal static extern uint im_api_version();
    [DllImport(Dll)] internal static extern int im_initialize();
    [DllImport(Dll)] internal static extern void im_shutdown();
    [DllImport(Dll)] internal static extern int im_refresh_devices_ex(IntPtr devices, ref uint count, int metadata);
    [DllImport(Dll)] internal static extern int im_refresh_wireless_devices(IntPtr devices, ref uint count);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int im_wireless_receiver_start_ex(string name,string path,uint width,uint height,uint fps);
    [DllImport(Dll)] internal static extern void im_wireless_receiver_stop();
    [DllImport(Dll)] internal static extern int im_wireless_receiver_get_status(out int running,out int ready);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int im_session_create(string id,ref Options options,out ulong session);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int im_wireless_session_create(string id,ref Options options,out ulong session);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int im_is_libusb0_device_available(string id,out int ready);
    [DllImport(Dll)] internal static extern int im_session_attach_preview(ulong session,IntPtr hwnd);
    [DllImport(Dll)] internal static extern int im_session_get_status(ulong session,ref Status status);
    [DllImport(Dll)] internal static extern int im_session_stop(ulong session);
    [DllImport(Dll)] internal static extern void im_session_destroy(ulong session);

    internal static Device[] Devices(bool lan)
    {
        int stride = Marshal.SizeOf(typeof(Device));
        uint capacity = 8;
        for (int attempt=0; attempt<2; attempt++) {
            IntPtr buffer = Marshal.AllocHGlobal(checked((int)capacity * stride));
            try {
                uint count = capacity;
                int code = lan ? im_refresh_wireless_devices(buffer,ref count) : im_refresh_devices_ex(buffer,ref count,0);
                if (code == -3 && count > capacity && count <= 128) { capacity=count; continue; }
                if (code != 0 || count > capacity) return null;
                var result = new Device[count];
                for(int i=0;i<count;i++) result[i]=(Device)Marshal.PtrToStructure(IntPtr.Add(buffer,i*stride),typeof(Device));
                return result;
            } finally { Marshal.FreeHGlobal(buffer); }
        }
        return null;
    }
}

// All calls for one session, including ownership of the capture mutex, stay on the receiver thread.
internal sealed class Receiver : IDisposable
{
    readonly bool lan;
    readonly IntPtr surface;
    ulong session;
    Mutex lease;
    string attempted;
    public string Message { get; private set; }
    public bool Active { get; private set; }
    public uint Fps=60;
    public uint Decoder;
    public int Volume=100;
    public Receiver(bool lan, IntPtr surface) { this.lan=lan; this.surface=surface; }
    public void Reset() { Stop(); attempted=null; }
    void Stop()
    {
        try { if(session!=0) { try {NativeCapture.im_session_stop(session);} finally {NativeCapture.im_session_destroy(session);session=0;} } }
        finally {Active=false; if(lease!=null){lease.ReleaseMutex();lease.Dispose();lease=null;} }
    }
    public void Poll(bool enabled, string preferred)
    {
        if(!enabled){
            if(session!=0 || attempted!=null)Reset();
            if(Choices.Length!=0)Choices=new NativeCapture.Device[0];
            Message="USB capture paused"; return;
        }
        if(session!=0){
            var state=new NativeCapture.Status {size=(uint)Marshal.SizeOf(typeof(NativeCapture.Status))};
            if(NativeCapture.im_session_get_status(session,ref state)!=0){Stop();Message="Cannot read capture state. Select Retry.";return;}
            Active=state.state==4;
            if(state.state>=6){Stop(); Message=String.IsNullOrWhiteSpace(state.message)?"Session ended. Select Retry.":state.message;return;}
            Message=Active ? String.Format("{0} × {1}   ·   {2:N0} frames",state.width,state.height,state.frames) : "Connecting to the device…";
            return;
        }
        var devices=NativeCapture.Devices(lan);
        if(devices==null) return;
        var available=Array.FindAll(devices,d=>!String.IsNullOrEmpty(d.id) && (lan || d.usb!=0));
        Choices=available;
        if(available.Length==0){attempted=null;Message=lan?"Choose WiredCast in Screen Mirroring":"Connect and unlock your iPad";return;}
        var selected=Array.Find(available,d=>d.id==preferred);
        if(selected.id==null){
            if(available.Length!=1){Message="Choose a device";return;}
            selected=available[0];
        }
        if(selected.id==attempted) return;
        attempted=selected.id;
        if(!lan){
            var mutex=new Mutex(false,@"Global\USBMirror.UsbExclusive");
            bool owned;
            try {owned=mutex.WaitOne(0);} catch(AbandonedMutexException){owned=true;}
            if(!owned){mutex.Dispose();Message="USB device is in use. Close the other capture, then select Retry.";return;}
            lease=mutex;
            int ready;
            if(NativeCapture.im_is_libusb0_device_available(selected.id,out ready)!=0 || ready==0) {
                Stop();Message="USB capture filter unavailable. Open Driver setup, then reconnect.";return;
            }
        }
        var opts=new NativeCapture.Options {size=(uint)Marshal.SizeOf(typeof(NativeCapture.Options)),version=18,fps=Fps,audio=Volume>0?1:0,volume=Volume/100f,decoder=lan?0:Decoder};
        int rc=lan ? NativeCapture.im_wireless_session_create(selected.id,ref opts,out session) : NativeCapture.im_session_create(selected.id,ref opts,out session);
        if(rc==0 && session!=0) rc=NativeCapture.im_session_attach_preview(session,surface);
        if(rc!=0 || session==0){Stop();Message="Could not open preview ("+rc+"). Select Retry.";return;}
        Message="Starting preview…";
    }
    public NativeCapture.Device[] Choices=new NativeCapture.Device[0];
    public void Dispose(){Stop();}
}
