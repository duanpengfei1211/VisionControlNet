using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VisionNet2._0;

namespace VisionControlNet
{
    internal static class Program
    {
        /// <summary>
        /// 应用程序的主入口点。
        /// </summary>
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (Mutex.TryOpenExisting("VisionControlNet", out Mutex mutex))
            {
                MessageBox.Show("已运行程序,请不要重复运行!");
                Application.Exit();
                return;
            }
            mutex = new Mutex(true, "VisionControlNet");
            if (Welcome.GetInstance().ShowDialog() == DialogResult.OK)
            {
                Application.Run(MainForm.GetInstance());
            }

        }
    }
}
