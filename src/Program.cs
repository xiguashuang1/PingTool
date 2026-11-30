using System;
using System.IO;
using System.Windows.Forms;

namespace PingTool
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                // 无参数：直接开图形界面
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new GuiMainForm());
                return 0;
            }

            // 提权实例：执行一次网卡修改后退出
            if (args.Length == 2 && args[0] == "--apply-nic")
            {
                string opFile = args[1];
                NicPendingOp op = NicPendingOp.Load(opFile);
                string err = Elevation.Execute(op);
                try { File.Delete(opFile); } catch { }
                MessageBox.Show(
                    err == null ? "网卡配置已修改成功。" : "网卡配置修改失败：\n\n" + err,
                    err == null ? "完成" : "错误",
                    MessageBoxButtons.OK,
                    err == null ? MessageBoxIcon.Information : MessageBoxIcon.Error);
                return err == null ? 0 : 1;
            }

            // 命令行模式：确保有可用的标准输出
            bool createdNew = ConsoleUtil.EnsureConsole();
            int code = CliRunner.Run(args);
            if (createdNew)
            {
                Out.WriteLine();
                Out.WriteLine("按回车键关闭...");
                try { Console.ReadLine(); } catch { }
            }
            return code;
        }
    }
}
