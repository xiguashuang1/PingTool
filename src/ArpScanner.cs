using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;

namespace PingTool
{
    /// <summary>一条 ARP 解析结果</summary>
    public class ArpEntry
    {
        public string Ip = "";
        public string Mac = "";
        public string Oui = "";      // MAC 前 3 字节
        public string Vendor = "";   // 常见厂商（内置少量，未收录则为空）
    }

    /// <summary>
    /// ARP 扫描。
    /// 原理：用 Windows 的 SendARP（iphlpapi）逐个解析网段内地址的 MAC 地址。
    /// 特点：
    ///   · 不依赖对方回应 ICMP —— 禁 ping 的设备照样能扫出来
    ///   · 不需要管理员权限
    ///   · 只能扫"本机同一网段"（二层直连），跨网段无效
    /// </summary>
    public static class ArpScanner
    {
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int SendARP(uint destIP, uint srcIP, byte[] pMacAddr, ref uint phyAddrLen);

        /// <summary>解析单个地址的 MAC，失败返回 false</summary>
        public static bool TryResolve(string ip, out string mac)
        {
            return TryResolve(ip, null, out mac);
        }

        /// <summary>
        /// 解析单个地址的 MAC。
        /// srcIp 非空时指定源地址（等于"指定用哪张网卡发"， ARP 会走那张网卡）；
        /// 为空则由系统按路由表自动选源地址。
        /// </summary>
        public static bool TryResolve(string ip, string srcIp, out string mac)
        {
            mac = "";
            try
            {
                byte[] buf = new byte[6];
                uint len = 6;
                uint dest = BitConverter.ToUInt32(System.Net.IPAddress.Parse(ip).GetAddressBytes(), 0);
                uint src = 0;
                if (!string.IsNullOrEmpty(srcIp))
                {
                    byte[] sb = System.Net.IPAddress.Parse(srcIp).GetAddressBytes();
                    src = BitConverter.ToUInt32(sb, 0);
                }
                // src 传 0：由系统按路由表选源地址
                int res = SendARP(dest, src, buf, ref len);
                if (res != 0 || len < 6) return false;
                mac = string.Format("{0:X2}:{1:X2}:{2:X2}:{3:X2}:{4:X2}:{5:X2}",
                    buf[0], buf[1], buf[2], buf[3], buf[4], buf[5]);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>ARP 解析实测吞吐：约每秒 12~13 个地址（ARP 在内核里是串行的）</summary>
        public const double AddressesPerSecond = 12.0;

        /// <summary>按实测吞吐估算扫描耗时（秒）</summary>
        public static int EstimateSeconds(int addressCount)
        {
            return (int)Math.Ceiling(addressCount / AddressesPerSecond);
        }

        /// <summary>把秒数格式化成"约 3 分 20 秒"</summary>
        public static string FormatDuration(int seconds)
        {
            if (seconds < 60) return seconds + " 秒";
            int m = seconds / 60, s = seconds % 60;
            if (m < 60) return m + " 分" + (s > 0 ? (" " + s + " 秒") : "");
            return (m / 60) + " 小时" + (m % 60) + " 分";
        }

        /// <summary>并发扫描一批地址（源地址由路由表决定）</summary>
        public static List<ArpEntry> Scan(IList<string> ips, int concurrency, CancellationToken token,
                                           Action<int> onProgress)
        {
            return Scan(ips, null, concurrency, token, onProgress);
        }

        /// <summary>并发扫描一批地址，指定源地址（决定用哪张网卡发）</summary>
        public static List<ArpEntry> Scan(IList<string> ips, string srcIp, int concurrency, CancellationToken token,
                                           Action<int> onProgress)
        {
            var found = new List<ArpEntry>();
            var index = 0;
            object lk = new object();

            int workers = Math.Max(1, Math.Min(concurrency, Math.Max(1, ips.Count)));
            var ths = new List<Thread>();
            for (int w = 0; w < workers; w++)
            {
                var th = new Thread(delegate()
                {
                    while (true)
                    {
                        int i;
                        lock (lk) { i = index++; }
                        if (i >= ips.Count) break;
                        if (token.IsCancellationRequested) break;

                        string mac;
                        if (TryResolve(ips[i], srcIp, out mac))
                        {
                            var e = new ArpEntry();
                            e.Ip = ips[i];
                            e.Mac = mac;
                            e.Oui = mac.Substring(0, 8);
                            e.Vendor = VendorLookup(e.Oui);
                            lock (lk) { found.Add(e); }
                        }
                        if (onProgress != null) onProgress(i + 1);
                    }
                });
                ths.Add(th);
                th.Start();
            }
            foreach (Thread th in ths) th.Join();

            found.Sort(delegate(ArpEntry a, ArpEntry b) { return CompareIp(a.Ip, b.Ip); });
            return found;
        }

        /// <summary>按 IP 数值排序</summary>
        public static int CompareIp(string a, string b)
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

        // ------------------------------------------------------------------
        // 常见厂商 OUI（仅内置少量高确定性的，未收录时只显示 OUI 前缀）
        // ------------------------------------------------------------------
        private static readonly Dictionary<string, string> Vendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "44:47:CC", "海康威视" },
            { "BC:AD:28", "海康威视" },
            { "90:02:A9", "海康威视" },
            { "E0:50:8B", "大华股份" },
            { "3C:EF:8C", "大华股份" },
            { "9C:14:63", "大华股份" },
            { "00:1E:10", "华为" },
            { "00:E0:FC", "华为" },
            { "4C:1F:CC", "华为" },
            { "E0:24:7F", "华为" },
            { "48:DB:50", "华为" },
            { "00:1B:54", "Cisco" },
            { "00:0C:29", "Cisco" },
            { "00:E0:4C", "Realtek" },
            { "00:1B:21", "Intel" },
            { "00:14:22", "Dell" },
            { "B8:CA:3A", "Dell" },
            { "1C:61:B4", "TP-Link" },
            { "50:C7:BF", "TP-Link" },
            { "A4:2B:B0", "TP-Link" },
            { "00:1A:2B", "H3C/新华三" },
            { "E4:5D:BB", "H3C/新华三" },
            { "00:1A:E3", "锐捷网络" },
            { "00:CA:8C", "锐捷网络" },
        };

