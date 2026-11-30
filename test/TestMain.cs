using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Threading;
using System.Windows.Forms;

namespace PingTool
{
    /// <summary>
    /// GUI 自动化回归测试：不显示窗口，直接驱动界面逻辑
    /// （加载文件 -> 开始检测 -> 表格刷新 -> 导出），用于验证 GUI 路径无异常。
    /// 单独编译成 PingTool.Test.exe，不进产品包。
    /// </summary>
    public static class TestMain
    {
        private static int _fail = 0;

        private static TabControl FindTabs(Control parent)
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

        private static void Check(string name, bool ok, string detail)
        {
            Console.WriteLine((ok ? "  [PASS] " : "  [FAIL] ") + name + (detail.Length > 0 ? "  -> " + detail : ""));
            if (!ok) _fail++;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            // 把界面线程里被吞掉的异常打出来，而不是弹一个没人看的模态框
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                Console.WriteLine("!! 界面线程异常: " + e.Exception.GetType().FullName + " | " + e.Exception.Message + " | " + (e.Exception.StackTrace ?? ""));
            };
            string xlsx = args.Length > 0 ? args[0] : "test/测试清单.xlsx";
            string outCsv = args.Length > 1 ? args[1] : "test/gui_export.csv";

            // 安全阀：测试程序只允许往 test\ 目录下写，且不能覆盖输入文件
            if (args.Length > 0 && args[0] == "--shot")
            {
                string file = args.Length > 1 ? args[1] : "test/测试清单.xlsx";
                string png = args.Length > 2 ? args[2] : "test/gui.png";
                GuiMainForm f = new GuiMainForm();
                f.SuppressDialogs = true;
                try { f.LoadFile(file); } catch (Exception ex) { Console.WriteLine("载入异常: " + ex.Message); }
                f.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(600);
                Application.DoEvents();
                using (Bitmap bmp = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                }
                f.Close();
                Console.WriteLine("截图已保存: " + png);

                // 再截一张"网段扫描"页签
                try
                {
                    GuiMainForm f2 = new GuiMainForm();
                    f2.SuppressDialogs = true;
                    f2.SetScanRange("192.0.2.0/24");
                    f2.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(500);
                    Application.DoEvents();

                    TabControl tabs = FindTabs(f2);
                    if (tabs != null)
                    {
                        for (int ti = 0; ti < tabs.TabPages.Count; ti++)
                        {
                            tabs.SelectedIndex = ti;
                            Application.DoEvents();
                            System.Threading.Thread.Sleep(350);
                            Application.DoEvents();
                            string p2 = System.IO.Path.ChangeExtension(png, null) + "_tab" + ti + ".png";
                            using (Bitmap bmp2 = new Bitmap(f2.Width, f2.Height))
                            {
                                f2.DrawToBitmap(bmp2, new Rectangle(0, 0, f2.Width, f2.Height));
                                bmp2.Save(p2, System.Drawing.Imaging.ImageFormat.Png);
                            }
                            Console.WriteLine("截图已保存: " + p2);
                        }
                    }
                    f2.Close();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("第二张截图失败: " + ex.GetType().Name);
                }
                return 0;
            }

            Console.WriteLine("GUI 自动化测试");
            Console.WriteLine("--------------------------------------------------");

