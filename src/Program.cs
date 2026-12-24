using System;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("AdbQrPair")]
[assembly: AssemblyProduct("AdbQrPair")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace AdbQrPair
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
