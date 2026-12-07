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
    readonly Label network = new Label { Dock=DockStyle.Top,Height=60,Padding=new Padding(12,7,8,0),Text="Checking USB internet and laptop LAN…" };
    volatile Settings settings=Settings.Load();
    volatile bool changingMode;
    int modeRequest;
    void ChangeMode(int mode){
        if(changingMode)return;
        changingMode=true;enableUsb.Checked=false;Interlocked.Exchange(ref modeRequest,mode);wake.Set();
    }

    WiredCast(bool pauseUsb)
    {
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
        menu.Items.Add("Share PC internet over USB",null,delegate{ChangeMode(1);});
        menu.Items.Add("Return to direct USB capture",null,delegate{ChangeMode(2);});
        modeButton.Click+=delegate{menu.Show(modeButton,0,modeButton.Height);};
        MinimumSize=new Size(850,420);
        bar.Controls.Add(modeButton);bar.Controls.Add(advanced);bar.Controls.Add(enableUsb);bar.Controls.Add(devices);bar.Controls.Add(retry);bar.Controls.Add(driver);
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
    void UpdateUi(string usb,string lan,Choice[] choices,bool showLan)
    {
        if(closing)return;
        BeginInvoke((Action)delegate {
            if(closing)return;
            usbStatus=usb;lanStatus=lan;
            if(showLan)views.SelectedIndex=1;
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
    string StartAirPlay(){
        settings.ApplyToHost();
        int rc=NativeCapture.im_wireless_receiver_start_ex("WiredCast",HostPath,1920,1080,60);
        return rc==0?null:"AirPlay receiver could not start ("+rc+"). Select Retry.";
    }
    void Run(IntPtr usbView,IntPtr lanView)
    {
        bool initialized=false;
        try {
            string data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WiredCast","Logs");
            Directory.CreateDirectory(data);
            Environment.SetEnvironmentVariable("IPHONE_MIRROR_LOG_FILE",Path.Combine(data,"capture.log"));
            if(NativeCapture.im_api_version()!=18 || NativeCapture.im_initialize()!=0)throw new InvalidOperationException("Capture runtime initialization failed.");
            initialized=true;
            using(var usb=new Receiver(false,usbView))
            using(var lan=new Receiver(true,lanView)){
                string lanError=StartAirPlay();
                bool wasLan=false,wasNetwork=false;
                NetworkStatus net=null;DateTime nextCheck=DateTime.MinValue;
                while(!closing){
                    if(Interlocked.Exchange(ref retryUsb,0)!=0)usb.Reset();
                    if(Interlocked.Exchange(ref retryLan,0)!=0){
                        lan.Reset();NativeCapture.im_wireless_receiver_stop();lanError=StartAirPlay();
                    }
                    int mode=Interlocked.Exchange(ref modeRequest,0);
                    if(mode!=0){
                        usb.Reset();
                        try {
                            string script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"InternetMode.ps1");
                            var start=new ProcessStartInfo("powershell.exe","-NoProfile -File \""+script+"\" -Mode "+(mode==1?"Network":"Capture")){UseShellExecute=true,Verb="runas"};
                            var task=Process.Start(start);
                            ThreadPool.QueueUserWorkItem(delegate{using(task){task.WaitForExit();bool ok=task.ExitCode==0;changingMode=false;
                                if(!closing && mode==2 && ok)BeginInvoke((Action)delegate{enableUsb.Checked=true;Interlocked.Exchange(ref retryUsb,1);});
                                wake.Set();}});
                        } catch(Exception e){changingMode=false;BeginInvoke((Action)delegate{MessageBox.Show(this,e.Message);});}
                    }
                    if(DateTime.UtcNow>=nextCheck){
                        net=NetworkStatus.Read();nextCheck=DateTime.UtcNow.AddSeconds(5);string summary=net.Text;
                        bool switchPage=net.UsbLink&&!wasNetwork;wasNetwork=net.UsbLink;
                        BeginInvoke((Action)delegate{network.Text=summary;if(switchPage)views.SelectedIndex=1;});
                    }
                    usb.Fps=(uint)settings.Fps;lan.Fps=usb.Fps;
                    usb.Decoder=(uint)settings.UsbDecoder;
                    usb.Volume=lan.Volume=settings.Volume;
                    usb.Poll(usbEnabled&&!net.UsbLink&&!changingMode,preferred);
                    int running=0,ready=0;
                    if(lanError==null)NativeCapture.im_wireless_receiver_get_status(out running,out ready);
                    if(ready!=0)lan.Poll(true,"");
                    string info=lanError ?? (ready!=0 ? lan.Message : running!=0 ? "Starting AirPlay…" : "AirPlay stopped. Select Retry.");
                    string usbText=usb.Message;
                    if(net.UsbLink)usbText="USB is carrying Ethernet. Choose WiredCast in iPad Screen Mirroring.";
                    if(net.IpadDisabled&&usb.Choices.Length==0)usbText="Choose USB mode → Return to direct USB capture to re-enable the iPad.";
                    UpdateUi(usbText,info,usb.Choices.Select(d=>new Choice{Id=d.id,Name=String.IsNullOrWhiteSpace(d.name)?"Apple USB device":d.name}).ToArray(),lan.Active&&!wasLan);
                    wasLan=lan.Active;wake.WaitOne(900);
                }
            }
        } catch(Exception ex){if(!closing)UpdateUi(ex.Message,ex.Message,new Choice[0],false);}
        finally {
            if(initialized){NativeCapture.im_wireless_receiver_stop();NativeCapture.im_shutdown();}
            finished=true;
            if(closing)BeginInvoke((Action)Close);
        }
    }
    [STAThread] static void Main(string[] args){
        bool first;
        using(var guard=new Mutex(true,@"Local\WiredCast.Launcher",out first)){
            if(!first)return;
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new WiredCast(args.Contains("--no-usb")));
        }
    }
}