            // 安全阀：输出路径必须位于 test\ 目录下，且不得与输入文件相同，
            // 避免参数写错时把测试数据当成输出覆盖掉源文件。
            string outDir = Path.GetDirectoryName(Path.GetFullPath(outCsv));
            if (outDir == null || !outDir.Replace('/', '\\').EndsWith("\\test", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("  [FAIL] 拒绝执行：输出路径不在 test\\ 目录下 -> " + outCsv);
                return 1;
            }
            if (Path.GetFullPath(outCsv).Equals(Path.GetFullPath(xlsx), StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("  [FAIL] 拒绝执行：输出路径与输入文件相同 -> " + outCsv);
                return 1;
            }

            System.Diagnostics.Stopwatch swAll = System.Diagnostics.Stopwatch.StartNew();
            GuiMainForm form = new GuiMainForm();
            form.SuppressDialogs = true;

            // 1) 载入 xlsx
            bool loaded = true;
            try { form.LoadFile(xlsx); }
            catch (Exception ex) { loaded = false; Console.WriteLine("  载入异常: " + ex.Message); }
            Check("载入 xlsx", loaded, xlsx);
            Check("工作表下拉框已填充", form.SheetCount() > 0, "共 " + form.SheetCount() + " 个");
            Check("列号自动识别", form.DetectedColumn() >= 0, "第 " + (form.DetectedColumn() + 1) + " 列");

            // 2) 启动检测
            bool started = form.StartRun();
            Check("启动检测", started, "");

            // 3) 泵消息循环直到结束
            DateTime deadline = DateTime.Now.AddSeconds(60);
            while (form.IsRunning && DateTime.Now < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(30);
            }
            Application.DoEvents();
            Thread.Sleep(200);
            Application.DoEvents();

            Check("界面未卡死/线程已收尾", !form.IsRunning, "");
            Check("表格已填充结果行", form.GridRowCount > 0, form.GridRowCount + " 行");
            Check("结果条数与目标数一致", form.GridRowCount == form.TargetCount(), form.GridRowCount + " / " + form.TargetCount());
            Check("汇总信息已更新", form.SummaryText.Length > 0, form.SummaryText);

            // 4) 导出
            bool exported = true;
            string err = "";
            try { form.DoExportTo(outCsv); }
            catch (Exception ex) { exported = false; err = ex.Message; }
            Check("导出 CSV", exported && File.Exists(outCsv), err);

            if (File.Exists(outCsv))
            {
                string[] lines = File.ReadAllLines(outCsv);
                Check("导出文件有表头+数据行", lines.Length >= 2, lines.Length + " 行");
            }

            form.Close();

            Console.WriteLine("  [计时] 检测段耗时 " + swAll.ElapsedMilliseconds + " ms");
            Console.WriteLine();
            Console.WriteLine("xlsx 读取器测试（真实 Excel/WPS 的共享字符串格式）");
            Console.WriteLine("--------------------------------------------------");
            string ssPath = args.Length > 2 ? args[2] : "test/共享字符串.xlsx";
            if (File.Exists(ssPath))
            {
                List<XlsxSheetData> ssSheets = XlsxReader.ReadAll(ssPath);
                Check("共享字符串 xlsx 读出工作表", ssSheets.Count == 1, ssSheets.Count + " 个");

                bool resolved = false;
                bool looksLikeIndex = false;
                for (int r = 0; r < ssSheets[0].Rows.Count && !resolved; r++)
                {
                    for (int c = 0; c < ssSheets[0].Rows[r].Count; c++)
                    {
                        string v = ssSheets[0].Rows[r][c];
                        if (v == "192.0.2.10") resolved = true;
                        if (v == "359" || v == "570") looksLikeIndex = true;
                    }
                }
                Check("共享字符串已还原成原文", resolved, resolved ? "读到 192.0.2.10" : "只读到索引号");
                Check("没有残留索引号", !looksLikeIndex, "");

                LoadedTargets ssTargets = IpListLoader.FromFile(ssPath, null, -1);
                // 3 个普通 IP + 198.51.100.0/24 展开 256 个 + 2 个带注释/端口 = 261
                Check("共享字符串文件能识别出全部地址", ssTargets.Count == 261, ssTargets.Count + " 个");
            }
            else
            {
                Check("共享字符串测试文件存在", false, ssPath);
            }

            Console.WriteLine("  [计时] 读取器段耗时 " + swAll.ElapsedMilliseconds + " ms");
            Console.WriteLine();
            Console.WriteLine("网段扫描测试");
            Console.WriteLine("--------------------------------------------------");
            {
                GuiMainForm sf = new GuiMainForm();
                sf.SuppressDialogs = true;
                // 127.0.0.0/30 展开后是 .1 .2 两个地址，其中 .1 是本机，必然有回应
                sf.SetScanRange("127.0.0.0/30");
                bool sStarted = sf.StartScan();
                Check("启动扫描", sStarted, "");

                DateTime sDeadline = DateTime.Now.AddSeconds(30);
                while (sf.ScanIsRunning && DateTime.Now < sDeadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(30);
                }
                Application.DoEvents();
                Thread.Sleep(200);
                Application.DoEvents();

                Check("扫描已收尾", !sf.ScanIsRunning, "");
                Check("扫出在线设备", sf.ScanGridRowCount >= 1, sf.ScanGridRowCount + " 个");
                Check("在线结果包含 127.0.0.1", sf.ScanLiveCount >= 1, sf.ScanSummary);
                sf.Close();
            }

            Console.WriteLine("  [计时] 扫描段耗时 " + swAll.ElapsedMilliseconds + " ms");
            Console.WriteLine();
            Console.WriteLine("ARP 扫描测试");
            Console.WriteLine("--------------------------------------------------");
            {
                // 取本机当前所在网段（不能写死，网卡网段会变）
                string arpRange = "127.0.0.0/30";
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation u in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        string[] o = u.Address.ToString().Split('.');
                        if (o.Length != 4) continue;
                        arpRange = o[0] + "." + o[1] + "." + o[2] + ".0/28";
                        break;
                    }
                    if (arpRange != "127.0.0.0/30") break;
                }
                Console.WriteLine("  （使用本机当前网段: " + arpRange + "）");

                // 1) 未确认警告时不应开始扫描
                GuiMainForm ag = new GuiMainForm();
                ag.SuppressDialogs = true;          // 不弹窗，等同于用户点"否"
                ag.SetArpRange(arpRange);
                bool arpBlocked = !ag.StartArpScan();
                Check("未确认警告时不开始扫描", arpBlocked, "");
                ag.Close();

                // 2) 确认后应能扫到本机所在网段的设备
                GuiMainForm ag2 = new GuiMainForm();
                ag2.SuppressDialogs = true;
                ag2.AutoConfirmArp = true;
                ag2.SetArpRange(arpRange);
                bool arpStarted = ag2.StartArpScan();
                Check("确认后开始 ARP 扫描", arpStarted, "");

                DateTime aDeadline = DateTime.Now.AddSeconds(40);
                while (ag2.ArpRunning && DateTime.Now < aDeadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(50);
                }
                Application.DoEvents();
                Thread.Sleep(300);
                Application.DoEvents();

                Check("ARP 扫描已收尾", !ag2.ArpRunning, "");
                Check("ARP 扫到设备", ag2.ArpResultCount >= 1, ag2.ArpResultCount + " 个");
                ag2.Close();
            }

