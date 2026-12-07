using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class Settings {
    const string Path=@"Software\WiredCast";
    internal static readonly string[] Sizes={"1280x720","1920x1080","2560x1440","3840x2160"};
    internal string Size="1920x1080", Extra="";
    internal int Fps=60;
    internal bool Vsync;
    internal static Settings Load(){
        var s=new Settings();using(var key=Registry.CurrentUser.OpenSubKey(Path)){
            if(key==null)return s;
            string res=key.GetValue("AirPlaySize") as string;
            if(Array.IndexOf(Sizes,res)>=0)s.Size=res;
            int fps; if(int.TryParse(Convert.ToString(key.GetValue("FPS")),out fps)&&fps>=1&&fps<=60)s.Fps=fps;
            s.Vsync=Convert.ToString(key.GetValue("VSync"))=="1";
            string flags=key.GetValue("Extra") as string ?? "";if(Valid(flags))s.Extra=flags;
        }return s;
    }
    static bool Valid(string flags){
        string[] tokens=flags.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
        for(int i=0;i<tokens.Length;i++){
            switch(tokens[i]){
                case "-o":case "-nofreeze":case "-nohold":case "-bt709":case "-avdec":break;
                case "-al": double t;if(++i==tokens.Length||!double.TryParse(tokens[i],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out t)||t<0||t>5)return false;break;
                default:return false;
            }
        }return true;
    }
    internal void ApplyToHost(){
        Environment.SetEnvironmentVariable("WIREDCAST_AIRPLAY_SIZE",Size);
        Environment.SetEnvironmentVariable("WIREDCAST_FPS",Fps.ToString(CultureInfo.InvariantCulture));
        Environment.SetEnvironmentVariable("WIREDCAST_VSYNC",Vsync?"0":"no");
        Environment.SetEnvironmentVariable("WIREDCAST_EXTRA",Extra);
    }
    internal static Settings Edit(IWin32Window owner, Settings old){
        using(var form=new Form {Text="Advanced settings",ClientSize=new Size(480,282),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,StartPosition=FormStartPosition.CenterParent}){
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=6,Padding=new Padding(12)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,164));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));form.Controls.Add(layout);
            var size=new ComboBox{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};size.Items.AddRange(Sizes);size.SelectedItem=old.Size;
            var fps=new NumericUpDown{Minimum=1,Maximum=60,Value=old.Fps};
            var sync=new CheckBox{Text="Synchronize AirPlay video to audio",Checked=old.Vsync,AutoSize=true};
            var extra=new TextBox{Text=old.Extra,Dock=DockStyle.Fill};
            var note=new Label{Text="Supported flags: -o, -bt709, -avdec, -nofreeze, -nohold, -al 0–5. Applying settings restarts the receivers.",AutoSize=true};
            layout.Controls.Add(new Label{Text="AirPlay resolution",AutoSize=true},0,0);layout.Controls.Add(size,1,0);
            layout.Controls.Add(new Label{Text="Frame rate (fps)",AutoSize=true},0,1);layout.Controls.Add(fps,1,1);
            layout.Controls.Add(new Label{Text="VSync",AutoSize=true},0,2);layout.Controls.Add(sync,1,2);
            layout.Controls.Add(new Label{Text="Extra AirPlay arguments",AutoSize=true},0,3);layout.Controls.Add(extra,1,3);
            layout.Controls.Add(note,0,4);layout.SetColumnSpan(note,2);
            var actions=new FlowLayoutPanel{AutoSize=true};var apply=new Button{Text="Apply"};var cancel=new Button{Text="Cancel",DialogResult=DialogResult.Cancel};
            actions.Controls.Add(apply);actions.Controls.Add(cancel);layout.Controls.Add(actions,1,5);form.CancelButton=cancel;
            apply.Click+=delegate{if(!Valid(extra.Text)){MessageBox.Show(form,"Check the supported flags and audio latency range.");return;}form.DialogResult=DialogResult.OK;};
            if(form.ShowDialog(owner)!=DialogResult.OK)return null;
            var result=new Settings{Size=(string)size.SelectedItem,Fps=(int)fps.Value,Vsync=sync.Checked,Extra=extra.Text.Trim()};
            using(var k=Registry.CurrentUser.CreateSubKey(Path)){k.SetValue("AirPlaySize",result.Size);k.SetValue("FPS",result.Fps);k.SetValue("VSync",result.Vsync?1:0);k.SetValue("Extra",result.Extra);}
            return result;
        }
    }
}
