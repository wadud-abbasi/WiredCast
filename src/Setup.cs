using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Principal;
using System.Windows.Forms;

[assembly:AssemblyProduct("WiredCast Setup")]
[assembly:AssemblyFileVersion("0.4.0.0")]
internal static class Setup
{
    [STAThread]
    static int Main(string[] args)
    {
        string staging = null;
        try
        {
            bool verify = args.Length == 1 && args[0] == "--verify";
            if (args.Length != 0 && !verify)
                return 2;
            if (!verify &&
                !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            {
                var elevation =
                    new ProcessStartInfo(Application.ExecutablePath) { Verb = "runas", UseShellExecute = true };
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
            foreach (var file in new[] { "Install.ps1", "Build.ps1", "WiredCast.exe", @"iPadKVM\iPadKVM.exe",
                                         @"iPadKVM\Setup-Transport.ps1", @"scripts\Host.sha256",
                                         "WiredCast.AirPlayHost.exe" })
            {
                if (!File.Exists(Path.Combine(package, file)))
                    throw new InvalidDataException("Incomplete installer payload: " + file);
            }
            if (verify)
                return 0;
            string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var start =
                new ProcessStartInfo(shell, "-NoProfile -File \"" + Path.Combine(package, "Install.ps1") +
                                                "\"") { WorkingDirectory = package, UseShellExecute = false,
                                                          CreateNoWindow = true, RedirectStandardError = true };
            using (var child = Process.Start(start))
            {
                string error = child.StandardError.ReadToEnd();
                child.WaitForExit();
                if (child.ExitCode != 0)
                    throw new InvalidOperationException(
                        String.IsNullOrWhiteSpace(error) ? "Installation failed." : error);
            }
            MessageBox.Show("WiredCast is installed. Open WiredCast from Start.", "WiredCast setup");
            return 0;
        }
        catch (Exception e)
        {
            if (args.Length == 0)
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
