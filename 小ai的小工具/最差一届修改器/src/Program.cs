using System;
using System.IO;
using System.Windows.Forms;

namespace WceTrainer
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                try
                {
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup-error.txt"),
                        DateTime.Now + "\r\n" + ex);
                }
                catch { }
                MessageBox.Show(ex.ToString(), "修改器启动失败");
            }
        }
    }
}
