using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Principal;
using System.Windows.Forms;

[assembly:AssemblyProduct("WiredCast Setup")]
internal static class Setup
{
    [STAThread]
    static int Main(string[] args)
    {
        string staging = null;
        try
        {
            bool verify = args.Length == 1 && args[0] == "--verify";
            bool sharing = args.Length == 1 && args[0] == "--usb-sharing";
            bool standard = args.Length == 1 && args[0] == "--standard";
            if (args.Length != 0 && !verify && !sharing && !standard)
                return 2;
            if (args.Length == 0)
            {
                var choice = MessageBox.Show(
                    "Install the on-demand USB sharing service?\r\n\r\n" +
                    "Yes lets the Windows account approving setup connect automatically without repeated " +
                    "administrator prompts. The service runs only during USB network setup.\r\n\r\n" +
                    "No keeps approval for each connection and removes the service if already installed.",
                    "WiredCast USB sharing", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (choice == DialogResult.Cancel)
                    return 2;
                sharing = choice == DialogResult.Yes;
            }
            if (!verify &&
                !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            {
                var elevation =
                    new ProcessStartInfo(Application.ExecutablePath, sharing ? "--usb-sharing" : "--standard") { Verb = "runas", UseShellExecute = true };
                using (var admin = Process.Start(elevation))
                {
                    admin.WaitForExit();
                    return admin.ExitCode;
                }
            }
            string parent =
                verify ? Path.GetTempPath()
                       : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                      "WiredCast");
            staging = Path.Combine(parent, "setup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            using (var data = Assembly.GetExecutingAssembly().GetManifestResourceStream(
                       "WiredCast.Setup.zip")) using (var zip = new ZipArchive(data, ZipArchiveMode.Read))
            {
                zip.ExtractToDirectory(staging);
            }
            string package = Path.Combine(staging, "WiredCast");
            foreach (var file in new[] { "Install.ps1", "Build.ps1", "WiredCast.exe", @"kvm\KVM.exe",
                                         @"kvm\Setup-Transport.ps1", @"scripts\Host.sha256",
                                         "WiredCast.UsbSharing.exe", @"scripts\UsbService.ps1",
                                         "WiredCast.AirPlayHost.exe" })
            {
                if (!File.Exists(Path.Combine(package, file)))
                    throw new InvalidDataException("Incomplete installer payload: " + file);
            }
            if (verify)
                return 0;
            string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var start =
                new ProcessStartInfo(shell, "-NoProfile -ExecutionPolicy RemoteSigned -File \"" + Path.Combine(package, "Install.ps1") +
                                                "\"" + (sharing ? " -EnableUsbService" : " -DisableUsbService")) { WorkingDirectory = package, UseShellExecute = false,
                                                          CreateNoWindow = true, RedirectStandardError = true };
            using (var child = Process.Start(start))
            {
                string error = child.StandardError.ReadToEnd();
                child.WaitForExit();
                if (child.ExitCode != 0)
                    throw new InvalidOperationException(
                        String.IsNullOrWhiteSpace(error) ? "Installation failed." : error);
            }
            Directory.Delete(staging, true);
            staging = null;
            MessageBox.Show("WiredCast is installed. Open WiredCast from Start.", "WiredCast setup");
            return 0;
        }
        catch (Exception e)
        {
            if (args.Length == 0 || args[0] != "--verify")
                MessageBox.Show(e.Message, "WiredCast setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            if (staging != null && Directory.Exists(staging))
                Directory.Delete(staging, true);
        }
    }
}
