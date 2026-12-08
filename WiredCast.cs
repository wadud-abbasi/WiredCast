using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

internal sealed class WiredCast : Form
{
    readonly TabControl views = new TabControl { Dock = DockStyle.Fill };
    readonly Panel usbSurface = new Panel { BackColor=Color.Black, Dock=DockStyle.Fill };
    readonly Panel lanSurface = new Panel { BackColor=Color.Black, Dock=DockStyle.Fill };
    readonly Label status = new Label { AutoSize=true, Padding=new Padding(4,8,4,0) };
    readonly ComboBox devices = new ComboBox { Width=170, DropDownStyle=ComboBoxStyle.DropDownList };
    readonly CheckBox enableUsb = new CheckBox { Text="USB capture", Checked=true, AutoSize=true, Padding=new Padding(2,5,4,0) };
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    volatile bool closing, finished, usbEnabled=true;
    volatile string preferred="";
    int retryUsb,retryLan;
    Thread worker;
    string usbStatus="Starting USB capture", lanStatus="Starting AirPlay";
    bool selecting;
    volatile string modeNotice="";
    readonly TextBox network = new TextBox { Dock=DockStyle.Top,Height=145,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Text="Checking USB internet and laptop LAN…" };
    volatile Settings settings=Settings.Load();
    volatile bool changingMode;
    volatile bool manualSession;
    bool automaticAttempt,observedDirect;
    double missingSince;
    readonly bool allowAutomaticMode;
    static bool Installed(){
        string expected=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WiredCast","0.3.0");
        return String.Equals(AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),expected,StringComparison.OrdinalIgnoreCase);
    }
    readonly Button enableIpad=new Button{Text="Enable iPad…",AutoSize=true,Visible=false};
    int modeRequest;
    void ChangeMode(int mode){
        if(changingMode)return;
        modeNotice=mode==3?"Enabling the iPad in Windows":"Switching USB mode";
        changingMode=true;enableUsb.Checked=false;Interlocked.Exchange(ref modeRequest,mode);wake.Set();
    }

    WiredCast(bool pauseUsb,bool directOnly)
    {
        allowAutomaticMode=Installed()&&!pauseUsb&&!directOnly;
        enableUsb.Checked=!pauseUsb;usbEnabled=!pauseUsb; Text="WiredCast"; Font=new Font("Segoe UI",10); AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(960,650); MinimumSize=new Size(620,390);
        foreach(var item in new[]{Tuple.Create("USB-C",usbSurface),Tuple.Create("AirPlay",lanSurface)}){
            var page=new TabPage(item.Item1);page.Padding=new Padding(0);page.Controls.Add(item.Item2);views.TabPages.Add(page);
        }
        var bar=new FlowLayoutPanel { Dock=DockStyle.Bottom, Height=50, Padding=new Padding(6), WrapContents=false };
        var retry=new Button { Text="Retry",AutoSize=true };
        var driver=new Button { Text="Driver setup",AutoSize=true };
        driver.Click+=delegate {
            try {Process.Start(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"USBMirror.Driver.exe"));}
            catch(Exception e){MessageBox.Show(this,e.Message,"Driver setup");}
        };
        retry.Click+=delegate {if(views.SelectedIndex==0)Interlocked.Exchange(ref retryUsb,1);else Interlocked.Exchange(ref retryLan,1);wake.Set();};
        enableUsb.CheckedChanged+=delegate {usbEnabled=enableUsb.Checked;wake.Set();};
        devices.DisplayMember="Name";
        devices.SelectedIndexChanged+=delegate {
            if(selecting)return;
            var choice=devices.SelectedItem as Choice;preferred=choice==null?"":choice.Id;
            Interlocked.Exchange(ref retryUsb,1);wake.Set();
        };
        views.SelectedIndexChanged+=delegate {
            bool usb=views.SelectedIndex==0; devices.Visible=usb;enableUsb.Visible=usb;driver.Visible=usb;
            status.Text=usb?usbStatus:lanStatus;
        };
        var advanced=new Button {Text="Advanced…",AutoSize=true};
        advanced.Click+=delegate{var updated=Settings.Edit(this,settings);if(updated!=null){settings=updated;Interlocked.Exchange(ref retryUsb,1);Interlocked.Exchange(ref retryLan,1);wake.Set();}};
        var modeButton=new Button {Text="USB mode ▾",AutoSize=true};
        var menu=new ContextMenuStrip();
        enableIpad.Click+=delegate{ChangeMode(3);};
        menu.Items.Add("Share PC internet over USB",null,delegate{manualSession=false;ChangeMode(1);});
        menu.Items.Add("Test WinNAT sharing over USB…",null,delegate{manualSession=true;ChangeMode(4);});
        menu.Items.Add("Return to direct USB capture",null,delegate{manualSession=true;ChangeMode(2);});
        modeButton.Click+=delegate{menu.Show(modeButton,0,modeButton.Height);};
        MinimumSize=new Size(850,420);
        bar.Controls.Add(modeButton);bar.Controls.Add(advanced);bar.Controls.Add(enableIpad);bar.Controls.Add(enableUsb);bar.Controls.Add(devices);bar.Controls.Add(retry);bar.Controls.Add(driver);
        Controls.Add(views);Controls.Add(network);Controls.Add(bar);
        var line=new Panel {Dock=DockStyle.Bottom, Height=34, Padding=new Padding(7,0,0,0)};
        line.Controls.Add(status);Controls.Add(line);
        Shown+=delegate {
            // Create both HWNDs on the UI thread before starting native capture.
            IntPtr usb=usbSurface.Handle,lan=lanSurface.Handle;
            worker=new Thread(delegate(){Run(usb,lan);}) {Name="WiredCast receivers",IsBackground=true};worker.Start();
        };
        FormClosing+=delegate(object sender,FormClosingEventArgs e){
            if(finished || worker==null)return;
            e.Cancel=true;closing=true;Enabled=false;status.Text="Closing receivers…";wake.Set();
        };
    }
    sealed class Choice { public string Id {get;set;} public string Name {get;set;} }
    void UpdateUi(string usb,string lan,Choice[] choices,int page,string header)
    {
        if(closing)return;
        BeginInvoke((Action)delegate {
            if(closing)return;
            usbStatus=usb;lanStatus=lan;
            if(page>=0)views.SelectedIndex=page;
            if(header!=null && network.Text!=header)network.Text=header;
            status.Text=views.SelectedIndex==0?usb:lan;
            if(!devices.Items.Cast<Choice>().Select(c=>c.Id).SequenceEqual(choices.Select(c=>c.Id))){
                selecting=true;
                devices.Items.Clear();devices.Items.AddRange(choices);
                devices.SelectedItem=choices.FirstOrDefault(c=>c.Id==preferred) ?? (choices.Length==1?choices[0]:null);
                selecting=false;
            }
        });
    }
    static string HostPath {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"AirPlay\iPhoneMirror.UxPlayHost.exe");}}
    static bool EngineRunning(){
        string target=Path.Combine(Path.GetDirectoryName(HostPath),"uxplay.exe");
        foreach(var p in Process.GetProcessesByName("uxplay"))using(p){
            try{if(String.Equals(p.MainModule.FileName,target,StringComparison.OrdinalIgnoreCase))return true;}
            catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
        }
        return false;
    }
    string StartAirPlay(){
        settings.ApplyToHost();
        var dimensions=settings.Size.Split('x');
        int rc=NativeCapture.im_wireless_receiver_start_ex(settings.Options.Name,HostPath,uint.Parse(dimensions[0]),uint.Parse(dimensions[1]),(uint)settings.Fps);
        return rc==0?null:"AirPlay receiver could not start ("+rc+"). Select Retry.";
    }
    void Run(IntPtr usbView,IntPtr lanView)
    {
        bool initialized=false;
        var discovery=new Discovery();
        try {
            string data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WiredCast","Logs");
            Directory.CreateDirectory(data);
            Environment.SetEnvironmentVariable("IPHONE_MIRROR_LOG_FILE",Path.Combine(data,"capture.log"));
            if(NativeCapture.im_api_version()!=18 || NativeCapture.im_initialize()!=0)throw new InvalidOperationException("Capture runtime initialization failed.");
            initialized=true;
            using(var usb=new Receiver(false,usbView))
            using(var lan=new Receiver(true,lanView)){
                string lanError=StartAirPlay();
                bool wasLan=false,wasUsb=false,previousLink=false;
                var hostRetry=new RetryWindow();
                double launched=RetryWindow.Now,healthySince=0,lastVerbose=0;
                string previousSignature=null,lastEvent="";
                bool child=true;
                NetworkStatus net=null;DateTime nextCheck=DateTime.MinValue;
                while(!closing){
                    if(Interlocked.Exchange(ref retryUsb,0)!=0)usb.Reset();
                    if(Interlocked.Exchange(ref retryLan,0)!=0){
                        lan.Reset();NativeCapture.im_wireless_receiver_stop();lanError=StartAirPlay();launched=RetryWindow.Now;hostRetry.Reset();discovery.Dispose();discovery=new Discovery();healthySince=0;
                    }
                    int mode=Interlocked.Exchange(ref modeRequest,0);
                    if(mode!=0){
                        bool sharing=mode==1||mode==4;
                        if(sharing)automaticAttempt=true;
                        bool streaming=usb.Active||observedDirect;
                        usb.Reset();
                        try {
                            string script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"InternetMode.ps1");
                            string action=sharing?"Network"+(mode==4?" -Routing WinNAT":"")+settings.Options.UpstreamArgument()+(streaming?" -WasStreaming":"")+" -OwnerPid "+Process.GetCurrentProcess().Id:mode==3?"Enable":"Capture";
                            var start=new ProcessStartInfo("powershell.exe","-NoProfile -File \""+script+"\" -Mode "+action){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
                            var task=Process.Start(start);
                            ThreadPool.QueueUserWorkItem(delegate{using(task){task.WaitForExit();bool ok=task.ExitCode==0;modeNotice=ok?"USB mode applied":"USB mode failed. See mode.log in WiredCast Logs.";changingMode=false;
                                if(!closing && (!sharing || !ok))BeginInvoke((Action)delegate{enableUsb.Checked=true;Interlocked.Exchange(ref retryUsb,1);});
                                wake.Set();}});
                        } catch(Exception e){changingMode=false;modeNotice=e.Message;BeginInvoke((Action)delegate{enableUsb.Checked=true;});}
                    }
                    if(usb.Active)observedDirect=true;
                    var now=RetryWindow.Now;
                    var options=settings.Options;
                    if(DateTime.UtcNow>=nextCheck){
                        net=NetworkStatus.Read();nextCheck=DateTime.UtcNow.AddSeconds(5);
                        bool disabled=net.IpadDisabled;
                        BeginInvoke((Action)delegate{enableIpad.Visible=disabled;enableIpad.Enabled=!changingMode;});
                        if(previousSignature!=null && previousSignature!=net.Signature){
                            hostRetry.Reset();if(!usb.Active)usb.Reset();if(!lan.Active && options.Reconnect)Interlocked.Exchange(ref retryLan,1);
                        }
                        previousSignature=net.Signature;child=EngineRunning();
                        if(net.Known && !net.Attached && !net.UsbLink && !changingMode){
                            if(missingSince==0)missingSince=now;
                            if(now-missingSince>=15){automaticAttempt=false;observedDirect=false;manualSession=false;}
                        }else missingSince=0;
                        if(net.Known && allowAutomaticMode && !manualSession && !automaticAttempt && !changingMode &&
                           options.Cable==CableBehavior.ShareInternetAndMirror && net.HasUplink &&
                           (net.Attached || net.UsbLink) && !net.IpadDisabled && !net.SharingConfigured){
                            automaticAttempt=true;
                            BeginInvoke((Action)delegate{if(!closing&&!manualSession)ChangeMode(1);});
                        }
                    }
                    if(child)discovery.Poll(options.Name,net.DiscoveryIndex,now,options.Reconnect);
                    usb.Fps=lan.Fps=(uint)settings.Fps;usb.Decoder=(uint)settings.UsbDecoder;
                    usb.Projection=(uint)options.UsbMode;usb.Color=lan.Color=(uint)options.Color;
                    usb.Automatic=lan.Automatic=options.Reconnect;usb.Volume=lan.Volume=settings.Volume;
                    int running=0,ready=0;
                    if(lanError==null)NativeCapture.im_wireless_receiver_get_status(out running,out ready);
                    if(ready!=0 && child)lan.Poll(true,"");else lan.Reset();
                    usb.Poll(usbEnabled&&!net.UsbLink&&!changingMode&&!(options.Follow&&lan.Active),preferred);
                    bool missing=lanError!=null||running==0||!child||(!lan.Active&&discovery.Missing&&now-launched>=35);
                    if(missing){
                        healthySince=0;
                        if(options.Reconnect && now-launched>10 && hostRetry.Due(now,true) && hostRetry.Attempts<3){
                            hostRetry.Started(now);lan.Reset();NativeCapture.im_wireless_receiver_stop();lanError=StartAirPlay();
                            launched=now;discovery.Dispose();discovery=new Discovery();ConnectionLog.Write("AirPlay receiver restart "+hostRetry.Attempts+" of 3");
                        }
                    }else if(healthySince==0)healthySince=now;else if(now-healthySince>=90)hostRetry.Reset();
                    string info=lanError ?? (ready!=0 ? lan.Message : running!=0 ? "Starting AirPlay…" : "AirPlay stopped. Select Retry.");
                    string usbText=usb.Message;
                    if(net.UsbLink)usbText="USB is carrying Ethernet. Choose "+options.Name+" in iPad Screen Mirroring.";
                    if(net.IpadDisabled&&usb.Choices.Length==0)usbText="Windows reports Code 22. Select Enable iPad… and approve the Windows prompt.";
                    string protocol=lan.Active?"AirPlay":usb.Active?"Direct USB":"No active video";
                    string device=lan.Active?lan.DeviceLabel:usb.DeviceLabel;
                    string health=protocol+" · "+discovery.Status+" · "+(child?"receiver running":"receiver absent");
                    if(lastEvent!=health){
                        if(options.Logging!=LogDetail.ErrorsOnly || !child || discovery.Missing)ConnectionLog.Write(health);
                        lastEvent=health;
                    }
                    if(options.Logging==LogDetail.Verbose && now-lastVerbose>15){ConnectionLog.Write("Preview "+protocol+", USB retries "+usb.Retries+", host retries "+hostRetry.Attempts);lastVerbose=now;}
                    string header=net.Text+Environment.NewLine+"Device: "+device+" · "+health+
                        Environment.NewLine+"Video: "+(lan.Active?lan.Message:usb.Active?usb.Message:"Waiting for frames")+" · Bitrate and dropped frames: Unknown"+
                        Environment.NewLine+"Recovery attempts: USB "+usb.Retries+", AirPlay host "+hostRetry.Attempts+", AirPlay stream "+lan.Retries+"   "+modeNotice;
                    int page=-1;
                    if(options.Follow){
                        if((lan.Active&&!wasLan)||(net.UsbLink&&!previousLink))page=1;
                        else if(usb.Active&&!wasUsb)page=0;
                    }
                    UpdateUi(usbText,info,usb.Choices.Select(d=>new Choice{Id=d.id,Name=String.IsNullOrWhiteSpace(d.name)?"Apple USB device":d.name}).ToArray(),page,header);
                    wasLan=lan.Active;wasUsb=usb.Active;previousLink=net.UsbLink;wake.WaitOne(900);
                }
            }
        } catch(Exception ex){if(!closing)UpdateUi(ex.Message,ex.Message,new Choice[0],-1,null);}
        finally {
            discovery.Dispose();
            if(initialized){NativeCapture.im_wireless_receiver_stop();NativeCapture.im_shutdown();}
            finished=true;
            if(closing)BeginInvoke((Action)Close);
        }
    }
    [STAThread] static void Main(string[] args){
        bool first;
        using(var guard=new Mutex(true,@"Local\WiredCast.Launcher",out first)){
            if(!first)return;
            ReceiverJob.Attach();
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new WiredCast(args.Contains("--no-usb"),args.Contains("--direct")));
        }
    }
}
