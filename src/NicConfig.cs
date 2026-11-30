using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace PingTool
{
    /// <summary>网卡上的一个 IPv4 地址</summary>
    public class NicIp
    {
        public string Address = "";
        public string Mask = "";

        public bool IsApipa { get { return Address.StartsWith("169.254."); } }

        public override string ToString() { return Address + " / " + Mask; }
    }

    /// <summary>一张网卡的完整配置</summary>
    public class NicInfo
    {
        public string Name = "";
        public string Guid = "";
        public string Description = "";
        public string Mac = "";
        public bool IsUp;
        public bool IsWireless;
        public long Speed;
        public bool DhcpEnabled;
        public bool DhcpDns;
        public List<NicIp> Ips = new List<NicIp>();
        public string Gateway = "";
        public List<string> Dns = new List<string>();

        /// <summary>非 APIPA 的地址（真正配的 IP）</summary>
        public List<NicIp> RealIps
        {
            get
            {
                var l = new List<NicIp>();
                for (int i = 0; i < Ips.Count; i++) if (!Ips[i].IsApipa) l.Add(Ips[i]);
                return l;
            }
        }
    }

    /// <summary>
    /// 网卡配置：读取（纯 .NET + 注册表，无需管理员）与修改（调用系统自带 netsh，需要管理员）。
    /// 注册表读取与界面语言无关，不会因为系统是英文版就判断错。
    /// </summary>
    public static class NicConfig
    {
        // ------------------------------------------------------------------
        // 读取
        // ------------------------------------------------------------------
        public static List<NicInfo> ReadAll()
        {
            var list = new List<NicInfo>();
            NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (all[i].NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                NicInfo info = ReadOne(all[i]);
                if (info != null) list.Add(info);
            }
            return list;
        }

        public static NicInfo Read(string name)
        {
            List<NicInfo> all = ReadAll();
            for (int i = 0; i < all.Count; i++)
                if (string.Equals(all[i].Name, name, StringComparison.OrdinalIgnoreCase)) return all[i];
            return null;
        }

        private static NicInfo ReadOne(NetworkInterface nic)
        {
            var info = new NicInfo();
            string runtimeGateway = "";
            info.Name = nic.Name;
            info.Guid = nic.Id;
            info.Description = nic.Description;
            info.IsUp = nic.OperationalStatus == OperationalStatus.Up;
            info.Speed = nic.Speed;
            info.IsWireless = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;

            byte[] mac = nic.GetPhysicalAddress().GetAddressBytes();
            if (mac.Length == 6)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < 6; i++)
                {
                    if (i > 0) sb.Append(':');
                    sb.Append(mac[i].ToString("X2", CultureInfo.InvariantCulture));
                }
                info.Mac = sb.ToString();
            }

            // 运行时拿到的地址（含 APIPA）
            try
            {
                IPInterfaceProperties props = nic.GetIPProperties();
                foreach (UnicastIPAddressInformation u in props.UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = new NicIp();
                    ip.Address = u.Address.ToString();
                    ip.Mask = u.IPv4Mask == null ? "" : u.IPv4Mask.ToString();
                    info.Ips.Add(ip);
                }
                foreach (var g in props.GatewayAddresses)
                {
                    if (g.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (runtimeGateway.Length == 0) runtimeGateway = g.Address.ToString();
                }
                foreach (System.Net.IPAddress d in props.DnsAddresses)
                {
                    if (d.AddressFamily != AddressFamily.InterNetwork) continue;
                    info.Dns.Add(d.ToString());
                }
            }
            catch { }

            // 注册表：判断 DHCP 状态与静态配置（不依赖系统语言）
            try
            {
                string path = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + nic.Id;
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(path))
                {
                    if (k != null)
                    {
                        object dhcp = k.GetValue("DhcpIPAddress");
                        info.DhcpEnabled = dhcp != null && dhcp.ToString() != "0";

                        if (info.DhcpEnabled && info.Gateway.Length == 0) info.Gateway = runtimeGateway;

                        object dnsDhcp = k.GetValue("DhcpNameServer");
                        info.DhcpDns = dnsDhcp != null && dnsDhcp.ToString() != "0";

                        string[] staticIps = ToStringArray(k.GetValue("IPAddress"));
                        string[] staticMasks = ToStringArray(k.GetValue("SubnetMask"));
                        if (staticIps != null && staticIps.Length > 0)
                        {
                            // 用注册表里的静态配置覆盖（运行时接口拿到的可能是租约地址）
                            var merged = new List<NicIp>();
                            for (int i = 0; i < staticIps.Length; i++)
                            {
                                var ip = new NicIp();
                                ip.Address = staticIps[i];
                                ip.Mask = (staticMasks != null && i < staticMasks.Length) ? staticMasks[i] : "";
                                merged.Add(ip);
                            }
                            // 补上运行时的 APIPA
                            for (int i = 0; i < info.Ips.Count; i++)
                                if (info.Ips[i].IsApipa) merged.Add(info.Ips[i]);
                            info.Ips = merged;
                        }

                        string[] gws = ToStringArray(k.GetValue("DefaultGateway"));
                        // 静态配置以注册表为准（运行时会残留已删除的旧网关）；
                        // DHCP 模式注册表为空，用运行时拿到的租约网关
                        if (gws != null && gws.Length > 0) info.Gateway = gws[0];
                        else if (info.DhcpEnabled) info.Gateway = runtimeGateway;

                        string[] dnss = ToStringArray(k.GetValue("NameServer"));
                        if (dnss != null && dnss.Length > 0)
                        {
                            info.Dns.Clear();
                            for (int i = 0; i < dnss.Length; i++) info.Dns.Add(dnss[i]);
                        }
                    }
                }
            }
            catch { }

            return info;
        }

        private static string[] ToStringArray(object v)
        {
            if (v == null) return null;
            string[] arr = v as string[];
            if (arr != null) return arr;
            string s = v.ToString();
            if (string.IsNullOrEmpty(s)) return null;
            return new string[] { s };
        }

        // ------------------------------------------------------------------
        // 权限
        // ------------------------------------------------------------------
        public static bool IsElevated()
        {
            try
            {
                System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent();
                System.Security.Principal.WindowsPrincipal p = new System.Security.Principal.WindowsPrincipal(id);
                return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------
        // 修改（netsh，需要管理员）
        // ------------------------------------------------------------------
        /// <summary>设为静态 IP（会替换该网卡上所有地址）</summary>
        public static string SetStatic(string name, string ip, string mask, string gateway)
        {
            string args = "interface ip set address name=\"" + name + "\" static " + ip + " " + mask;
            if (!string.IsNullOrEmpty(gateway)) args += " " + gateway;
            string err = RunNetsh(args);
            if (err != null) return err;

            NicInfo now = Read(name);
            if (now == null) return "无法读取修改后的配置";
            for (int i = 0; i < now.RealIps.Count; i++)
                if (now.RealIps[i].Address == ip) return null;
            return "设置静态 IP 失败（netsh 未报错但配置未生效）";
        }

        /// <summary>切换为 DHCP 自动获取</summary>
        public static string SetDhcp(string name)
        {
            string err = RunNetsh("interface ip set address name=\"" + name + "\" source=dhcp");
            if (err != null) return err;
            NicInfo now = Read(name);
            if (now != null && now.DhcpEnabled) return null;
            return "切换 DHCP 失败（配置未生效）";
        }

        /// <summary>添加一个辅助 IP</summary>
        public static string AddIp(string name, string ip, string mask)
        {
            string err = RunNetsh("interface ip add address name=\"" + name + "\" " + ip + " " + mask);
            if (err != null) return err;
            NicInfo now = Read(name);
            if (now != null)
                for (int i = 0; i < now.Ips.Count; i++)
                    if (now.Ips[i].Address == ip) return null;
            return "添加 IP 失败（配置未生效）";
        }

        /// <summary>删除一个 IP</summary>
        public static string RemoveIp(string name, string ip)
        {
            string err = RunNetsh("interface ip delete address name=\"" + name + "\" addr=" + ip);
            if (err != null) return err;
            NicInfo now = Read(name);
            if (now != null)
                for (int i = 0; i < now.Ips.Count; i++)
                    if (now.Ips[i].Address == ip) return "删除 IP 失败（配置未生效）";
            return null;
        }

        /// <summary>设置 DNS（静态或跟随 DHCP）</summary>
        public static string SetDns(string name, List<string> dns, bool dhcp)
        {
            string err;
            if (dhcp)
            {
                err = RunNetsh("interface ip set dns name=\"" + name + "\" source=dhcp");
            }
            else
            {
                if (dns == null || dns.Count == 0) return "请填写 DNS 地址，或选择跟随 DHCP";
                err = RunNetsh("interface ip set dns name=\"" + name + "\" static " + dns[0]);
                if (err != null) return err;
                for (int i = 1; i < dns.Count; i++)
                {
                    string e2 = RunNetsh("interface ip add dns name=\"" + name + "\" address=" + dns[i] + " index=1");
                    if (e2 != null) return e2;
                }
            }
            if (err != null) return err;
            return null;
        }

        /// <summary>执行 netsh，成功返回 null，失败返回错误信息</summary>
        private static string RunNetsh(string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("netsh.exe", args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.Default;
                psi.StandardErrorEncoding = Encoding.Default;

                using (Process p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit(30000);
                    if (p.ExitCode != 0)
                    {
                        string msg = (stderr + stdout).Trim();
                        return string.IsNullOrEmpty(msg) ? ("netsh 返回错误码 " + p.ExitCode) : msg;
                    }
                    return null;
                }
            }
            catch (Exception ex)
            {
                return "执行 netsh 失败: " + ex.Message;
            }
        }

        // ------------------------------------------------------------------
        // 备份 / 恢复
        // ------------------------------------------------------------------
        public static string BackupDir
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PingTool");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        /// <summary>备份某个网卡的当前配置</summary>
        public static string SaveBackup(NicInfo info)
        {
            try
            {
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                string path = Path.Combine(BackupDir, "网卡配置_" + SafeName(info.Name) + "_" + stamp + ".ini");
                var sb = new StringBuilder();
                sb.AppendLine("adapter=" + info.Name);
                sb.AppendLine("guid=" + info.Guid);
                sb.AppendLine("dhcp=" + (info.DhcpEnabled ? "1" : "0"));
                sb.AppendLine("dhcpdns=" + (info.DhcpDns ? "1" : "0"));
                for (int i = 0; i < info.Ips.Count; i++)
                    sb.AppendLine("ip=" + info.Ips[i].Address + "|" + info.Ips[i].Mask);
                sb.AppendLine("gateway=" + info.Gateway);
                for (int i = 0; i < info.Dns.Count; i++)
                    sb.AppendLine("dns=" + info.Dns[i]);
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                return path;
            }
            catch (Exception)
            {
                return null;   // 备份失败不阻断主流程
            }
        }

        /// <summary>列出某网卡的历史备份（新的在前）</summary>
        public static List<string> ListBackups(string adapterName)
        {
            var list = new List<string>();
            try
            {
                string[] files = Directory.GetFiles(BackupDir, "网卡配置_*.ini");
                Array.Sort(files);
                Array.Reverse(files);
                string prefix = "网卡配置_" + SafeName(adapterName) + "_";
                for (int i = 0; i < files.Length; i++)
                {
                    string f = Path.GetFileName(files[i]);
                    if (f.StartsWith(prefix, StringComparison.Ordinal)) list.Add(files[i]);
                }
            }
            catch { }
            return list;
        }

        /// <summary>从备份文件读回配置</summary>
        public static NicConfigData LoadBackup(string path)
        {
            var d = new NicConfigData();
            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string ln = lines[i];
                    int eq = ln.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = ln.Substring(0, eq).Trim();
                    string v = ln.Substring(eq + 1).Trim();
                    if (k == "adapter") d.Adapter = v;
                    else if (k == "dhcp") d.Dhcp = v == "1";
                    else if (k == "dhcpdns") d.DhcpDns = v == "1";
                    else if (k == "ip")
                    {
                        int sp = v.IndexOf('|');
                        var ip = new NicIp();
                        if (sp > 0) { ip.Address = v.Substring(0, sp); ip.Mask = v.Substring(sp + 1); }
                        else ip.Address = v;
                        d.Ips.Add(ip);
                    }
                    else if (k == "gateway") d.Gateway = v;
                    else if (k == "dns") d.Dns.Add(v);
                }
            }
            catch { }
            return d;
        }

        /// <summary>按备份恢复配置</summary>
        public static string Restore(NicConfigData d)
        {
            if (d == null || string.IsNullOrEmpty(d.Adapter)) return "备份文件内容无效";
            if (d.Dhcp)
            {
                string err = SetDhcp(d.Adapter);
                if (err != null) return err;
            }
            else
            {
                List<NicIp> real = new List<NicIp>();
                for (int i = 0; i < d.Ips.Count; i++) if (!d.Ips[i].IsApipa) real.Add(d.Ips[i]);
                if (real.Count == 0) return "备份里没有静态 IP，无法恢复";
                string err = SetStatic(d.Adapter, real[0].Address, real[0].Mask, d.Gateway);
                if (err != null) return err;
                for (int i = 1; i < real.Count; i++)
                {
                    string e2 = AddIp(d.Adapter, real[i].Address, real[i].Mask);
                    if (e2 != null) return e2;
                }
            }
            if (d.DhcpDns) SetDns(d.Adapter, null, true);
            else if (d.Dns.Count > 0) SetDns(d.Adapter, d.Dns, false);
            return null;
        }

        private static string SafeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "adapter";
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
            }
            return sb.Length == 0 ? "adapter" : sb.ToString();
        }
    }

    /// <summary>网卡相关的小工具</summary>
    public static class NicFormat
    {
        /// <summary>把 bps 格式化成 "1 Gbps" 这样的文本</summary>
        public static string Speed(long bps)
        {
            if (bps <= 0) return "未知";
            double v = bps;
            if (v >= 1000000000.0) return (v / 1000000000.0).ToString("0.##") + " Gbps";
            if (v >= 1000000.0) return (v / 1000000.0).ToString("0.##") + " Mbps";
            if (v >= 1000.0) return (v / 1000.0).ToString("0.##") + " Kbps";
            return v.ToString("0") + " bps";
        }
    }

    /// <summary>备份文件里的配置</summary>
    public class NicConfigData
    {
        public string Adapter = "";
        public bool Dhcp;
        public bool DhcpDns;
        public string Gateway = "";
        public List<NicIp> Ips = new List<NicIp>();
        public List<string> Dns = new List<string>();
    }
}
