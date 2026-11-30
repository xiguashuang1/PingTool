using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace PingTool
{
    /// <summary>一次扫描的结果</summary>
    public class ScanResult
    {
        /// <summary>只包含"在线"的地址</summary>
        public List<ProbeResultRow> Live = new List<ProbeResultRow>();

        public int Scanned;          // 实际扫描的地址数
        public int LiveCount;
        public long ElapsedMs;
        public string Spec = "";
        public bool Cancelled;
    }

    /// <summary>
    /// 网段扫描：把网段/范围展开成地址列表，逐个 ping，只汇总有回应的。
    /// </summary>
    public static class ScanRunner
    {
        /// <summary>把 "192.0.2.0/24,198.51.100.1-50" 这样的规格展开成地址列表</summary>
        public static List<string> BuildTargets(string spec, out string error)
        {
            error = null;
            var list = new List<string>();
            if (string.IsNullOrEmpty(spec)) { error = "请填写要扫描的网段"; return list; }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] parts = spec.Split(new char[] { ',', ';', ' ', '\t', '\n', '\r', '，', '；' },
                StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length == 0) continue;

                // 没写掩码位数时的默认规则：
                //   192.168.1.0   → 192.168.1.0/24（末位为 0 视为网段）
                //   192.168.1     → 192.168.1.0/24（三段写法）
                //   192.168.1.10  → 单个主机（末位不为 0）
                p = ApplyDefaultMask(p);

                List<string> expanded;
                string err;
                if (TryExpandCidr(p, out expanded, out err))
                {
                    if (err != null) { error = err; return list; }
                }
                else
                {
                    expanded = TextParser.Expand(p, out err);
                    if (err != null)
                    {
                        error = "网段格式错误: " + p + " (" + err + ")";
                        return list;
                    }
                }
                for (int k = 0; k < expanded.Count; k++)
                {
                    if (TextParser.IsValidIp(expanded[k])) seen.Add(expanded[k]);
                }
            }

            if (seen.Count == 0) { error = "没有解析出任何有效地址"; return list; }

            list.AddRange(seen);
            list.Sort(CompareIp);
            return list;
        }

        /// <summary>补默认掩码：末位为 0 的地址按 /24 处理，三段写法补成 .0/24</summary>
        private static string ApplyDefaultMask(string p)
        {
            if (p.IndexOf('/') >= 0) return p;
            string[] parts = p.Split('.');
            if (parts.Length == 3 && IsAllDigits(parts[0]) && IsAllDigits(parts[1]) && IsAllDigits(parts[2]))
                return p + ".0/24";
            if (parts.Length == 4 && IsAllDigits(parts[0]) && IsAllDigits(parts[1]) &&
                IsAllDigits(parts[2]) && IsAllDigits(parts[3]) && parts[3] == "0")
                return p + "/24";
            return p;
        }

        private static bool IsAllDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
                if (s[i] < '0' || s[i] > '9') return false;
            return true;
        }

        /// <summary>单个网段最多展开的地址数（防止误输入拖垮机器）</summary>
        public const long MaxScanAddresses = 65536;

        /// <summary>
        /// 展开 CIDR。返回 false 表示这个片段不是 CIDR（交给别处处理）。
        /// 会去掉网络号和广播地址（前缀 ≤ 30 时）。
        /// </summary>
        private static bool TryExpandCidr(string p, out List<string> list, out string error)
        {
            list = null;
            error = null;
            int slash = p.IndexOf('/');
            if (slash <= 0) return false;

            string ipPart = p.Substring(0, slash).Trim();
            string maskPart = p.Substring(slash + 1).Trim();

            byte[] b;
            int prefix;
            if (!TextParser.TryParseIPv4Bytes(ipPart, out b))
            {
                error = "网段地址非法: " + p;
                return true;
            }
            if (!int.TryParse(maskPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out prefix) || prefix < 0 || prefix > 32)
            {
                error = "掩码位数非法: " + p + "（应为 0-32）";
                return true;
            }

            ulong baseAddr = TextParser.ToUInt64(b);
            ulong mask = prefix == 0 ? 0UL : (0xFFFFFFFFUL << (32 - prefix));
            ulong start = baseAddr & mask;
            ulong count = 1UL << (32 - prefix);

            if (count > MaxScanAddresses)
            {
                error = "网段过大（" + count + " 个地址，单次上限 " + MaxScanAddresses + "）：" + p + "，请拆成多个网段";
                return true;
            }

            ulong from = 0, to = count - 1;
            if (prefix <= 30) { from = 1; to = count - 2; }   // 去掉网络号与广播地址

            list = new List<string>();
            for (ulong i = from; i <= to; i++) list.Add(TextParser.FromUInt64(start + i));
            return true;
        }

        /// <summary>按 IP 数值排序（不是字符串排序）</summary>
        private static int CompareIp(string a, string b)
        {
            byte[] ba, bb;
            if (!TextParser.TryParseIPv4Bytes(a, out ba) || !TextParser.TryParseIPv4Bytes(b, out bb))
                return string.CompareOrdinal(a, b);
            for (int i = 0; i < 4; i++)
            {
                if (ba[i] != bb[i]) return ba[i] < bb[i] ? -1 : 1;
            }
            return 0;
        }

        /// <summary>执行扫描</summary>
        public static ScanResult Run(IList<string> targets, PingOptions opt, CancellationToken token,
                                      Action<int> onProgress, Action<ProbeResultRow> onRow)
        {
            var res = new ScanResult();
            res.Scanned = targets.Count;
            if (targets.Count == 0) return res;

            var engine = new PingEngine();
            var sw = System.Diagnostics.Stopwatch.StartNew();

            engine.Run(targets, opt, token,
                delegate(ProbeResultRow row)
                {
                    // 只保留有回应的（在线设备）
                    if (row.Received > 0)
                    {
                        lock (res.Live) { res.Live.Add(row); }
                    }
                    if (onRow != null) onRow(row);
                },
                onProgress);

            sw.Stop();
            res.ElapsedMs = sw.ElapsedMilliseconds;
            res.LiveCount = res.Live.Count;
            res.Cancelled = token.IsCancellationRequested;

            // 按 IP 排序，便于阅读
            res.Live.Sort(delegate(ProbeResultRow a, ProbeResultRow b) { return CompareIp(a.Address, b.Address); });
            for (int i = 0; i < res.Live.Count; i++) res.Live[i].Index = i + 1;
            return res;
        }
    }
}
