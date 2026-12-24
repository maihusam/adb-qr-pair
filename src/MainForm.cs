using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AdbQrPair
{
    public class MainForm : Form
    {
        const int ClientWidth = 380;
        static readonly TimeSpan Limit = TimeSpan.FromSeconds(120);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        readonly bool dark;
        readonly Color background, foreground, muted, success, failure;
        readonly float scale;

        readonly PictureBox qr = new PictureBox();
        readonly Label instructions = new Label();
        readonly Label status = new Label();
        readonly Label connected = new Label();
        readonly TextBox error = new TextBox();
        readonly Button retry = new Button();

        CancellationTokenSource cancel;

        public MainForm()
        {
            dark = UsesDarkTheme();
            background = dark ? Color.FromArgb(32, 32, 32) : SystemColors.Window;
            foreground = dark ? Color.FromArgb(240, 240, 240) : SystemColors.WindowText;
            muted = dark ? Color.FromArgb(165, 165, 165) : Color.FromArgb(96, 96, 96);
            success = dark ? Color.FromArgb(108, 203, 95) : Color.FromArgb(15, 123, 15);
            failure = dark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28);
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;

            Text = "AdbQrPair";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = background;
            ForeColor = foreground;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None; // sizes are scaled by hand below
            ClientSize = new Size(S(ClientWidth), S(480));

            instructions.Text = "Phone: Developer options > Wireless debugging > Pair device with QR code";
            Place(instructions, 16, 12, ClientWidth - 32, 44);

            Place(qr, (ClientWidth - 300) / 2, 62, 300, 300);
            qr.BackColor = Color.White;
            qr.SizeMode = PictureBoxSizeMode.CenterImage;

            Place(status, 16, 372, ClientWidth - 32, 44);
            Place(connected, 16, 420, ClientWidth - 32, 48);
            connected.ForeColor = muted;
            connected.AutoEllipsis = true;

            Place(error, 16, 372, ClientWidth - 32, 56);
            error.Multiline = true;
            error.ReadOnly = true;
            error.ScrollBars = ScrollBars.Vertical;
            error.BorderStyle = BorderStyle.None;
            error.BackColor = background;
            error.ForeColor = failure;
            error.Visible = false;

            Place(retry, (ClientWidth - 100) / 2, 436, 100, 30);
            retry.Text = "Retry";
            retry.Visible = false;
            if (dark)
            {
                retry.FlatStyle = FlatStyle.Flat;
                retry.BackColor = Color.FromArgb(55, 55, 55);
                retry.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 100);
            }
            retry.Click += (s, e) => Start();

            Shown += (s, e) => Start();
            FormClosing += (s, e) => { if (cancel != null) cancel.Cancel(); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!dark) return;
            int on = 1;
            DwmSetWindowAttribute(Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref on, sizeof(int));
        }

        static bool UsesDarkTheme()
        {
            object value = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1);
            return value is int && (int)value == 0;
        }

        int S(int pixels)
        {
            return (int)Math.Round(pixels * scale);
        }

        void Place(Control control, int x, int y, int width, int height)
        {
            control.SetBounds(S(x), S(y), S(width), S(height));
            var label = control as Label;
            if (label != null) label.TextAlign = ContentAlignment.TopCenter;
            Controls.Add(control);
        }

        async void Start()
        {
            retry.Visible = false;
            error.Visible = false;
            status.Visible = true;
            status.ForeColor = foreground;
            connected.Visible = true;
            connected.Text = "";

            var source = new CancellationTokenSource();
            cancel = source;
            try
            {
                string path = Adb.Find(AppDomain.CurrentDomain.BaseDirectory);
                var adb = new Adb(path);
                var progress = new Progress<string>(text => { if (!source.IsCancellationRequested) status.Text = text; });
                var session = new PairingSession(adb, ((IProgress<string>)progress).Report);
                ShowQr(session.Payload);

                if (path == null)
                    throw new PairingException("adb.exe was not found. Put it next to AdbQrPair.exe, add it to PATH, " +
                                               "or install the Android SDK Platform-Tools.");

                var note = ListConnected(adb, source.Token);
                await Task.Run(() => session.Run(Limit, source.Token));

                status.Text = "Success: phone connected";
                status.ForeColor = success;
                status.Font = new Font(Font, FontStyle.Bold);
                connected.Visible = false;
                await Task.Delay(2000);
                Close();
            }
            catch (OperationCanceledException)
            {
                // The window is closing.
            }
            catch (Exception e)
            {
                if (source.IsCancellationRequested) return;
                source.Cancel(); // stops the "already connected" lookup
                ShowError(e.Message);
            }
        }

        async Task ListConnected(Adb adb, CancellationToken token)
        {
            try
            {
                List<string> serials = await Task.Run(() =>
                {
                    var list = new List<string>();
                    foreach (AdbDevice device in Adb.ParseDevices(adb.Run(token, "devices").Output))
                        if (device.State == "device") list.Add(device.Serial);
                    return list;
                });
                if (serials.Count > 0 && !token.IsCancellationRequested)
                    connected.Text = "Already connected: " + string.Join(", ", serials.ToArray());
            }
            catch (Exception)
            {
                // Only an informational note; the pairing session reports real adb problems.
            }
        }

        void ShowError(string message)
        {
            status.Visible = false;
            connected.Visible = false;
            qr.Image = null; // this code is no longer being watched
            qr.Visible = false;
            error.SetBounds(S(16), S(62), S(ClientWidth - 32), S(360));
            error.Text = message.Replace("\r\n", "\n").Replace("\n", "\r\n");
            error.Select(0, 0);
            // A scrollbar only when the message does not fit.
            Size needed = TextRenderer.MeasureText(error.Text, error.Font, new Size(error.Width, int.MaxValue),
                                                   TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            error.ScrollBars = needed.Height > error.Height ? ScrollBars.Vertical : ScrollBars.None;
            error.Visible = true;
            retry.Visible = true;
            retry.Focus();
        }

        void ShowQr(string payload)
        {
            bool[,] modules = QrCode.Encode(payload);
            int count = modules.GetLength(0);
            int module = S(300) / (count + 8); // 4 modules of quiet zone on each side
            var image = new Bitmap(count * module, count * module);
            using (Graphics g = Graphics.FromImage(image))
            {
                g.Clear(Color.White);
                for (int y = 0; y < count; y++)
                    for (int x = 0; x < count; x++)
                        if (modules[y, x]) g.FillRectangle(Brushes.Black, x * module, y * module, module, module);
            }
            Image old = qr.Image;
            qr.Image = image;
            qr.Visible = true;
            if (old != null) old.Dispose();
        }
    }
}
