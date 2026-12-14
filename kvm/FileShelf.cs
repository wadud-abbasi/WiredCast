using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Diagnostics;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// Compiled into the receiver and the companion. Windows owns both drag loops.
internal sealed class FileShelf : Button
{
    internal static string Origin
    {
        get {
            return "WiredCast.KVM.Files" + ScreenSession.Suffix;
        }
    }
    internal static string Cache =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     @"WiredCast\kvm\Clipboard") +
        Path.DirectorySeparatorChar;
    internal static string PipeName
    {
        get {
            return "WiredCast.Drop." + Process.GetCurrentProcess().SessionId + "." +
                   WindowsIdentity.GetCurrent().User.Value + ScreenSession.Suffix;
        }
    }
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out int pid);
    [DllImport("user32.dll")]
    static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")]
    static extern bool IsClipboardFormatAvailable(uint fmt);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterClipboardFormat(string name);
    readonly uint marker = RegisterClipboardFormat(Origin);
    readonly Timer poll = new Timer { Interval = 330 };
    readonly ToolTip tip = new ToolTip();
    readonly Func<string[], Task<string>> send;
    string[] files = new string[0];
    string message = "";
    DateTime until;
    uint sequence;
    bool sending, dragging, hover;
    internal bool HasNotice
    {
        get {
            return sending || dragging || hover || message != "";
        }
    }
    Rectangle threshold;
    public FileShelf(Func<string[], Task<string>> handler = null, bool watchClipboard = true)
    {
        send = handler ?? SendToController;
        AutoSize = false;
        Width = 166;
        Height = 31;
        UseMnemonic = false;
        AutoEllipsis = true;
        AccessibleName = "Transfer files with device";
        Bind(this, null);
        poll.Tick += delegate
        {
            RefreshFiles();
        };
        if (watchClipboard)
            poll.Start();
        ShowState();
        Click += async delegate
        {
            if (sending || dragging)
                return;
            using (var picker = new OpenFileDialog { Title = "Send files to device", Multiselect = true,
                                                     CheckFileExists = true, RestoreDirectory = true })
            {
                if (picker.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
                    await Transfer(picker.FileNames);
            }
        };
        MouseDown += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || files.Length == 0 || sending)
                return;
            var size = SystemInformation.DragSize;
            threshold = new Rectangle(e.X - size.Width / 2, e.Y - size.Height / 2, size.Width, size.Height);
        };
        MouseUp += delegate
        {
            threshold = Rectangle.Empty;
        };
        MouseMove += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || threshold.IsEmpty || threshold.Contains(e.Location) ||
                files.Length == 0)
                return;
            threshold = Rectangle.Empty;
            if (!files.All(File.Exists))
            {
                files = new string[0];
                Notice("Copy again on device");
                return;
            }
            dragging = true;
            try
            {
                var data = new DataObject(DataFormats.FileDrop, files);
                data.SetData(Origin, false, "1");
                DoDragDrop(data, DragDropEffects.Copy);
            }
            finally
            {
                dragging = false;
                hover = false;
                ShowState();
            }
        };
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            poll.Dispose();
            tip.Dispose();
        }
        base.Dispose(disposing);
    }
    void RefreshFiles()
    {
        if (dragging || sending)
            return;
        uint current = GetClipboardSequenceNumber();
        if (current != sequence)
        {
            if (IsClipboardFormatAvailable(marker))
            {
                try
                {
                    files = new string[0];
                    var list = Clipboard.GetFileDropList().Cast<string>().ToArray();
                    if (list.Length > 0 && list.Length <= 32 && list.All(IsIncoming))
                    {
                        files = list;
                        message = "";
                    }
                }
                catch (ExternalException)
                {
                    return;
                }
                catch (ArgumentException)
                {
                    return;
                }
            }
            else
                files = new string[0];
            sequence = current;
            ShowState();
        }
        if (message != "" && DateTime.UtcNow > until)
        {
            message = "";
            ShowState();
        }
    }
    void ShowState()
    {
        Text = sending             ? "Sending to device…"
               : hover             ? "Release to send"
               : message != ""     ? message
               : files.Length == 0 ? "Send files…"
               : files.Length == 1 ? "Drag file from device"
                                   : "Drag " + files.Length + " files from device";
        tip.SetToolTip(
            this,
            message != "" ? message
            : files.Length == 0
                ? "Click to choose files or drop them here or on the live picture. Enable Universal Clipboard in KVM. Copy " +
                  "in Files or Photos to drag back."
                : "Drag to Explorer to save. Click to send other files to the device. Files in this copy — " +
                      String.Join(", ", files.Select(Path.GetFileName)));
        BackColor = hover ? Color.LightSkyBlue : files.Length > 0 ? Color.LightCyan : SystemColors.Control;
    }
    void Notice(string text)
    {
        message = text;
        until = DateTime.UtcNow.AddSeconds(8);
        ShowState();
    }
    internal static bool IsIncoming(string path)
    {
        return Path.GetFullPath(path).StartsWith(Cache, StringComparison.OrdinalIgnoreCase);
    }
    internal static bool Accept(string[] paths)
    {
        if (paths == null || paths.Length < 1 || paths.Length > 32)
            return false;
        long total = 0;
        try
        {
            foreach (string p in paths)
            {
                if (String.IsNullOrEmpty(p) || p.Length < 4 || !Char.IsLetter(p[0]) || p[1] != ':' ||
                    p[2] != '\\' || p.IndexOf(':', 2) >= 0 || IsIncoming(p))
                    return false;
                var f = new FileInfo(p);
                if (!f.Exists || (f.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    f.Length > 33554432 - total)
                    return false;
                total += f.Length;
            }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
    internal void Bind(Control panel, Func<Point, bool> picture)
    {
        panel.AllowDrop = true;
        DragEventHandler over = delegate(object sender, DragEventArgs e)
        {
            bool ok = !dragging && !sending && (e.AllowedEffect & DragDropEffects.Copy) != 0 &&
                      e.Data.GetDataPresent(DataFormats.FileDrop, false) &&
                      !e.Data.GetDataPresent(Origin, false) &&
                      (picture == null || picture(new Point(e.X, e.Y)));
            e.Effect = ok ? DragDropEffects.Copy : DragDropEffects.None;
            if (hover != ok)
            {
                hover = ok;
                ShowState();
            }
        };
        panel.DragEnter += over;
        panel.DragOver += over;
        panel.DragLeave += delegate
        {
            hover = false;
            ShowState();
        };
        panel.DragDrop += async delegate(object sender, DragEventArgs e)
        {
            over(sender, e);
            hover = false;
            if (e.Effect != DragDropEffects.Copy)
            {
                ShowState();
                return;
            }
            try
            {
                var paths = e.Data.GetData(DataFormats.FileDrop, false) as string[];
                if (!Accept(paths))
                {
                    e.Effect = DragDropEffects.None;
                    Notice("Local files only · 32 MiB");
                    return;
                }
                await Transfer(paths);
            }
            catch (Exception)
            {
                if (!IsDisposed)
                    Notice("Could not read files");
            }
        };
    }
    internal async Task Transfer(string[] paths)
    {
        if (sending || dragging)
            return;
        if (!Accept(paths))
        {
            Notice("Local files only · 32 MiB");
            return;
        }
        sending = true;
        ShowState();
        try
        {
            var result = await send(paths);
            if (!IsDisposed)
                Notice(result);
        }
        catch (Exception)
        {
            if (!IsDisposed)
                Notice("Check KVM control");
        }
        finally
        {
            sending = false;
            if (!IsDisposed)
                ShowState();
        }
    }
    static Task<string> SendToController(string[] files)
    {
        return Task.Run(delegate{
            using(var pipe=new NamedPipeClientStream(".",PipeName,PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)){
                pipe.Connect(600);
                int pid;
                if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(),out pid))throw new IOException();
                using(var host=Process.GetProcessById(pid)){
            var expected = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"kvm\KVM.exe");
            if (!String.Equals(host.MainModule.FileName, expected, StringComparison.OrdinalIgnoreCase))
                return "Open the matching KVM";
                }
                var data=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(files));
                if(data.Length>45000)return "Paths too long";
                var writer=new BinaryWriter(pipe);
                writer.Write(data.Length);writer.Write(data);writer.Flush();
                return new BinaryReader(pipe).ReadString();
    }
});
}
}
