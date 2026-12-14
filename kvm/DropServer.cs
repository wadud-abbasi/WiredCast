using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// A single local receiver can submit one copy at a time to the live session.
internal sealed class DropServer : IDisposable
{
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out int pid);
    readonly Func<string[], Task<string>> send;
    readonly object gate = new object();
    bool stopping;
    NamedPipeServerStream current;
    internal DropServer(Func<string[], Task<string>> handler)
    {
        send = handler;
        new Thread(Run) { IsBackground = true, Name = "KVM file drops" }.Start();
    }
    static void Handle(NamedPipeServerStream pipe, Func<string[], Task<string>> send)
    {
        int pid;
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out pid))
            return;
        using (var app = Process.GetProcessById(pid))
        {
            var expected = Path.GetFullPath(Path.Combine(Program.Here, @"..\WiredCast.exe"));
            if (!String.Equals(app.MainModule.FileName, expected, StringComparison.OrdinalIgnoreCase))
                return;
        }
        var reader = new BinaryReader(pipe);
        int size = reader.ReadInt32();
        if (size < 2 || size > 45000)
            return;
        var buf = reader.ReadBytes(size);
        if (buf.Length != size)
            return;
        var paths = new JavaScriptSerializer().Deserialize<string[]>(Encoding.UTF8.GetString(buf));
        if (!FileShelf.Accept(paths))
            return;
        var task = send(paths);
        var writer = new BinaryWriter(pipe);
        writer.Write(task.Wait(100000) ? task.Result : "Check transfer in KVM");
        writer.Flush();
    }
    void Run()
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,
                                                  PipeAccessRights.FullControl,
                                                  System.Security.AccessControl.AccessControlType.Allow));
        while (true)
        {
            try
            {
                using (var pipe = new NamedPipeServerStream(FileShelf.PipeName, PipeDirection.InOut, 1,
                                                            PipeTransmissionMode.Byte, PipeOptions.Asynchronous,
                                                            4096, 4096, security))
                {
                    lock (gate)
                    {
                        if (stopping)
                            return;
                        current = pipe;
                    }
                    pipe.WaitForConnection();
                    Handle(pipe, send);
                }
            }
            catch (Exception)
            {
                lock (gate)
                {
                    if (stopping)
                        return;
                }
                Thread.Sleep(250);
            }
        }
    }
    public void Dispose()
    {
        lock (gate)
        {
            stopping = true;
            if (current != null)
                current.Dispose();
        }
    }
}

internal sealed class DropJob
{
    internal readonly string Packet;
    internal readonly TaskCompletionSource<string> Completion = new TaskCompletionSource<string>();
    internal bool Submitted;
    internal DropJob(string[] paths, string bundle, bool paste, bool pasteDocuments)
    {
        var json = new JavaScriptSerializer().Serialize(new { paths, bundle, paste, pasteDocuments });
        Packet = "DROP " + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }
}
