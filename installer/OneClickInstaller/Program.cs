using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace EasyHKMP.OneClickInstaller;

internal static class Program {
    private const string ResourceName = "EasyHKMP.payload.zip";

    private static int Main(string[] args) {
        try {
            Console.OutputEncoding = Encoding.UTF8;
            Console.Title = "EasyHKMP Installer";
        } catch {
            // Non-interactive console host.
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "EasyHKMP-Setup-" + Guid.NewGuid().ToString("N"));
        int exitCode = 1;
        try {
            Directory.CreateDirectory(tempDir);
            string zipPath = Path.Combine(tempDir, "payload.zip");

            using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)) {
                if (resource == null) {
                    Console.WriteLine("Embedded installer payload is missing. Please re-download EasyHKMP-shade-Installer.exe.");
                    return 1;
                }
                using (FileStream fs = File.Create(zipPath)) {
                    resource.CopyTo(fs);
                }
            }

            ZipFile.ExtractToDirectory(zipPath, tempDir);
            try { File.Delete(zipPath); } catch { }

            string script = Path.Combine(tempDir, "files", "install.ps1");
            if (!File.Exists(script)) {
                Console.WriteLine("install.ps1 was not found inside the installer payload.");
                return 1;
            }

            var sb = new StringBuilder("-NoProfile -ExecutionPolicy Bypass -File ");
            sb.Append('"').Append(script).Append('"');
            foreach (string rawArg in args) {
                string arg = rawArg;
                if (string.Equals(arg, "--uninstall", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "-uninstall", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "/uninstall", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "-u", StringComparison.OrdinalIgnoreCase)) {
                    sb.Append(" -Uninstall");
                    continue;
                }
                if (string.Equals(arg, "--install", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "-install", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "/install", StringComparison.OrdinalIgnoreCase)) {
                    sb.Append(" -Install");
                    continue;
                }
                sb.Append(' ').Append('"').Append(arg.Replace("\"", "\\\"")).Append('"');
            }

            var psi = new ProcessStartInfo {
                FileName = "powershell.exe",
                Arguments = sb.ToString(),
                WorkingDirectory = Path.Combine(tempDir, "files"),
                UseShellExecute = false
            };

            using var process = Process.Start(psi);
            if (process == null) {
                Console.WriteLine("Could not start PowerShell.");
                return 1;
            }
            process.WaitForExit();
            exitCode = process.ExitCode;
            return exitCode;
        } catch (Exception ex) {
            Console.WriteLine("Installer error: " + ex.Message);
            return 1;
        } finally {
            try {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            } catch {
                // Best-effort cleanup of temp directory.
            }

            try {
                if (!Console.IsInputRedirected) {
                    Console.WriteLine();
                    Console.WriteLine("Press Enter to close... / 창을 닫으려면 Enter를 누르세요...");
                    Console.ReadLine();
                }
            } catch {
            }
        }
    }
}
