using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace AdbQrPair
{
    public class PairingException : Exception
    {
        public PairingException(string message) : base(message) { }
    }

    /// <summary>One pairing attempt, from waiting for the scan to a device in state "device".</summary>
    public class PairingSession
    {
        const string PairingType = "_adb-tls-pairing._tcp";
        const string ConnectType = "_adb-tls-connect._tcp";
        const int MaxConnectAttempts = 5;

        public readonly string ServiceName = "adbqr-" + RandomText(8);
        public readonly string Password = RandomText(12);

        public int PollMilliseconds = 1000;

        public string Payload
        {
            get { return "WIFI:T:ADB;S:" + ServiceName + ";P:" + Password + ";;"; }
        }

        readonly Adb adb;
        readonly Action<string> status;

        // What to say if the time limit is reached; updated as the session progresses.
        volatile string timeoutReason;

        public PairingSession(Adb adb, Action<string> status)
        {
            this.adb = adb;
            this.status = status;
            timeoutReason = "adb did not respond.";
        }

        /// <summary>
        /// Returns normally once the phone is connected. Throws PairingException on failure or
        /// timeout, and OperationCanceledException if the caller cancels.
        /// </summary>
        public void Run(TimeSpan limit, CancellationToken cancel)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                deadline.CancelAfter(limit);
                try
                {
                    Execute(deadline.Token);
                }
                catch (OperationCanceledException)
                {
                    if (cancel.IsCancellationRequested) throw;
                    throw new PairingException("Timed out after " + (int)limit.TotalSeconds +
                                               " seconds.\n" + timeoutReason);
                }
            }
        }

        void Execute(CancellationToken cancel)
        {
            status("Starting adb...");
            AdbResult server = adb.Run(cancel, "start-server");
            if (server.ExitCode != 0) throw Failed("adb start-server", server);

            MdnsService phone = WaitForScan(cancel);

            status("Pairing with " + phone.Address + "...");
            timeoutReason = "\"adb pair " + phone.Address + "\" did not finish.";
            AdbResult pair = adb.Run(cancel, "pair", phone.Address, Password);
            // adb can exit with 0 even when pairing fails, so check the message.
            if (pair.ExitCode != 0 || pair.Output.IndexOf("Successfully paired", StringComparison.Ordinal) < 0)
                throw Failed("adb pair " + phone.Address, pair);

            Match guid = Regex.Match(pair.Output, @"\[guid=([^\]]+)\]");
            Connect(phone.Host, guid.Success ? guid.Groups[1].Value : null, cancel);
        }

        MdnsService WaitForScan(CancellationToken cancel)
        {
            status("Waiting for the phone to scan the QR code...");
            while (true)
            {
                AdbResult result = adb.Run(cancel, "mdns", "services");
                if (result.ExitCode != 0)
                {
                    timeoutReason = Describe("adb mdns services", result);
                    throw new PairingException(timeoutReason);
                }
                foreach (MdnsService service in Adb.ParseServices(result.Output))
                    if (service.Type == PairingType && service.Name == ServiceName) return service;

                timeoutReason = "The phone never showed up in \"adb mdns services\".\n" +
                    "Check that the QR code was scanned, that phone and PC are on the same Wi-Fi " +
                    "(not a guest network), and that the firewall or a VPN is not blocking adb.";
                Sleep(cancel);
            }
        }

        void Connect(string host, string guid, CancellationToken cancel)
        {
            status("Paired. Connecting...");
            timeoutReason = "Paired, but the phone did not appear as connected.";
            var names = new HashSet<string>(); // mDNS instance names that belong to this phone
            if (guid != null) names.Add(guid);
            int attempts = 0;

            while (true)
            {
                AdbResult services = adb.Run(cancel, "mdns", "services");
                var targets = new List<MdnsService>();
                foreach (MdnsService service in Adb.ParseServices(services.Output))
                {
                    if (service.Type != ConnectType || service.Host != host) continue;
                    names.Add(service.Name);
                    targets.Add(service);
                }

                AdbResult devices = adb.Run(cancel, "devices");
                if (devices.ExitCode != 0) throw Failed("adb devices", devices);

                string state = null;
                foreach (AdbDevice device in Adb.ParseDevices(devices.Output))
                {
                    if (!IsPhone(device.Serial, host, names)) continue;
                    if (device.State == "device") return;
                    state = device.Serial + " is \"" + device.State + "\"";
                }

                if (state != null)
                {
                    timeoutReason = "Paired, but the phone is not ready: " + state + ".";
                }
                else if (targets.Count == 0)
                {
                    timeoutReason = "Paired, but no " + ConnectType + " entry appeared for " + host +
                                    ".\nCheck that Wireless debugging is still on.";
                }
                else
                {
                    // The connect port differs from the pairing port.
                    string address = targets[attempts % targets.Count].Address;
                    status("Connecting to " + address + "...");
                    AdbResult connect = adb.Run(cancel, "connect", address);
                    attempts++;
                    // "adb connect" also exits with 0 on failure.
                    if (!connect.Output.StartsWith("connected to") &&
                        !connect.Output.StartsWith("already connected to"))
                    {
                        timeoutReason = Describe("adb connect " + address, connect);
                        if (attempts >= MaxConnectAttempts) throw new PairingException(timeoutReason);
                    }
                    else
                    {
                        timeoutReason = "\"adb connect " + address + "\" reported success, " +
                                        "but \"adb devices\" does not list the phone.";
                    }
                }
                Sleep(cancel);
            }
        }

        /// <summary>A device serial is either IP:port or an mDNS name such as adb-XYZ._adb-tls-connect._tcp.</summary>
        static bool IsPhone(string serial, string host, HashSet<string> names)
        {
            if (serial.StartsWith(host + ":", StringComparison.Ordinal)) return true;
            int suffix = serial.IndexOf("._adb-tls-connect", StringComparison.Ordinal);
            return suffix > 0 && names.Contains(serial.Substring(0, suffix));
        }

        void Sleep(CancellationToken cancel)
        {
            cancel.WaitHandle.WaitOne(PollMilliseconds);
            cancel.ThrowIfCancellationRequested();
        }

        static PairingException Failed(string command, AdbResult result)
        {
            return new PairingException(Describe(command, result));
        }

        static string Describe(string command, AdbResult result)
        {
            string output = result.Output.Length > 0 ? result.Output : "(no output, exit code " + result.ExitCode + ")";
            return "\"" + command + "\" failed:\n" + output;
        }

        static string RandomText(int length)
        {
            // Letters and digits only, so nothing needs escaping in the QR payload.
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
            var text = new StringBuilder(length);
            var buffer = new byte[1];
            using (var random = RandomNumberGenerator.Create())
            {
                while (text.Length < length)
                {
                    random.GetBytes(buffer);
                    if (buffer[0] < 256 - 256 % alphabet.Length) // avoid modulo bias
                        text.Append(alphabet[buffer[0] % alphabet.Length]);
                }
            }
            return text.ToString();
        }
    }
}
