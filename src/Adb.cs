using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace AdbQrPair
{
    public class MdnsService
    {
        public string Name;
        public string Type;
        public string Address; // IP:port

        public string Host
        {
            get { return Address.Substring(0, Address.LastIndexOf(':')); }
        }
    }

    public class AdbDevice
    {
        public string Serial;
        public string State;
    }

    public class AdbResult
    {
        public int ExitCode;
        public string Output; // stdout and stderr, trimmed
    }

    public class Adb
    {
        public readonly string Path;

        public Adb(string path) { Path = path; }

        /// <summary>Looks next to the exe, then PATH, ANDROID_HOME and the default SDK folder.</summary>
        public static string Find(string exeDirectory)
        {
            var folders = new List<string>();
            folders.Add(exeDirectory);
            folders.Add(System.IO.Path.Combine(exeDirectory, "platform-tools"));
            folders.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
            foreach (string variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
            {
                string sdk = Environment.GetEnvironmentVariable(variable);
                if (!string.IsNullOrEmpty(sdk)) folders.Add(sdk.Trim('"') + "\\platform-tools");
            }
            folders.Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) +
                        "\\Android\\Sdk\\platform-tools");

            foreach (string folder in folders)
            {
                string clean = folder.Trim().Trim('"');
                if (clean.Length == 0) continue;
                try
                {
                    string candidate = System.IO.Path.GetFullPath(System.IO.Path.Combine(clean, "adb.exe"));
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
                catch (PathTooLongException) { }
            }
            return null;
        }

        /// <summary>
        /// Runs adb and returns its output. Throws OperationCanceledException when cancelled,
        /// which covers the overall time limit.
        /// </summary>
        public AdbResult Run(CancellationToken cancel, params string[] arguments)
        {
            cancel.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo(Path, string.Join(" ", Array.ConvertAll(arguments, Quote)));
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.StandardOutputEncoding = Encoding.UTF8;
            info.StandardErrorEncoding = Encoding.UTF8;

            var output = new StringBuilder();
            using (var process = new Process())
            using (var outputClosed = new ManualResetEvent(false))
            using (var errorClosed = new ManualResetEvent(false))
            {
                process.StartInfo = info;
                process.OutputDataReceived += (s, e) => Collect(output, e.Data, outputClosed);
                process.ErrorDataReceived += (s, e) => Collect(output, e.Data, errorClosed);
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                // Wait for the process, not for end of stream: an adb server started by this
                // command inherits the pipes and keeps them open.
                while (!process.WaitForExit(100))
                {
                    if (!cancel.IsCancellationRequested) continue;
                    try { process.Kill(); }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                    cancel.ThrowIfCancellationRequested();
                }
                WaitHandle.WaitAll(new WaitHandle[] { outputClosed, errorClosed }, 500);

                process.CancelOutputRead();
                process.CancelErrorRead();
                var result = new AdbResult();
                result.ExitCode = process.ExitCode;
                lock (output) result.Output = output.ToString().Trim();
                return result;
            }
        }

        static void Collect(StringBuilder output, string line, ManualResetEvent closed)
        {
            try
            {
                if (line == null) closed.Set();
                else lock (output) output.AppendLine(line);
            }
            catch (ObjectDisposedException) { }
        }

        static string Quote(string argument)
        {
            return argument.IndexOf(' ') < 0 ? argument : "\"" + argument + "\"";
        }

        public static List<MdnsService> ParseServices(string output)
        {
            var services = new List<MdnsService>();
            foreach (string line in output.Split('\n'))
            {
                // <instance name> <type> <ip:port>; the name may contain spaces.
                string[] parts = line.Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3) continue;
                string type = parts[parts.Length - 2].TrimEnd('.');
                string address = parts[parts.Length - 1];
                if (!type.StartsWith("_adb") || address.LastIndexOf(':') <= 0) continue;

                var service = new MdnsService();
                service.Name = string.Join(" ", parts, 0, parts.Length - 2);
                service.Type = type;
                service.Address = address;
                services.Add(service);
            }
            return services;
        }

        public static List<AdbDevice> ParseDevices(string output)
        {
            var devices = new List<AdbDevice>();
            foreach (string line in output.Split('\n'))
            {
                string[] parts = line.TrimEnd('\r').Split('\t');
                if (parts.Length < 2) continue;
                var device = new AdbDevice();
                device.Serial = parts[0].Trim();
                device.State = parts[1].Trim();
                devices.Add(device);
            }
            return devices;
        }
    }
}
