using System;
using Microsoft.Win32;

internal static class ReceiverRegression {
    static void Expect(bool ok,string message){
        if(!ok)throw new InvalidOperationException(message);
        Console.WriteLine("PASS "+message);
    }
    static void Main(){
        DhcpRegression.Run();
        var retry=new RetryWindow();
        Expect(retry.Due(0,false),"initial connection without automatic recovery");
        retry.Started(0);
        Expect(!retry.Due(2,true) && retry.Due(3,true) && !retry.Due(3,false),"first retry delay and manual preference");
        retry.Started(3);Expect(!retry.Due(12,true)&&retry.Due(13,true),"second retry delay");
        retry.Started(13);Expect(!retry.Due(42,true)&&retry.Due(43,true),"third retry delay");
        retry.Started(43);Expect(!retry.Due(86400,true),"exhausted retries remain bounded");
        retry.Reset();Expect(retry.Due(86400,true),"explicit retry or new attachment reopens the budget");
        var devices=new[]{
            new NativeCapture.Device{id="A",usb=1},new NativeCapture.Device{id="a",usb=1,accessible=1,name="iPad"},
            new NativeCapture.Device{id="B",usb=1},new NativeCapture.Device{id="LAN",usb=0}};
        var unique=Receiver.Unique(devices,false);
        Expect(unique.Length==2 && unique[0].name=="iPad" && unique[1].id=="B","collapse duplicate IDs and keep distinct USB devices");
        var key=@"Software\WiredCast-Regression-"+Guid.NewGuid().ToString("N");
        try {
            var s=Settings.Load(key);Expect(s.Options.Valid() && s.Options.Reconnect && s.Fps==60,"defaults load without saved state");
            s.Options.Name="Lab-iPad";s.Options.Color=RenderColor.PreferHdr;s.Options.Reconnect=false;
            s.Fps=30;s.UsbDecoder=2;s.Volume=19;s.Vsync=true;s.AirPlayGpu=true;s.Extra="-bt709 -al 0.25";s.Save(key);
            var t=Settings.Load(key);
            Expect(t.Options.Name==s.Options.Name && !t.Options.Reconnect && t.Options.Color==s.Options.Color &&
                   t.Fps==30 && t.Volume==19 && t.UsbDecoder==2 && t.AirPlayGpu && t.Vsync && t.Extra==s.Extra,"advanced settings survive reopening");
            t.Options.Name="-invalid";Expect(!t.Options.Valid(),"invalid receiver name rejected");
            Expect(!Settings.Valid("-al 20") && !Settings.Valid("-n alternate") && Settings.Valid("-al 0.5"),"custom argument validation");
            using(var k=Registry.CurrentUser.OpenSubKey(key,true)){k.SetValue("ConnectionOptions","{");k.SetValue("FPS",0);}
            var fallback=Settings.Load(key);Expect(fallback.Options.Name=="WiredCast" && fallback.Fps==60 && fallback.Volume==19,"damaged settings recover independently");
            new Settings().Save(key);Expect(Settings.Load(key).Volume==100 && Settings.Load(key).Options.Reconnect,"restore defaults persists");
        }finally{Registry.CurrentUser.DeleteSubKey(key,false);}
    }
}
