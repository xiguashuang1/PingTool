using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace PingTool
{
    /// <summary>嗅探到的一组通信流</summary>
    public class SniffFlow
    {
        public string SrcMac = "";
        public string DstMac = "";
        public string SrcIp = "";
        public string DstIp = "";
        public string Proto = "";
        public int Count;
        public int Bytes;
    }

    /// <summary>一次嗅探的结果</summary>
    public class SniffResult
    {
        public List<SniffFlow> Flows = new List<SniffFlow>();
        public int TotalPackets;
        public string AdapterName = "";
        public string Note = "";
    }

    /// <summary>
    /// 被动嗅探：用 Windows 自带的 pktmon 抓包（无需装 Wireshark/Npcap），
    /// 只统计"本机网卡"相关的帧和广播帧，用于直连调试时看清设备到底发了什么。
    /// 注意：pktmon 需要管理员权限。
    /// </summary>
    public static class Sniffer
    {
        /// <summary>当前进程是否以管理员身份运行</summary>
        public static bool IsElevated()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal p = new WindowsPrincipal(id);
                return p.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>列出可用的物理网卡（排除回环；已连接的排在前面）</summary>
        public static List<string> ListAdapters()
        {
            var list = new List<string>();
            NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (all[i].NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                list.Add(all[i].Name);
            }
            // 已连接（Up）的排前面，方便默认选中
            list.Sort(delegate(string a, string b)
            {
                bool ua = IsConnected(a), ub = IsConnected(b);
                if (ua != ub) return ua ? -1 : 1;
                return string.Compare(a, b, StringComparison.CurrentCulture);
            });
            return list;
        }

        /// <summary>网卡是否处于连接状态</summary>
        public static bool IsConnected(string name)
        {
            NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < all.Length; i++)
                if (all[i].Name == name) return all[i].OperationalStatus == OperationalStatus.Up;
            return false;
        }

        /// <summary>取网卡的 IPv4 地址（没有则返回 null）</summary>
        public static string GetAdapterIPv4(string adapterName)
        {
            NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != adapterName) continue;
                IPInterfaceProperties props;
                try { props = all[i].GetIPProperties(); } catch { return null; }
                foreach (UnicastIPAddressInformation u in props.UnicastAddresses)
                {
                    if (u.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                    return u.Address.ToString();
                }
                return null;
            }
            return null;
        }

        /// <summary>取网卡的 IPv4 地址 + 子网掩码（没有则返回 null）</summary>
        public static string GetAdapterIPv4Mask(string adapterName)
        {
            NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != adapterName) continue;
                IPInterfaceProperties props;
                try { props = all[i].GetIPProperties(); } catch { return null; }
                foreach (UnicastIPAddressInformation u in props.UnicastAddresses)
                {
                    if (u.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                    if (u.IPv4Mask == null) return null;
                    return u.Address + "/" + u.IPv4Mask;
                }
                return null;
            }
            return null;
        }

        /// <summary>取网卡的 MAC（返回 "AA-BB-CC-DD-EE-FF" 形式，pktmon 用的就是这个格式）</summary>
        public static string GetAdapterMac(string adapterName)
        {
            NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != adapterName) continue;
                byte[] b = all[i].GetPhysicalAddress().GetAddressBytes();
                if (b.Length != 6) return "";
                var sb = new StringBuilder();
                for (int k = 0; k < 6; k++)
                {
                    if (k > 0) sb.Append('-');
                    sb.Append(b[k].ToString("X2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
            return "";
        }

        /// <summary>
        /// 抓包 seconds 秒并统计通信流。
        /// log 用于输出过程提示（可为空）。
        /// </summary>
        public static SniffResult Capture(string adapterName, int seconds, Action<string> log)
        {
            var res = new SniffResult();
            res.AdapterName = adapterName;

            if (!IsElevated())
            {
                res.Note = "抓包需要管理员权限：请以管理员身份运行本程序";
                return res;
            }

            string mac = GetAdapterMac(adapterName);
            if (mac.Length == 0)
            {
                res.Note = "找不到网卡: " + adapterName;
                return res;
            }

            string tmpDir = Path.GetTempPath();
            string etl = Path.Combine(tmpDir, "pingtool_sniff_" + Guid.NewGuid().ToString("N") + ".etl");
            string txt = Path.Combine(tmpDir, "pingtool_sniff_" + Guid.NewGuid().ToString("N") + ".txt");

            try
            {
                if (log != null) log("清理旧的抓包会话…");
                RunPktMon("stop");
                RunPktMon("filter remove");

                // 只抓：本机网卡的帧 + 所有广播帧（排除其它网卡的单播流量）
                if (log != null) log("设置过滤器：" + adapterName + " (" + mac + ") + 广播帧");
                RunPktMon("filter add \"本机\" -m " + mac);
                RunPktMon("filter add \"广播\" -m FF-FF-FF-FF-FF-FF");

                if (log != null) log("开始抓包 " + seconds + " 秒…");
                RunPktMon("start --capture --pkt-size 0 --file-name \"" + etl + "\"");

                int waited = 0;
                while (waited < seconds * 10)
                {
                    System.Threading.Thread.Sleep(100);
                    waited++;
                }

                RunPktMon("stop");
                if (log != null) log("解析抓包结果…");
                RunPktMon("etl2txt \"" + etl + "\" --out \"" + txt + "\"");

                if (!File.Exists(txt))
                {
                    res.Note = "抓包文件解析失败（pktmon 不可用？）";
                    return res;
                }
                ParseTxt(txt, res);
                return res;
            }
            catch (Exception ex)
            {
                res.Note = "抓包失败: " + ex.Message;
                return res;
            }
            finally
            {
                try { RunPktMon("stop"); } catch { }
                try { RunPktMon("filter remove"); } catch { }
                try { if (File.Exists(etl)) File.Delete(etl); } catch { }
                try { if (File.Exists(txt)) File.Delete(txt); } catch { }
            }
        }

        private static void RunPktMon(string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo("pktmon.exe", args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit(30000);
            }
        }

        // pktmon 文本格式：
        //   AA-BB-CC-DD-EE-FF > 11-22-33-44-55-66, ethertype IPv4 (0x0800), length 50: 192.168.1.10.60087 > 203.0.113.5.443
        //   7C-8A-E1-6E-A9-E6 > FF-FF-FF-FF-FF-FF, ethertype ARP, length 42: ...
        private static readonly Regex FrameRx = new Regex(
            @"([0-9A-Fa-f]{2}(?:-[0-9A-Fa-f]{2}){5})\s*>\s*([0-9A-Fa-f]{2}(?:-[0-9A-Fa-f]{2}){5}),\s*ethertype\s+([^,]+?)(?:\s*\(0x[0-9A-Fa-f]+\))?,\s*length\s+(\d+):\s*(.*)$",
            RegexOptions.Compiled);

        private static void ParseTxt(string path, SniffResult res)
        {
            string text;
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
                text = Encoding.Unicode.GetString(raw, 2, raw.Length - 2);
            else if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
                text = new UTF8Encoding(false).GetString(raw, 3, raw.Length - 3);
            else
                text = Encoding.UTF8.GetString(raw);

            var map = new Dictionary<string, SniffFlow>(StringComparer.Ordinal);
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].TrimEnd('\r');
                if (ln.Length == 0) continue;
                Match m = FrameRx.Match(ln);
                if (!m.Success) continue;

                string srcMac = m.Groups[1].Value;
                string dstMac = m.Groups[2].Value;
                string etype = m.Groups[3].Value.Trim();
                int len;
                int.TryParse(m.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out len);
                string rest = m.Groups[5].Value.Trim();

                string srcIp = "", dstIp = "";
                Match ipm = Regex.Match(rest, @"^([0-9.]+)\.(\d+)\s*>\s*([0-9.]+)\.(\d+)");
                if (ipm.Success)
                {
                    srcIp = ipm.Groups[1].Value;
                    dstIp = ipm.Groups[3].Value;
                }

                string key = srcMac + "|" + dstMac + "|" + srcIp + "|" + dstIp + "|" + etype;
                SniffFlow f;
                if (!map.TryGetValue(key, out f))
                {
                    f = new SniffFlow();
                    f.SrcMac = srcMac;
                    f.DstMac = dstMac;
                    f.SrcIp = srcIp;
                    f.DstIp = dstIp;
                    f.Proto = etype;
                    map[key] = f;
                    res.Flows.Add(f);
                }
                f.Count++;
                f.Bytes += len;
                res.TotalPackets++;
            }

            res.Flows.Sort(delegate(SniffFlow a, SniffFlow b) { return b.Count.CompareTo(a.Count); });
        }
    }
}
