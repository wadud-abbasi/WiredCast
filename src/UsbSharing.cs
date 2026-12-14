using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;

#if USB_SERVICE
[assembly: System.Reflection.AssemblyProduct("WiredCast USB sharing")]
#endif

// SCM authorizes service starts. The request has no command, path or script field.
internal static class UsbSharing
{
    internal const string Name = "WiredCastUsbSharing";
    internal const string Key = @"SYSTEM\CurrentControlSet\Services\WiredCastUsbSharing\Parameters";
    internal static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WiredCast", "1.0.1");

    internal static string AllowedUser()
    {
        using (var key = Registry.LocalMachine.OpenSubKey(Key))
            return key == null ? null : key.GetValue("AllowedSid") as string;
    }
    internal static bool Enabled()
    {
        using (var identity = WindowsIdentity.GetCurrent())
            return identity.User.Value == AllowedUser();
    }
    internal static string NetworkArguments(string[] args, out int pid)
    {
        Guid id, upstream;
        if (args == null || args.Length != 4 || !Guid.TryParseExact(args[0], "N", out id) ||
            !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out pid) || pid < 1 ||
            !Guid.TryParseExact(args[2], "D", out upstream) || (args[3] != "0" && args[3] != "1"))
            throw new ArgumentException("Invalid USB sharing request.");
        return "Network -Routing Auto -OwnerPid " + pid.ToString(CultureInfo.InvariantCulture) +
               (upstream == Guid.Empty ? "" : " -UpstreamId " + upstream.ToString("D")) +
               (args[3] == "1" ? " -WasStreaming" : "");
    }

    internal static bool Connect(Guid upstream, bool streaming)
    {
        string request = Guid.NewGuid().ToString("N");
        using (var service = new ServiceController(Name))
        using (var receiver = Process.GetCurrentProcess())
        {
            service.Start(new[] { request, receiver.Id.ToString(CultureInfo.InvariantCulture),
                                  upstream.ToString("D"), streaming ? "1" : "0" });
            service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromMinutes(5));
            using (var key = Registry.LocalMachine.OpenSubKey(Key))
                return key != null && (string)key.GetValue("Completed") == request;
        }
    }
}

#if USB_SERVICE
internal sealed class UsbSharingService : ServiceBase
{
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    static bool IsReceiver(Process receiver)
    {
        IntPtr token;
        if (receiver.SessionId == 0 ||
            !String.Equals(receiver.MainModule.FileName, Path.Combine(UsbSharing.Folder, "WiredCast.exe"),
                           StringComparison.OrdinalIgnoreCase) ||
            !OpenProcessToken(receiver.Handle, 8, out token))
            return false;
        try
        {
            using (var identity = new WindowsIdentity(token))
                return identity.User.Value == UsbSharing.AllowedUser();
        }
        finally { CloseHandle(token); }
    }

    protected override void OnStart(string[] args)
    {
        int pid;
        string mode = UsbSharing.NetworkArguments(args, out pid);
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                using (var owner = Process.GetProcessById(pid))
                {
                    if (!IsReceiver(owner) || owner.HasExited)
                        return;
                    string script = Path.Combine(UsbSharing.Folder, "InternetMode.ps1");
                    var start = new ProcessStartInfo(
                        Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                        "-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \"" + script + "\" -Mode " + mode) {
                        UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = UsbSharing.Folder
                    };
                    using (var helper = Process.Start(start))
                    {
                        helper.WaitForExit();
                        if (helper.ExitCode != 0)
                            EventLog.WriteEntry("Automatic USB setup exited with code " + helper.ExitCode +
                                ". Check the WiredCast network log and Windows PowerShell event log.", EventLogEntryType.Error);
                        else if (!owner.HasExited)
                            using (var key = Registry.LocalMachine.OpenSubKey(UsbSharing.Key, true))
                                key.SetValue("Completed", args[0]);
                    }
                }
            }
            catch (Exception e)
            {
                EventLog.WriteEntry("USB sharing failed. " + e.Message, EventLogEntryType.Error);
            }
            finally { Stop(); }
        });
    }
    static void Main()
    {
        ServiceBase.Run(new UsbSharingService { ServiceName = UsbSharing.Name, CanStop = false });
    }
}
#endif
