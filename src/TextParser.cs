using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;

namespace PingTool
{
    /// <summary>
    /// 地址解析工具：判定 IP / 主机名是否合法，并支持 CIDR、IP 段展开。
    /// </summary>
    public static class TextParser
    {
        /// <summary>单个 CIDR/IP 段最多展开出的地址数，防止误输入拖垮机器</summary>
        public const int MaxExpand = 65536;

        /// <summary>
        /// 严格的 IPv4 校验：必须是 4 段、每段 0-255 的十进制。
        /// 不用 IPAddress.TryParse，因为它会把 "5"、"3232235777" 这类也当合法 IP。
        /// </summary>
        public static bool IsStrictIPv4(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string[] parts = s.Split('.');
            if (parts.Length != 4) return false;
            for (int i = 0; i < 4; i++)
            {
                string p = parts[i];
                if (p.Length == 0 || p.Length > 3) return false;
                int v = 0;
                for (int j = 0; j < p.Length; j++)
                {
                    char c = p[j];
                    if (c < '0' || c > '9') return false;
                    v = v * 10 + (c - '0');
                }
                if (v > 255) return false;
            }
            return true;
        }

        /// <summary>严格解析 IPv4 成 4 字节</summary>
        public static bool TryParseIPv4Bytes(string s, out byte[] bytes)
        {
            bytes = null;
            if (!IsStrictIPv4(s)) return false;
            string[] parts = s.Split('.');
            bytes = new byte[4];
            for (int i = 0; i < 4; i++) bytes[i] = byte.Parse(parts[i], CultureInfo.InvariantCulture);
            return true;
        }

        public static bool IsValidIp(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (s.IndexOf(':') >= 0)
            {
                // IPv6
                IPAddress ip;
                return IPAddress.TryParse(s, out ip);
            }
            return IsStrictIPv4(s);
        }

        /// <summary>判断是否是合法主机名（非 IP 的域名）</summary>
        public static bool IsValidHost(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (s.Length > 253) return false;
            if (s.IndexOf('/') >= 0) return false;
            if (s.IndexOf(' ') >= 0) return false;

            string[] labels = s.Split('.');
            for (int i = 0; i < labels.Length; i++)
            {
                string lb = labels[i];
                if (lb.Length == 0 || lb.Length > 63) return false;
                if (lb[0] == '-' || lb[lb.Length - 1] == '-') return false;
                for (int j = 0; j < lb.Length; j++)
                {
                    char c = lb[j];
                    bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                              (c >= '0' && c <= '9') || c == '-' || c == '_';
                    if (!ok) return false;
                }
            }
            // 纯数字标签（且不是合法 IP）视为非法，避免把 999.1.1.1 当主机名
            bool allNumeric = true;
            for (int i = 0; i < labels.Length; i++)
            {
                for (int j = 0; j < labels[i].Length; j++)
                {
                    char c = labels[i][j];
                    if (c < '0' || c > '9') { allNumeric = false; break; }
                }
                if (!allNumeric) break;
            }
            return !allNumeric;
        }

        public static bool IsValidTarget(string s)
        {
            return IsValidIp(s) || IsValidHost(s);
        }

