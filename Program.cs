using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("HIDEEE")]
[assembly: AssemblyDescription("使用独立的全局快捷键隐藏和恢复窗口与托盘图标")]
[assembly: AssemblyProduct("HIDEEE")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

namespace WindowHider
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool firstInstance;
            using (var instance = new Mutex(true, @"Local\WindowHider.3D1D603F", out firstInstance))
            {
                if (!firstInstance)
                {
                    HotkeyWindow.OpenExisting();
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var controller = new AppController())
                using (var form = new MainForm(controller))
                {
                    controller.Attach(form);
                    Application.Run(form);
                }
            }
        }
    }
}
