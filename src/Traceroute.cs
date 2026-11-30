using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace PingTool
{
    /// <summary>路由追踪的一跳</summary>
    public class TraceHop
    {
        public int Index;
        public string Ip = "";      // 节点 IP（空 = 该跳无回应）
        public string Rtt = "-";   // 延迟
        public string Note = "";    // 说明（超时 / 到达目标 …）
    }

    /// <summary>一次路由追踪的结果</summary>
    public class TraceResult
    {
        public string Target = "";
        public List<TraceHop> Hops = new List<TraceHop>();
        public string Error = "";
        public bool Finished;
    }

    /// <summary>
    /// 路由追踪：调用系统自带的 tracert（Windows 内置，无需安装任何东西）。
    /// 输出按"提取 IP / 提取毫秒数"来解析，因此中英文系统都能用。
    /// 注意：tracert 的源地址由系统路由表决定，和网卡选择无关。
    /// </summary>
    public static class Traceroute
    {
        private static readonly Regex RxIndex = new Regex(@"^\s*(\d{1,3})\s", RegexOptions.Compiled);
        private static readonly Regex RxIp = new Regex(@"\b(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})\b", RegexOptions.Compiled);
        // 中文系统输出的是"毫秒"，英文是"ms"，两种都要认
        private static readonly Regex RxMs = new Regex(@"(\d{1,6})\s*(?:ms|毫秒)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>当前正在跑的 tracert 进程（供外部中止）</summary>
        private static Process _running;

        /// <summary>中止当前正在进行的路由追踪</summary>
        public static void Kill()
        {
            try
            {
                Process p = _running;
                if (p != null) p.Kill();
            }
            catch { }
        }

        /// <summary>执行一次路由追踪</summary>
        public static TraceResult Run(string target, int maxHops, int timeoutMs, Action<string> log)
        {
            var res = new TraceResult();
            res.Target = target;

            if (string.IsNullOrEmpty(target))
            {
                res.Error = "请填写要追踪的目标地址。";
                return res;
            }
            if (maxHops < 1) maxHops = 1;
            if (maxHops > 64) maxHops = 64;
            if (timeoutMs < 100) timeoutMs = 100;
            if (timeoutMs > 60000) timeoutMs = 60000;

            string args = "-d -h " + maxHops + " -w " + timeoutMs + " " + target;
            if (log != null) log("执行 tracert " + args);

            Process proc = null;
            var output = new StringBuilder();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("tracert.exe", args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                // tracert 的输出用系统 ANSI 代码页，中文系统是 GBK
                psi.StandardOutputEncoding = Encoding.Default;
                psi.StandardErrorEncoding = Encoding.Default;

                proc = Process.Start(psi);
                _running = proc;
                if (proc == null)
                {
                    res.Error = "无法启动 tracert（系统里找不到该命令）";
                    return res;
                }

                // 最多等 maxHops*3*timeout 的一半时间，超时就 kill 掉并使用已有输出。
                // 注意：必须先把输出放到另一个线程里读，否则 ReadToEnd 会一直阻塞，
                // 超时 kill 的逻辑就永远不会执行（目标不响应时会一直挂着）。
                int budget = maxHops * 3 * timeoutMs / 3 + 4000;

                var reader = new Thread(delegate()
                {
                    try { output.Append(proc.StandardOutput.ReadToEnd()); } catch { }
                });
                reader.IsBackground = true;
                reader.Start();

                if (!proc.WaitForExit(budget))
                {
                    try { proc.Kill(); } catch { }
                    res.Finished = false;
                }
                else
                {
                    res.Finished = true;
                }
                reader.Join(3000);
            }
            catch (Exception ex)
            {
                res.Error = "路由追踪失败: " + ex.Message;
                return res;
            }
            finally
            {
                _running = null;
                if (proc != null) { try { proc.Dispose(); } catch { } }
            }

            Parse(output.ToString(), target, res);
            return res;
        }

        /// <summary>解析 tracert 输出（中英文通用：只认 IP、毫秒数、"*"）</summary>
        public static void Parse(string text, string target, TraceResult res)
        {
            string[] lines = (text ?? "").Split(new string[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line == null) continue;
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;

                Match mi = RxIndex.Match(line);
                if (!mi.Success) continue;   // 表头之类的行，跳过

                int idx;
                if (!int.TryParse(mi.Groups[1].Value, out idx)) continue;

                var hop = new TraceHop();
                hop.Index = idx;

                MatchCollection ips = RxIp.Matches(line);
                if (ips.Count > 0)
                {
                    hop.Ip = ips[0].Groups[1].Value;
                    MatchCollection ms = RxMs.Matches(line);
                    if (ms.Count > 0)
                    {
                        // 三个探测取最小值，最直观
                        long min = long.MaxValue;
                        for (int k = 0; k < ms.Count; k++)
                        {
                            long v;
                            if (long.TryParse(ms[k].Groups[1].Value, out v) && v < min) min = v;
                        }
                        if (min != long.MaxValue) hop.Rtt = min.ToString();
                    }
                    if (hop.Ip == target) hop.Note = "到达目标";
                }
                else
                {
                    // 该跳无回应（显示为 * 的行）
                    hop.Note = "无回应（超时）";
                }

                res.Hops.Add(hop);
            }
        }
    }
}