        /// <summary>
        /// 把一条输入解析成目标列表。支持：
        ///   1.2.3.4            单个地址
        ///   192.168.1.0/24     CIDR 段
        ///   192.168.1.1-50    范围（末段省略则补齐为 1.1.1.1 形式）
        /// </summary>
        public static List<string> Expand(string input, out string error)
        {
            error = null;
            var result = new List<string>();
            if (input == null) { error = "空输入"; return result; }

            string s = input.Trim();
            if (s.Length == 0) { error = "空输入"; return result; }

            // CIDR
            int slash = s.IndexOf('/');
            if (slash > 0)
            {
                string ipPart = s.Substring(0, slash).Trim();
                string maskPart = s.Substring(slash + 1).Trim();
                int prefix;
                if (!int.TryParse(maskPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out prefix))
                {
                    error = "CIDR 位数非法: " + s;
                    return result;
                }
                byte[] b;
                if (!TryParseIPv4Bytes(ipPart, out b))
                {
                    error = "CIDR 基础地址非法: " + s;
                    return result;
                }
                int totalBits = b.Length * 8;
                if (prefix < 0 || prefix > totalBits)
                {
                    error = "CIDR 位数超出范围: " + s;
                    return result;
                }
                long count = 1L << (totalBits - prefix);
                if (count > MaxExpand)
                {
                    error = string.Format("CIDR 段过大（{0} 个地址，上限 {1}）: {2}", count, MaxExpand, s);
                    return result;
                }
                ulong start = ToUInt64(b);
                for (long i = 0; i < count; i++)
                {
                    result.Add(FromUInt64(start + (ulong)i));
                }
                return result;
            }

            // 范围 a.b.c.d - a.b.c.e / a.b.c.d - e（末位范围）
            int dash = s.IndexOf('-');
            if (dash > 0)
            {
                string left = s.Substring(0, dash).Trim();
                string right = s.Substring(dash + 1).Trim();

                // 末位范围：192.168.1.10-50
                bool rightIsNumber = right.Length > 0 && right.Length <= 3;
                for (int i = 0; i < right.Length && rightIsNumber; i++)
                    if (right[i] < '0' || right[i] > '9') rightIsNumber = false;

                if (rightIsNumber)
                {
                    byte[] lb;
                    if (!TryParseIPv4Bytes(left, out lb))
                    {
                        error = "IP 范围格式非法: " + s;
                        return result;
                    }
                    int last = int.Parse(right, CultureInfo.InvariantCulture);
                    int startLast = lb[3];
                    if (last > 255 || last < startLast)
                    {
                        error = "IP 范围末位非法: " + s;
                        return result;
                    }
                    for (int v = startLast; v <= last; v++)
                    {
                        byte[] nb = new byte[4];
                        Array.Copy(lb, nb, 4);
                        nb[3] = (byte)v;
                        result.Add(new System.Net.IPAddress(nb).ToString());
                    }
                    return result;
                }

                byte[] b1, b2;
                if (!TryParseIPv4Bytes(left, out b1) || !TryParseIPv4Bytes(right, out b2))
                {
                    error = "IP 范围格式非法: " + s;
                    return result;
                }
                if (b1.Length != b2.Length)
                {
                    error = "IP 范围两端地址族不一致: " + s;
                    return result;
                }
                ulong u1 = ToUInt64(b1), u2 = ToUInt64(b2);
                if (u2 < u1)
                {
                    error = "IP 范围起始大于结束: " + s;
                    return result;
                }
                if (u2 - u1 + 1 > MaxExpand)
                {
                    error = string.Format("IP 范围过大（{0} 个地址，上限 {1}）: {2}", u2 - u1 + 1, MaxExpand, s);
                    return result;
                }
                for (ulong i = u1; i <= u2; i++) result.Add(FromUInt64(i));
                return result;
            }

            result.Add(s);
            return result;
        }

        public static ulong ToUInt64(byte[] b)
        {
            ulong v = 0;
            for (int i = 0; i < b.Length; i++) v = (v << 8) | b[i];
            return v;
        }

        public static string FromUInt64(ulong v)
        {
            byte[] b = new byte[4];
            b[0] = (byte)((v >> 24) & 0xFF);
            b[1] = (byte)((v >> 16) & 0xFF);
            b[2] = (byte)((v >> 8) & 0xFF);
            b[3] = (byte)(v & 0xFF);
            return new IPAddress(b).ToString();
        }

        /// <summary>
        /// 把 Excel 单元格里的数值型 IP（如 3232235777）还原成点分十进制。
        /// 不合法时返回 null。小于 1.0.0.0（65536）的数值视为普通数字，不当作 IP。
        /// </summary>
        public static string TryNumberToIp(string cellText)
        {
            if (string.IsNullOrEmpty(cellText)) return null;
            string s = cellText.Trim();
            if (s.Length == 0) return null;
            // 纯数字才尝试
            for (int i = 0; i < s.Length; i++)
                if (s[i] < '0' || s[i] > '9') return null;

            ulong v;
            if (!ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return null;
            if (v > 0xFFFFFFFFUL) return null;
            if (v < 65536) return null;   // 1.0.0.0 以下不当成 IP，避免把序号/小数字误判
            return FromUInt64(v);
        }
    }
}