        public static string VendorLookup(string oui)
        {
            string v;
            if (oui != null && Vendors.TryGetValue(oui, out v)) return v;
            return "";
        }

        /// <summary>
        /// 找出本机哪个网卡地址与目标地址在同一网段。
        /// ARP 扫描只能在同一网段生效，跨网段必须先给网卡加同网段的地址。
        /// 返回 null 表示本机没有同网段的地址。
        /// </summary>
        public static string FindLocalAddressFor(string targetIp)
        {
            return FindLocalAddressFor(targetIp, null);
        }

        /// <summary>指定网卡时，只在该网卡上找同网段地址</summary>
        public static string FindLocalAddressFor(string targetIp, string adapterName)
        {
            byte[] t;
            if (!TextParser.TryParseIPv4Bytes(targetIp, out t)) return null;
            uint tt = BitConverter.ToUInt32(t, 0);

            NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].OperationalStatus != OperationalStatus.Up) continue;
                if (all[i].NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (!string.IsNullOrEmpty(adapterName) && all[i].Name != adapterName) continue;
                IPInterfaceProperties props;
                try { props = all[i].GetIPProperties(); } catch { continue; }
                foreach (UnicastIPAddressInformation u in props.UnicastAddresses)
                {
                    if (u.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                    byte[] l;
                    if (!TextParser.TryParseIPv4Bytes(u.Address.ToString(), out l)) continue;
                    uint lt = BitConverter.ToUInt32(l, 0);
                    byte[] mb;
                    if (u.IPv4Mask == null) continue;
                    if (!TextParser.TryParseIPv4Bytes(u.IPv4Mask.ToString(), out mb)) continue;
                    uint mask = BitConverter.ToUInt32(mb, 0);
                    if ((lt & mask) == (tt & mask))
                        return u.Address.ToString() + "（网卡 " + all[i].Name + "）";
                }
            }
            return null;
        }
    }
}
