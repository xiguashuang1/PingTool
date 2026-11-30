using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace PingTool
{
    /// <summary>命令行模式的参数与执行</summary>
    public class CliRunner
    {
        public static int Run(string[] args)
        {
            var opt = new PingOptions();
            string inputFile = null;
            string pasteText = null;
            string sheetSpec = null;
            int colSpec = -1;
            string outputFile = null;
            bool onlyFail = false;
            bool noHeader = false;
            bool quiet = false;
            bool showHelp = false;
            bool concurrencySpecified = false;
            bool countSpecified = false;
            bool writeBack = false;
            bool scanMode = false;
            string scanSpec = null;
            bool nicListMode = false;
            bool traceMode = false;
            string traceTarget = null;
            int traceHops = 20;
            bool arpMode = false;
            string arpSpec = null;
            bool sniffMode = false;
            int sniffSeconds = 10;
            bool assumeYes = false;
            string adapterName = null;

            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    switch (a.ToLowerInvariant())
                    {
                        case "-i":
                        case "--input":
                            inputFile = Next(args, ref i);
                            break;
                        case "-p":
                        case "--paste":
                            pasteText = Next(args, ref i);
                            break;
                        case "--sheet":
                            sheetSpec = Next(args, ref i);
                            break;
                        case "--col":
                            // 命令行是 1 基列号，内部统一用 0 基
                            colSpec = ParseInt(Next(args, ref i), "--col") - 1;
                            if (colSpec < -1)
                            {
                                Console.Error.WriteLine("--col 必须是大于 0 的列号。");
                                return 1;
                            }
                            break;
                        case "-c":
                        case "--count":
                            opt.Count = ParseInt(Next(args, ref i), "--count");
                            countSpecified = true;
                            break;
                        case "-t":
                        case "--timeout":
                            opt.TimeoutMs = ParseInt(Next(args, ref i), "--timeout");
                            break;
                        case "-j":
                        case "--concurrency":
                        case "--jobs":
                            opt.Concurrency = ParseInt(Next(args, ref i), "--concurrency");
                            concurrencySpecified = true;
                            break;
                        case "--ports":
                            opt.TcpPorts = ParsePorts(Next(args, ref i));
                            break;
                        case "--tcp-only":
                            opt.TcpOnly = true;
                            break;
                        case "--tcp-fallback":
                            opt.TcpFallback = true;
                            break;
                        case "--tcp-timeout":
                            opt.TcpTimeoutMs = ParseInt(Next(args, ref i), "--tcp-timeout");
                            break;
                        case "-o":
                        case "--output":
                        case "--out":
                            outputFile = Next(args, ref i);
                            break;
                        case "--only-fail":
                            onlyFail = true;
                            break;
                        case "--scan":
                            scanSpec = Next(args, ref i);
                            scanMode = true;
                            break;
                        case "--trace":
                            traceTarget = Next(args, ref i);
                            traceMode = true;
                            break;
                        case "--hops":
                            traceHops = ParseInt(Next(args, ref i), "--hops");
                            break;
                        case "--nic":
                            nicListMode = true;
                            break;
                        case "--arp":
                            arpSpec = Next(args, ref i);
                            arpMode = true;
                            break;
                        case "--sniff":
                            sniffMode = true;
                            sniffSeconds = 10;
                            if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                                sniffSeconds = ParseInt(args[++i], "--sniff");
                            break;
                        case "--adapter":
                            adapterName = Next(args, ref i);
                            break;
                        case "--yes":
                        case "-y":
                            assumeYes = true;
                            break;
                        case "--write-back":
                        case "--writeback":
                            writeBack = true;
                            break;
                        case "--no-header":
                            noHeader = true;
                            break;
                        case "--quiet":
                            quiet = true;
                            break;
                        case "-h":
                        case "--help":
                        case "/?":
                            showHelp = true;
                            break;
                        default:
                            if (a.StartsWith("-"))
                            {
                                Out.ErrorLine("未知参数: " + a);
                                PrintHelp();
                                return 1;
                            }
                            // 裸参数当作输入文件
                            if (inputFile == null) inputFile = a;
                            else
                            {
                                Out.ErrorLine("多余的参数: " + a);
                                return 1;
                            }
                            break;
                    }
                }
            }
            catch (ArgumentException ex)
            {
                Out.ErrorLine("参数错误: " + ex.Message);
                PrintHelp();
                return 1;
            }

            if (showHelp)
            {
                PrintHelp();
                return 0;
            }

            if (scanMode)
                return RunScan(scanSpec, opt, outputFile, quiet, concurrencySpecified, countSpecified);

            if (nicListMode)
                return RunNicList();

            if (traceMode)
                return RunTrace(traceTarget, traceHops);

            if (arpMode)
                return RunArp(arpSpec, opt, outputFile, assumeYes, adapterName);

            if (sniffMode)
                return RunSniff(outputFile, sniffSeconds, assumeYes, adapterName);

            if (inputFile == null && pasteText == null)
            {
                Out.ErrorLine("请指定输入文件（-i）或粘贴内容（-p）。");
                PrintHelp();
                return 1;
            }

            if (opt.Count < 1) opt.Count = 1;
            if (opt.TimeoutMs < 1) opt.TimeoutMs = 1;
            if (opt.Concurrency < 1) opt.Concurrency = 1;
            if (opt.TcpFallback && opt.TcpPorts.Length == 0)
            {
                Out.ErrorLine("--tcp-fallback 需要配合 --ports 使用。");
                return 1;
            }

            // ---- 载入清单 ----
            LoadedTargets loaded;
            var loadSw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (pasteText != null)
                {
                    loaded = IpListLoader.FromText(pasteText);
                }
                else if (inputFile == "-")
                {
                    loaded = IpListLoader.FromText(Console.In.ReadToEnd());
                    loaded.SourceName = "标准输入";
                }
                else
                {
                    if (!File.Exists(inputFile))
                    {
                        Out.ErrorLine("找不到输入文件: " + inputFile);
                        return 1;
                    }
                    loaded = IpListLoader.FromFile(inputFile, sheetSpec, colSpec);
                }
            }
            catch (Exception ex)
            {
                Out.ErrorLine("读取输入失败: " + ex.Message);
                return 1;
            }

            loadSw.Stop();

            // 未显式指定并发时，按目标数量自动放大并发。
            // 原因：Windows 的 ICMP 等待粒度是 500ms，不通的地址每个至少占 500ms，
            // 并发太小的话大列表会慢得离谱（2 万个不通地址，并发 50 要 200 秒，并发 300 只要 33 秒）。
            if (!concurrencySpecified && loaded.Count > 0)
            {
                int auto = loaded.Count / 4;
                if (auto < 50) auto = 50;
                if (auto > 300) auto = 300;
                opt.Concurrency = auto;
            }
            if (loaded.Count == 0)
            {
                Out.ErrorLine("没有解析到任何有效地址。");
                if (loaded.SheetScanInfo.Length > 0)
                    Out.ErrorLine("各工作表扫描到的地址数: " + loaded.SheetScanInfo);
                PrintLoadDiagnostics(loaded);
                return 1;
            }

            PrintHeader(loaded, opt, loadSw.ElapsedMilliseconds);

            // ---- 执行探测 ----
            var batch = new BatchResult();
            batch.Total = loaded.Count;
            var engine = new PingEngine();
            var cts = new CancellationTokenSource();
            Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                cts.Cancel();
                Out.WriteLine();
                Out.WriteLine("已中止。");
            };

            var sw = System.Diagnostics.Stopwatch.StartNew();
            int lastPercent = -1;
            object progressLock = new object();
            engine.Run(loaded.Addresses, opt, cts.Token,
                delegate(ProbeResultRow row)
                {
                    lock (batch)
                    {
                        batch.Rows.Add(row);
                        if (row.Success) batch.SuccessCount++;
                        else batch.FailCount++;
                    }
                },
                delegate(int done)
                {
                    if (quiet) return;
                    lock (progressLock)
                    {
                        int pct = loaded.Count == 0 ? 100 : (int)(done * 100L / loaded.Count);
                        if (pct == lastPercent || pct < lastPercent) return;
                        lastPercent = pct;
                        Out.Write("\r  进度: " + done + "/" + loaded.Count + " (" + pct + "%)   ");
                    }
                });
            sw.Stop();
            batch.ElapsedMs = sw.ElapsedMilliseconds;

            // 按输入顺序排序
            batch.Rows.Sort(delegate(ProbeResultRow a, ProbeResultRow b) { return a.Index.CompareTo(b.Index); });

            if (!quiet) Out.WriteLine();

            // ---- 输出结果表 ----
            if (!quiet) PrintTable(batch, loaded.Remarks);

            Out.WriteLine();
            Out.WriteLine("  " + ConsoleUtil.PadRight("目标总数", 12) + ": " + batch.Total);
            Out.WriteLine("  " + ConsoleUtil.PadRight("连通", 12) + ": " + batch.SuccessCount);
            Out.WriteLine("  " + ConsoleUtil.PadRight("失败", 12) + ": " + batch.FailCount);
            Out.WriteLine("  " + ConsoleUtil.PadRight("平均丢包率", 12) + ": " + batch.AvgLoss.ToString("0.#", CultureInfo.InvariantCulture) + " %");
            Out.WriteLine("  " + ConsoleUtil.PadRight("总耗时", 12) + ": " + (batch.ElapsedMs / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " 秒");

            if (loaded.SkippedInvalid > 0 || loaded.DuplicatesRemoved > 0 || loaded.ExpandedFromRanges > 0)
                PrintLoadDiagnostics(loaded);

            // ---- 回写到原表 ----
            if (writeBack)
            {
                if (string.IsNullOrEmpty(inputFile) || Path.GetExtension(inputFile).ToLowerInvariant() != ".xlsx")
                {
                    Out.ErrorLine("--write-back 只能用于 .xlsx 文件。");
                }
                else
                {
                    string wbErr;
                    WriteBackReport rep = WriteBack.ApplyToFile(inputFile, loaded.SheetName, batch, loaded, out wbErr);
                    if (rep == null)
                    {
                        Out.ErrorLine("回写失败: " + wbErr);
                        return 1;
                    }
                    Console.WriteLine();
                    Out.WriteLine("  已回写到原表: " + Path.GetFullPath(inputFile));
                    Out.WriteLine("  " + ConsoleUtil.PadRight("状态列", 12) + ": " + rep.ResultColumn + " 列");
                    Out.WriteLine("  " + ConsoleUtil.PadRight("延迟列", 12) + ": " + rep.LatencyColumn + " 列");
                    Out.WriteLine("  " + ConsoleUtil.PadRight("检测时间列", 12) + ": " + rep.TimeColumn + " 列");
                    Out.WriteLine("  " + ConsoleUtil.PadRight("检测时间", 12) + ": " + rep.Timestamp);
                    Out.WriteLine("  " + ConsoleUtil.PadRight("已写入行", 12) + ": " + rep.UpdatedRows);
                    if (rep.SkippedRows > 0)
                        Out.WriteLine("  " + ConsoleUtil.PadRight("无法对应行", 12) + ": " + rep.SkippedRows);
                    if (rep.BackupPath.Length > 0)
                        Out.WriteLine("  " + ConsoleUtil.PadRight("原文件备份", 12) + ": " + rep.BackupPath);
                }
            }

            // ---- 导出 ----
            if (!string.IsNullOrEmpty(outputFile))
            {
                try
                {
                    Exporter.Export(outputFile, batch, loaded.Remarks, onlyFail, noHeader);
                    Out.WriteLine();
                    Out.WriteLine("  结果已导出: " + Path.GetFullPath(outputFile));
                }
                catch (Exception ex)
                {
                    Out.ErrorLine("导出失败: " + ex.Message);
                    return 1;
                }
            }

            return 0;
        }

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length) throw new ArgumentException("参数 " + args[i] + " 缺少值。");
            i++;
            return args[i];
        }

        private static int ParseInt(string s, string name)
        {
            int v;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                throw new ArgumentException(name + " 需要是整数，收到: " + s);
            return v;
        }

        public static int[] ParsePortsPublic(string s)
        {
            return ParsePorts(s);
        }

        private static int[] ParsePorts(string s)
        {
            var list = new List<int>();
            string[] parts = s.Split(new char[] { ',', ';', ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                int v;
                if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < 1 || v > 65535)
                    throw new ArgumentException("端口号非法: " + parts[i]);
                list.Add(v);
            }
            return list.ToArray();
        }

        /// <summary>查看网卡配置</summary>
        private static int RunNicList()
        {
            List<NicInfo> nics = NicConfig.ReadAll();
            Out.WriteLine();
            Out.WriteLine("  网卡配置");
            Out.WriteLine("  " + new string('-', 72));
            for (int i = 0; i < nics.Count; i++)
            {
                NicInfo n = nics[i];
                Out.WriteLine("  " + n.Name + "   " + (n.IsWireless ? "无线" : "有线") +
                              "   " + (n.IsUp ? "已连接" : "未连接") + "   " + NicFormat.Speed(n.Speed));
                Out.WriteLine("      MAC    : " + n.Mac);
                Out.WriteLine("      获取方式: " + (n.DhcpEnabled ? "DHCP 自动获取" : "静态配置"));
                for (int k = 0; k < n.Ips.Count; k++)
                    Out.WriteLine("      IP     : " + n.Ips[k].Address + " / " + n.Ips[k].Mask +
                                  (n.Ips[k].IsApipa ? "   (自动私有地址)" : ""));
                Out.WriteLine("      网关   : " + (n.Gateway.Length > 0 ? n.Gateway : "(无)"));
                Out.WriteLine("      DNS    : " + (n.Dns.Count > 0 ? string.Join(", ", n.Dns.ToArray()) : "(无)") +
                              (n.DhcpDns ? "   [跟随DHCP]" : ""));
                Out.WriteLine();
            }
            Out.WriteLine("  提示：修改网卡配置需要在图形界面的【网卡配置】页签操作（会自动请求管理员权限）。");
            Out.WriteLine();
            return 0;
        }

        /// <summary>路由追踪模式</summary>
        private static int RunTrace(string target, int hops)
        {
            Out.WriteLine();
            Out.WriteLine("  路由追踪");
            Out.WriteLine("  " + new string('-', 52));
            Out.WriteLine("  " + ConsoleUtil.PadRight("目标", 12) + ": " + target);
            Out.WriteLine("  " + ConsoleUtil.PadRight("最大跳数", 12) + ": " + hops);
            Out.WriteLine();

            TraceResult res = Traceroute.Run(target, hops, 1500, delegate(string m) { Out.WriteLine("  " + m); });
            if (res.Error.Length > 0) { Out.ErrorLine(res.Error); return 1; }

            Out.WriteLine("  " + ConsoleUtil.PadRight("跃点", 6) + ConsoleUtil.PadRight("节点IP", 18) +
                          ConsoleUtil.PadLeft("延迟(ms)", 12) + "  说明");
            Out.WriteLine("  " + new string('-', 52));
            for (int i = 0; i < res.Hops.Count; i++)
            {
                TraceHop h = res.Hops[i];
                Out.WriteLine("  " + ConsoleUtil.PadRight(h.Index.ToString(), 6) +
                              ConsoleUtil.PadRight(h.Ip.Length > 0 ? h.Ip : "-", 18) +
                              ConsoleUtil.PadLeft(h.Rtt, 12) + "  " + h.Note);
            }
            Out.WriteLine();
            Out.WriteLine("  " + ConsoleUtil.PadRight("共", 12) + ": " + res.Hops.Count + " 跳" +
                          (res.Finished ? "（已完成）" : "（超时中断，已显示部分结果）"));
            return 0;
        }

        /// <summary>ARP 扫描前的警告（命令行与界面共用同一份文案）</summary>
        public static void PrintArpWarning()
        {
            Out.WriteLine();
            Out.WriteLine("  ★★★ 警告：ARP 扫描会向局域网广播大量 ARP 请求 ★★★");
            Out.WriteLine("  1) ARP 只能在「与本机同一网段（二层直连）」内生效，跨网段扫不到任何结果。");
            Out.WriteLine("  2) 扫描期间会产生明显的广播流量，可能被交换机、IDS/IPS 记录或告警。");
            Out.WriteLine("  3) 请确认你对所扫描的网段有合法的扫描授权。");
            Out.WriteLine("  4) 建议先扫一个小网段（如 /29、/30）验证效果，再扩大范围。");
            Out.WriteLine();
        }

        /// <summary>ARP 扫描模式</summary>
        private static int RunArp(string spec, PingOptions opt, string outputFile, bool assumeYes, string adapterName)
        {
            string err;
            List<string> targets = ScanRunner.BuildTargets(spec, out err);
            if (err != null) { Out.ErrorLine(err); return 1; }
            if (targets.Count == 0) { Out.ErrorLine("没有解析出任何有效地址。"); return 1; }

            PrintArpWarning();

            // 指定网卡时，用它的 IPv4 作为 ARP 源地址（即"用哪张网卡发"）
            string srcIp = null;
            string adapter = adapterName;
            if (!string.IsNullOrEmpty(adapter))
            {
                srcIp = Sniffer.GetAdapterIPv4(adapter);
                if (srcIp == null)
                {
                    Out.ErrorLine("网卡 " + adapter + " 没有 IPv4 地址，无法用它做 ARP 扫描。");
                    return 1;
                }
                Out.WriteLine("  指定网卡   : " + adapter + "  地址 " + srcIp);
            }

            // 前提检查：本机是否有同网段的地址
            string local = ArpScanner.FindLocalAddressFor(targets[0], adapter);
            if (local == null)
            {
                Out.ErrorLine("无法进行 ARP 扫描：本机没有与 " + targets[0] + " 同网段的 IP 地址。");
                Out.ErrorLine("ARP 只能在同一网段内生效。请先给网卡加一个同网段的地址，例如：");
                Out.ErrorLine("    netsh interface ip add address \"以太网\" 192.168.1.140 255.255.255.0");
                return 1;
            }

            if (!assumeYes)
            {
                if (!ConfirmInteractive("确认开始 ARP 扫描 " + spec + " 吗？(Y/N) ")) return 1;
            }

            int concurrency = opt.Concurrency;
            if (concurrency < 1) concurrency = 1;
            if (concurrency > 200) concurrency = 200;

            Out.WriteLine("  " + ConsoleUtil.PadRight("扫描范围", 12) + ": " + spec);
            Out.WriteLine("  " + ConsoleUtil.PadRight("地址数量", 12) + ": " + targets.Count);
            Out.WriteLine("  " + ConsoleUtil.PadRight("本机同段地址", 12) + ": " + local);
            Out.WriteLine("  " + ConsoleUtil.PadRight("并发数", 12) + ": " + concurrency);
            Out.WriteLine("  " + ConsoleUtil.PadRight("预计耗时", 12) + ": 约 " + ArpScanner.FormatDuration(ArpScanner.EstimateSeconds(targets.Count))
                + "（ARP 解析是串行的，约每秒 " + (int)ArpScanner.AddressesPerSecond + " 个地址）");
            if (targets.Count > 1024)
                Out.WriteLine("  注意：地址数量较大，ARP 扫描会很慢且广播流量持续，建议分批扫描。");
            Out.WriteLine();

            var cts = new CancellationTokenSource();
            Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                cts.Cancel();
            };

            int lastPercent = -1;
            object plock = new object();
            List<ArpEntry> entries = ArpScanner.Scan(targets, concurrency, cts.Token,
                delegate(int done)
                {
                    lock (plock)
                    {
                        int pct = targets.Count == 0 ? 100 : (int)(done * 100L / targets.Count);
                        if (pct == lastPercent || pct < lastPercent) return;
                        lastPercent = pct;
                        Out.Write("\r  进度: " + done + "/" + targets.Count + " (" + pct + "%)   ");
                    }
                });
            Out.WriteLine();

            Out.WriteLine("  " + ConsoleUtil.PadRight("序号", 6) + ConsoleUtil.PadRight("IP地址", 18) +
                          ConsoleUtil.PadRight("MAC地址", 20) + "厂商");
            Out.WriteLine("  " + new string('-', 62));
            for (int i = 0; i < entries.Count; i++)
            {
                Out.WriteLine("  " + ConsoleUtil.PadRight((i + 1).ToString(), 6) +
                              ConsoleUtil.PadRight(entries[i].Ip, 18) +
                              ConsoleUtil.PadRight(entries[i].Mac, 20) + entries[i].Vendor);
            }
            Out.WriteLine();
            Out.WriteLine("  " + ConsoleUtil.PadRight("发现设备", 12) + ": " + entries.Count);

            if (!string.IsNullOrEmpty(outputFile))
            {
                try
                {
                    Exporter.ExportArp(outputFile, entries);
                    Out.WriteLine();
                    Out.WriteLine("  结果已导出: " + Path.GetFullPath(outputFile));
                }
                catch (Exception ex)
                {
                    Out.ErrorLine("导出失败: " + ex.Message);
                    return 1;
                }
            }
            return 0;
        }

        /// <summary>被动嗅探模式</summary>
        private static int RunSniff(string outputFile, int seconds, bool assumeYes, string adapterName)
        {
            if (!Sniffer.IsElevated())
            {
                Out.ErrorLine("抓包需要管理员权限：请右键以管理员身份运行 cmd，再执行本命令。");
                return 1;
            }

            List<string> adapters = Sniffer.ListAdapters();
            if (adapters.Count == 0) { Out.ErrorLine("没有找到可用的网卡。"); return 1; }

            Out.WriteLine();
            Out.WriteLine("  被动嗅探");
            Out.WriteLine("  " + new string('-', 52));
            Out.WriteLine("  可选网卡:");
            for (int i = 0; i < adapters.Count; i++)
                Out.WriteLine("    " + (i + 1) + ") " + adapters[i] + "   MAC=" + Sniffer.GetAdapterMac(adapters[i]));
            Out.WriteLine("  " + ConsoleUtil.PadRight("抓包时长", 12) + ": " + seconds + " 秒");
            Out.WriteLine();

            if (!assumeYes)
            {
                if (!ConfirmInteractive("确认开始抓包 " + seconds + " 秒吗？(Y/N) ")) return 1;
            }

            string adapter = adapters[0];
            if (!string.IsNullOrEmpty(adapterName))
            {
                bool found = false;
                for (int i = 0; i < adapters.Count; i++)
                    if (string.Equals(adapters[i], adapterName, StringComparison.OrdinalIgnoreCase)) { adapter = adapters[i]; found = true; break; }
                if (!found)
                {
                    Out.ErrorLine("找不到网卡: " + adapterName);
                    return 1;
                }
            }
            SniffResult res = Sniffer.Capture(adapter, seconds, delegate(string msg) { Out.WriteLine("  " + msg); });

            if (res.Note.Length > 0) { Out.ErrorLine(res.Note); return 1; }

            Out.WriteLine();
            Out.WriteLine("  " + ConsoleUtil.PadRight("网卡", 12) + ": " + res.AdapterName);
            Out.WriteLine("  " + ConsoleUtil.PadRight("抓到包数", 12) + ": " + res.TotalPackets);
            Out.WriteLine();
            Out.WriteLine("  " + ConsoleUtil.PadRight("源MAC", 20) + ConsoleUtil.PadRight("目的MAC", 20) +
                          ConsoleUtil.PadRight("源IP", 17) + ConsoleUtil.PadRight("目的IP", 17) +
                          ConsoleUtil.PadRight("协议", 10) + ConsoleUtil.PadRight("包数", 8) + "字节");
            Out.WriteLine("  " + new string('-', 90));
            for (int i = 0; i < res.Flows.Count; i++)
            {
                SniffFlow f = res.Flows[i];
                Out.WriteLine("  " + ConsoleUtil.PadRight(f.SrcMac, 20) +
                              ConsoleUtil.PadRight(f.DstMac, 20) +
                              ConsoleUtil.PadRight(f.SrcIp, 17) +
                              ConsoleUtil.PadRight(f.DstIp, 17) +
                              ConsoleUtil.PadRight(f.Proto, 10) +
                              ConsoleUtil.PadRight(f.Count.ToString(), 8) + f.Bytes);
            }

            if (!string.IsNullOrEmpty(outputFile))
            {
                try
                {
                    Exporter.ExportSniff(outputFile, res.Flows);
                    Out.WriteLine();
                    Out.WriteLine("  结果已导出: " + Path.GetFullPath(outputFile));
                }
                catch (Exception ex)
                {
                    Out.ErrorLine("导出失败: " + ex.Message);
                    return 1;
                }
            }
            return 0;
        }

        /// <summary>交互式确认（输入被重定向时按"否"处理）</summary>
        private static bool ConfirmInteractive(string prompt)
        {
            try
            {
                if (Console.IsInputRedirected) return false;
                Out.Write("  " + prompt);
                string line = Console.ReadLine();
                if (line == null) return false;
                line = line.Trim();
                return line.Length == 0 || line.Equals("y", StringComparison.OrdinalIgnoreCase) ||
                       line.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                       line == "是" || line == "Y";
            }
            catch
            {
                return false;
            }
        }

        /// <summary>网段扫描模式</summary>
        private static int RunScan(string spec, PingOptions opt, string outputFile, bool quiet,
                                   bool concurrencySpecified, bool countSpecified)
        {
            string err;
            List<string> targets = ScanRunner.BuildTargets(spec, out err);
            if (err != null) { Out.ErrorLine(err); return 1; }
            if (targets.Count == 0) { Out.ErrorLine("没有解析出任何有效地址。"); return 1; }

            // 扫描只关心"通不通"，默认发 1 个包
            if (!countSpecified) opt.Count = 1;

            // 并发按地址数自动放大（上限 300，避免太猛触发网络侧限速）
            if (!concurrencySpecified)
            {
                int auto = targets.Count / 4;
                if (auto < 50) auto = 50;
                if (auto > 300) auto = 300;
                opt.Concurrency = auto;
            }

            Out.WriteLine();
            Out.WriteLine("  网段扫描");
            Out.WriteLine("  " + new string('-', 52));
            Out.WriteLine("  " + ConsoleUtil.PadRight("扫描范围", 12) + ": " + spec);
            Out.WriteLine("  " + ConsoleUtil.PadRight("地址数量", 12) + ": " + targets.Count);
            Out.WriteLine("  " + ConsoleUtil.PadRight("每地址发包", 12) + ": " + opt.Count);
            Out.WriteLine("  " + ConsoleUtil.PadRight("超时", 12) + ": " + opt.TimeoutMs + " ms");
            Out.WriteLine("  " + ConsoleUtil.PadRight("并发数", 12) + ": " + opt.Concurrency);
            Out.WriteLine();

            var cts = new CancellationTokenSource();
            Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                cts.Cancel();
                Out.WriteLine();
                Out.WriteLine("  已中止。");
            };

            int lastPercent = -1;
            object plock = new object();
            ScanResult res = ScanRunner.Run(targets, opt, cts.Token,
                delegate(int done)
                {
                    if (quiet) return;
                    lock (plock)
                    {
                        int pct = targets.Count == 0 ? 100 : (int)(done * 100L / targets.Count);
                        if (pct == lastPercent || pct < lastPercent) return;
                        lastPercent = pct;
                        Out.Write("\r  进度: " + done + "/" + targets.Count + " (" + pct + "%)   ");
                    }
                },
                null);
            if (!quiet) Out.WriteLine();

            if (!quiet && res.Live.Count > 0)
            {
                Out.WriteLine("  " + ConsoleUtil.PadRight("序号", 6) + ConsoleUtil.PadRight("IP地址", 18) + ConsoleUtil.PadLeft("响应时间(ms)", 14));
                Out.WriteLine("  " + new string('-', 40));
                for (int i = 0; i < res.Live.Count; i++)
                {
                    ProbeResultRow r = res.Live[i];
                    Out.WriteLine("  " + ConsoleUtil.PadRight(r.Index.ToString(CultureInfo.InvariantCulture), 6) +
                                  ConsoleUtil.PadRight(r.Address, 18) +
                                  ConsoleUtil.PadLeft(r.AvgMs >= 0 ? r.AvgMs.ToString("0", CultureInfo.InvariantCulture) : "-", 14));
                }
                Out.WriteLine();
            }

            Out.WriteLine("  " + ConsoleUtil.PadRight("扫描地址数", 12) + ": " + res.Scanned);
            Out.WriteLine("  " + ConsoleUtil.PadRight("发现在线", 12) + ": " + res.LiveCount);
            Out.WriteLine("  " + ConsoleUtil.PadRight("总耗时", 12) + ": " + (res.ElapsedMs / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " 秒");
            if (res.Cancelled) Out.WriteLine("  （已中止，以上为部分结果）");

            if (!string.IsNullOrEmpty(outputFile))
            {
                try
                {
                    Exporter.ExportScan(outputFile, res.Live);
                    Out.WriteLine();
                    Out.WriteLine("  扫描结果已导出: " + Path.GetFullPath(outputFile));
                }
                catch (Exception ex)
                {
                    Out.ErrorLine("导出失败: " + ex.Message);
                    return 1;
                }
            }
            return 0;
        }

        private static void PrintHeader(LoadedTargets loaded, PingOptions opt, long loadMs)
        {
            Out.WriteLine();
            Out.WriteLine("  Ping 批量检测工具");
            Out.WriteLine("  " + new string('-', 52));
            ConsoleUtil.WriteKV("数据来源", loaded.SourceName +
                (loaded.SheetName.Length > 0 ? " / 工作表: " + loaded.SheetName + (loaded.SheetAutoSelected ? "（自动选择）" : "") : ""));
            if (loaded.ColumnIndex >= 0)
                ConsoleUtil.WriteKV("IP 所在列", loaded.ColumnName + " 列");
            ConsoleUtil.WriteKV("目标数量", loaded.Count.ToString(CultureInfo.InvariantCulture) +
                (loaded.DuplicatesRemoved > 0 ? "（已去重 " + loaded.DuplicatesRemoved + " 条）" : ""));
            ConsoleUtil.WriteKV("发包次数", opt.Count.ToString(CultureInfo.InvariantCulture));
            int effectiveTimeout = Math.Max(500, opt.TimeoutMs);
            ConsoleUtil.WriteKV("超时", opt.TimeoutMs.ToString(CultureInfo.InvariantCulture) + " ms" +
                (effectiveTimeout != opt.TimeoutMs ? "（系统实际按 " + effectiveTimeout + " ms 计）" : ""));
            ConsoleUtil.WriteKV("并发数", opt.Concurrency.ToString(CultureInfo.InvariantCulture));
            ConsoleUtil.WriteKV("读取耗时", (loadMs / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " 秒");
            if (opt.TcpOnly) ConsoleUtil.WriteKV("探测方式", "TCP 端口 " + string.Join(",", opt.TcpPorts));
            else if (opt.TcpFallback) ConsoleUtil.WriteKV("探测方式", "ICMP，失败回退 TCP 端口 " + string.Join(",", opt.TcpPorts));
            Out.WriteLine();
        }

        private static void PrintLoadDiagnostics(LoadedTargets loaded)
        {
            if (loaded.SkippedInvalid > 0)
                Out.WriteLine("  跳过无效行: " + loaded.SkippedInvalid);
            if (loaded.DuplicatesRemoved > 0)
                Out.WriteLine("  去重条数: " + loaded.DuplicatesRemoved);
            if (loaded.ExpandedFromRanges > 0)
                Out.WriteLine("  从网段/范围展开: " + loaded.ExpandedFromRanges);
            int n = 0;
            for (int i = 0; i < loaded.Warnings.Count && n < 8; i++, n++)
                Out.WriteLine("  ! " + loaded.Warnings[i]);
        }

        private static void PrintTable(BatchResult batch, IList<string> remarks)
        {
            Out.WriteLine("  " + ConsoleUtil.PadRight("序号", 6) +
                              ConsoleUtil.PadRight("IP地址", 18) +
                              ConsoleUtil.PadRight("结果", 10) +
                              ConsoleUtil.PadLeft("最小", 8) +
                              ConsoleUtil.PadLeft("平均", 9) +
                              ConsoleUtil.PadLeft("最大", 8) +
                              ConsoleUtil.PadLeft("丢包%", 9) +
                              "  " + "备注");
            Out.WriteLine("  " + new string('-', 78));

            for (int i = 0; i < batch.Rows.Count; i++)
            {
                ProbeResultRow r = batch.Rows[i];
                string addr = ConsoleUtil.Truncate(r.Address, 16);
                string remark = r.Detail;
                if (remarks != null && r.Index >= 1 && r.Index <= remarks.Count && remarks[r.Index - 1].Length > 0)
                    remark = remark.Length > 0 ? remark + " / " + remarks[r.Index - 1] : remarks[r.Index - 1];
                remark = ConsoleUtil.Truncate(remark, 40);
                Out.WriteLine("  " + ConsoleUtil.PadRight(r.Index.ToString(CultureInfo.InvariantCulture), 6) +
                                  ConsoleUtil.PadRight(addr, 18) +
                                  ConsoleUtil.PadRight(r.Success ? r.StatusText : "✘ " + r.StatusText, 10) +
                                  ConsoleUtil.PadLeft(r.MinMsText, 8) +
                                  ConsoleUtil.PadLeft(r.AvgMsText, 9) +
                                  ConsoleUtil.PadLeft(r.MaxMsText, 8) +
                                  ConsoleUtil.PadLeft(r.LossText, 9) +
                                  "  " + remark);
            }
        }

        public static void PrintHelp()
        {
            Out.WriteLine();
            Out.WriteLine("  Ping 批量检测工具  (PingTool.exe)");
            Out.WriteLine("  " + new string('-', 52));
            Out.WriteLine("  用法:");
            Out.WriteLine("    PingTool.exe -i <文件> [选项]");
            Out.WriteLine("    PingTool.exe -p \"<IP列表>\" [选项]");
            Out.WriteLine("    PingTool.exe -i -            从标准输入读取");
            Out.WriteLine("    PingTool.exe --scan 192.168.1.0/24   扫描网段，找出在线设备");
            Out.WriteLine("    PingTool.exe --trace 114.114.114.114    路由追踪");
            Out.WriteLine("    PingTool.exe --arp <网段>    ARP 扫描（同网段专用，能发现禁 ping 的设备）");
            Out.WriteLine("    PingTool.exe --sniff 30     被动嗅探 30 秒，看线上在发什么");
            Out.WriteLine("    PingTool.exe                  直接打开图形界面");
            Out.WriteLine();
            Out.WriteLine("  输入:");
            Out.WriteLine("        --scan <网段>    扫描网段找在线设备，如 192.168.1.0/24、192.168.1.1-50；不写掩码按 /24 处理，多个用逗号分隔");
            Out.WriteLine("        --nic              查看所有网卡的 IP/网关/DNS 配置");
            Out.WriteLine("        --trace <地址>    路由追踪，看数据包经过哪些路由器");
            Out.WriteLine("        --hops <n>        路由追踪的最大跳数，默认 20");
            Out.WriteLine("        --arp <网段>     ARP 扫描（同一网段专用，能发现禁 ping 的设备，会先给出警告）");
            Out.WriteLine("        --sniff [秒]     被动嗅探，看线上在发什么（需管理员权限，默认 10 秒）");
            Out.WriteLine("        --adapter <名称> 指定使用的网卡（ARP 扫描用它当源地址，嗅探用它抓包）");
            Out.WriteLine("        -y, --yes        跳过交互确认（用于脚本）");
            Out.WriteLine("    -i, --input <文件>    IP 列表文件 (.xlsx / .csv / .txt)");
            Out.WriteLine("    -p, --paste <文本>    直接粘贴 IP 列表，逗号或换行分隔");
            Out.WriteLine("        --sheet <名称|序号>  指定 xlsx 工作表，默认第 1 个");
            Out.WriteLine("        --col <列号>     指定 IP 所在列（1 基），默认自动识别");
            Out.WriteLine();
            Out.WriteLine("  探测:");
            Out.WriteLine("    -c, --count <n>       每目标发包次数，默认 4");
            Out.WriteLine("    -t, --timeout <ms>    单次超时毫秒，默认 1000");
            Out.WriteLine("    -j, --concurrency <n> 并发线程数，默认 50");
            Out.WriteLine("        --ports <端口>    TCP 端口列表，如 80,443,22");
            Out.WriteLine("        --tcp-only        只做 TCP 端口探测");
            Out.WriteLine("        --tcp-fallback    ICMP 失败后回退 TCP 探测");
            Out.WriteLine("        --tcp-timeout <ms> TCP 连接超时，默认 2000");
            Out.WriteLine();
            Out.WriteLine("  输出:");
            Out.WriteLine("    -o, --output <文件>   导出结果 (.csv / .xlsx)");
            Out.WriteLine("        --only-fail       只导出失败项");
            Out.WriteLine("        --write-back      把结果回写到原 xlsx 工作表（自动备份原文件）");
            Out.WriteLine("        --no-header       导出文件不带表头");
            Out.WriteLine("        --quiet           不打印逐条结果");
            Out.WriteLine("    -h, --help            显示本帮助");
            Out.WriteLine();
            Out.WriteLine("  示例:");
            Out.WriteLine("    PingTool.exe -i 服务器.xlsx --col 2 -c 10 -t 1500 -o 结果.csv");
            Out.WriteLine("    PingTool.exe -p \"192.168.1.1,10.0.0.1\" -c 4");
            Out.WriteLine("    PingTool.exe -i 列表.txt --ports 80,443 --tcp-fallback -o 结果.xlsx");
            Out.WriteLine();
        }
    }
}