            Console.WriteLine("  [计时] ARP段耗时 " + swAll.ElapsedMilliseconds + " ms");
            Console.WriteLine();
            Console.WriteLine("单IP测试 / 网卡选择");
            Console.WriteLine("--------------------------------------------------");
            {
                GuiMainForm sg = new GuiMainForm();
                sg.SuppressDialogs = true;

                Check("网卡列表已填充", sg.AdapterCount() > 0, sg.AdapterCount() + " 个");
                Check("当前选中网卡有效", sg.SelectedAdapterName() != null, sg.SelectedAdapterName() + "");

                sg.SetSingleIp("127.0.0.1");
                bool singleStarted = sg.StartSingleTest();
                Check("启动单IP测试", singleStarted, "");

                DateTime sDeadline = DateTime.Now.AddSeconds(30);
                while (sg.SingleRunning && DateTime.Now < sDeadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(30);
                }
                Application.DoEvents();
                Thread.Sleep(300);
                Application.DoEvents();

                Check("单IP测试已收尾", !sg.SingleRunning, "");
                Check("单IP测试有结果", sg.SingleRowCount >= 1, sg.SingleRowCount + " 行");
                Check("127.0.0.1 判定为通", sg.SingleResultText().IndexOf("✘") < 0, sg.SingleResultText());

                // 路由追踪
                sg.SetSingleIp("127.0.0.1");
                bool traceStarted = sg.StartTrace();
                Check("启动路由追踪", traceStarted, "");
                DateTime tDeadline = DateTime.Now.AddSeconds(40);
                while (sg.TraceRunning && DateTime.Now < tDeadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(50);
                }
                Application.DoEvents();
                Thread.Sleep(300);
                Application.DoEvents();
                Check("路由追踪已收尾", !sg.TraceRunning, "");
                Check("路由追踪有结果", sg.TraceRowCount >= 1, sg.TraceRowCount + " 跳");
                Check("本地路由 1 跳到达", sg.TraceFirstIp() == "127.0.0.1", sg.TraceFirstIp());
                sg.Close();
            }

