using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PingTool
{
    /// <summary>一次待执行的网卡修改操作（用于提权后传递）</summary>
    public class NicPendingOp
    {
        public string Action = "";     // static / dhcp / addip / delip / dns / restore
        public string Adapter = "";
        public string Ip = "";
        public string Mask = "";
        public string Gateway = "";
        public List<string> Dns = new List<string>();
        public bool DhcpDns;
        public string BackupPath = "";  // restore 用

        public void Save(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("action=" + Action);
            sb.AppendLine("adapter=" + Adapter);
            sb.AppendLine("ip=" + Ip);
            sb.AppendLine("mask=" + Mask);
            sb.AppendLine("gateway=" + Gateway);
            sb.AppendLine("dhcpdns=" + (DhcpDns ? "1" : "0"));
            sb.AppendLine("backup=" + BackupPath);
            for (int i = 0; i < Dns.Count; i++) sb.AppendLine("dns=" + Dns[i]);
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }

        public static NicPendingOp Load(string path)
        {
            var op = new NicPendingOp();
            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    int eq = lines[i].IndexOf('=');
                    if (eq <= 0) continue;
                    string k = lines[i].Substring(0, eq).Trim();
                    string v = lines[i].Substring(eq + 1).Trim();
                    if (k == "action") op.Action = v;
                    else if (k == "adapter") op.Adapter = v;
                    else if (k == "ip") op.Ip = v;
                    else if (k == "mask") op.Mask = v;
                    else if (k == "gateway") op.Gateway = v;
                    else if (k == "dhcpdns") op.DhcpDns = v == "1";
                    else if (k == "backup") op.BackupPath = v;
                    else if (k == "dns") op.Dns.Add(v);
                }
            }
            catch { }
            return op;
        }
    }

    /// <summary>
    /// UAC 提权：修改网卡配置需要管理员权限。
    /// 点【应用】时若权限不足，自动弹 UAC 提权重启自己执行，改完再把结果告诉用户。
    /// </summary>
    public static class Elevation
    {
        public static bool IsElevated { get { return NicConfig.IsElevated(); } }

        /// <summary>以管理员身份重新启动本程序（附加参数），返回是否成功拉起</summary>
        public static bool RelaunchElevated(string extraArgs)
        {
            try
            {
                string exe = Application.ExecutablePath;
                if (string.IsNullOrEmpty(exe)) exe = Process.GetCurrentProcess().MainModule.FileName;

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = extraArgs ?? "";
                psi.Verb = "runas";              // 触发 UAC
                psi.UseShellExecute = true;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                Process.Start(psi);
                return true;
            }
            catch (Exception)
            {
                return false;   // 用户点了"否"或被策略拦截
            }
        }

        /// <summary>
        /// 以管理员身份执行一次网卡修改：
        /// 1) 权限足够 → 直接执行
        /// 2) 权限不足 → 把操作写入临时文件，UAC 提权重启，由新进程执行
        /// </summary>
        public static string ApplyWithElevation(NicPendingOp op, Action<string> onNeedElevation)
        {
            if (IsElevated)
                return Execute(op);

            // 提权执行
            string tmp = Path.Combine(Path.GetTempPath(), "pingtool_nic_" + Guid.NewGuid().ToString("N") + ".ini");
            try { op.Save(tmp); } catch (Exception ex) { return "无法写入临时文件: " + ex.Message; }

            if (onNeedElevation != null) onNeedElevation(tmp);
            if (!RelaunchElevated("--apply-nic \"" + tmp + "\""))
            {
                try { File.Delete(tmp); } catch { }
                return "需要管理员权限：请在弹出的 UAC 窗口中选择“是”";
            }
            return "__ELEVATED__";   // 交给调用方提示"已在提权窗口中执行"
        }

        /// <summary>真正执行一次修改操作，返回错误信息（null 表示成功）</summary>
        public static string Execute(NicPendingOp op)
        {
            if (op == null) return "没有待执行的操作";
            switch (op.Action)
            {
                case "static":
                    return NicConfig.SetStatic(op.Adapter, op.Ip, op.Mask, op.Gateway);
                case "dhcp":
                    return NicConfig.SetDhcp(op.Adapter);
                case "addip":
                    return NicConfig.AddIp(op.Adapter, op.Ip, op.Mask);
                case "delip":
                    return NicConfig.RemoveIp(op.Adapter, op.Ip);
                case "dns":
                    return NicConfig.SetDns(op.Adapter, op.Dns, op.DhcpDns);
                case "restore":
                    if (string.IsNullOrEmpty(op.BackupPath)) return "没有指定备份文件";
                    return NicConfig.Restore(NicConfig.LoadBackup(op.BackupPath));
                default:
                    return "未知的操作: " + op.Action;
            }
        }
    }
}
