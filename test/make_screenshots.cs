using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using PingTool;

// 生成 README 用的界面截图（docs/screenshots/）
class MakeShots
{
    static TabControl FindTabs(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            TabControl t = c as TabControl;
            if (t != null) return t;
            TabControl sub = FindTabs(c);
            if (sub != null) return sub;
        }
        return null;
    }

    static void Pump(int ms)
    {
        int n = ms / 20;
        for (int i = 0; i < n; i++) { Application.DoEvents(); Thread.Sleep(20); }
    }

    static void Shot(Form f, string path)
    {
        using (Bitmap bmp = new Bitmap(f.Width, f.Height))
        {
            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
            bmp.Save(path, ImageFormat.Png);
        }
        Console.WriteLine("  " + Path.GetFileName(path));
    }

    static void Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : "docs/screenshots";
        string sample = args.Length > 1 ? args[1] : "test/测试清单.xlsx";
        Directory.CreateDirectory(outDir);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Console.OutputEncoding = Encoding.UTF8;

        // 1) 单IP测试 + 路由追踪
        GuiMainForm f = new GuiMainForm();
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(0, 0);
        f.Show();
        TabControl tabs = FindTabs(f);
        Select(tabs, "单IP测试");
        f.SetSingleIp("192.168.1.88");
        f.StartSingleTest();
        Pump(1500);
        f.StartTrace();
        Pump(6000);
        Shot(f, Path.Combine(outDir, "01-单IP测试与路由追踪.png"));
        f.Close();

        // 2) 批量检测
        GuiMainForm f2 = new GuiMainForm();
        f2.StartPosition = FormStartPosition.Manual;
        f2.Location = new Point(0, 0);
        f2.Show();
        Select(FindTabs(f2), "批量检测");
        try { f2.LoadFile(sample); } catch { }
        f2.SetDisplayedFilePath("D:\\项目资料\\设备清单.xlsx");
        Pump(800);
        Shot(f2, Path.Combine(outDir, "02-批量检测.png"));
        f2.Close();

        // 3) 网段扫描
        GuiMainForm f3 = new GuiMainForm();
        f3.StartPosition = FormStartPosition.Manual;
        f3.Location = new Point(0, 0);
        f3.Show();
        Select(FindTabs(f3), "网段扫描");
        Pump(500);
        Shot(f3, Path.Combine(outDir, "03-网段扫描.png"));
        f3.Close();

        // 4) ARP 发现
        GuiMainForm f4 = new GuiMainForm();
        f4.StartPosition = FormStartPosition.Manual;
        f4.Location = new Point(0, 0);
        f4.Show();
        Select(FindTabs(f4), "ARP 发现");
        Pump(500);
        Shot(f4, Path.Combine(outDir, "04-ARP发现.png"));
        f4.Close();

        // 5) 网卡配置
        GuiMainForm f5 = new GuiMainForm();
        f5.StartPosition = FormStartPosition.Manual;
        f5.Location = new Point(0, 0);
        f5.Show();
        Select(FindTabs(f5), "网卡配置");
        Pump(800);
        Shot(f5, Path.Combine(outDir, "05-网卡配置.png"));
        f5.Close();

        // 6) 赞赏页
        GuiMainForm f7 = new GuiMainForm();
        f7.StartPosition = FormStartPosition.Manual;
        f7.Location = new Point(0, 0);
        f7.Show();
        Select(FindTabs(f7), "赞赏");
        Pump(900);
        Shot(f7, Path.Combine(outDir, "07-赞赏.png"));
        f7.Close();

        // 7) 被动嗅探
        GuiMainForm f6 = new GuiMainForm();
        f6.StartPosition = FormStartPosition.Manual;
        f6.Location = new Point(0, 0);
        f6.Show();
        Select(FindTabs(f6), "被动嗅探");
        Pump(500);
        Shot(f6, Path.Combine(outDir, "06-被动嗅探.png"));
        f6.Close();

        Console.WriteLine("截图完成");
    }

    static void Select(TabControl tabs, string title)
    {
        if (tabs == null) return;
        for (int i = 0; i < tabs.TabPages.Count; i++)
            if (tabs.TabPages[i].Text == title) { tabs.SelectedIndex = i; return; }
    }
}