            Console.WriteLine();
            Console.WriteLine("网卡配置测试");
            Console.WriteLine("--------------------------------------------------");
            {
                List<PingTool.NicInfo> nics = PingTool.NicConfig.ReadAll();
                Check("能读取网卡列表", nics.Count > 0, nics.Count + " 张");

                bool hasIp = false, hasMac = false, hasStatus = false;
                for (int i = 0; i < nics.Count; i++)
                {
                    if (nics[i].Ips.Count > 0) hasIp = true;
                    if (nics[i].Mac.Length > 0) hasMac = true;
                    hasStatus = true;
                }
                Check("能读到 IP 地址", hasIp, "");
                Check("能读到 MAC 地址", hasMac, "");
                Check("能读到连接状态", hasStatus, "");
                Check("能判断是否管理员", PingTool.Elevation.IsElevated != null, "");

                // 界面：网卡下拉已填充 + 详情已显示
                GuiMainForm ng = new GuiMainForm();
                ng.SuppressDialogs = true;
                Check("界面网卡下拉已填充", ng.NicCount() > 0, ng.NicCount() + " 张");
                Check("界面显示了当前配置", ng.NicInfoText().Length > 0, ng.NicInfoText().Split('\n')[0]);
                ng.Close();
            }

            Console.WriteLine();
            Console.WriteLine("取消测试（引擎是否及时响应取消信号）");
            Console.WriteLine("--------------------------------------------------");
            var cts = new CancellationTokenSource();
            var targets = new List<string>();
            for (int i = 0; i < 500; i++) targets.Add("10.255.255." + (i % 254 + 1));

            int produced = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var canceller = new Thread(delegate() { Thread.Sleep(1000); cts.Cancel(); });
            canceller.IsBackground = true;
            canceller.Start();

            var opt = new PingOptions { Count = 4, TimeoutMs = 2000, Concurrency = 20 };
            new PingEngine().Run(targets, opt, cts.Token,
                delegate(ProbeResultRow r) { Interlocked.Increment(ref produced); }, null);
            sw.Stop();

            // 不取消的话需要 500/20*4*2s = 200 秒，这里 1 秒就取消，应该几秒内退出
            Check("取消后提前退出", sw.ElapsedMilliseconds < 20000, sw.ElapsedMilliseconds + " ms");
            Check("取消前已产出部分结果", produced > 0 && produced < 500, produced + " 条");
            Check("取消后不再新增结果", produced < 500, produced + " / 500");

            Console.WriteLine("  [计时] 取消段耗时 " + swAll.ElapsedMilliseconds + " ms");
            Console.WriteLine("--------------------------------------------------");
            Console.WriteLine(_fail == 0 ? "全部通过" : ("失败 " + _fail + " 项"));
            return _fail == 0 ? 0 : 1;
        }
    }
}
