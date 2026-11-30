using System;
using System.Collections.Generic;
using System.Text;

namespace PingTool
{
    /// <summary>一个单元格/文本片段的解析结果</summary>
    public class CellParse
    {
        /// <summary>识别出的目标（可能是网段/范围，尚未展开）</summary>
        public List<string> Targets = new List<string>();

        /// <summary>同一格里的说明文字</summary>
        public string Remark = "";
    }

    /// <summary>
    /// 宽松的目标提取器。
    /// 从任意文本片段里认出 IP / 域名 / 网段 / 范围 / 带端口的 IP，
    /// 兼容表格里常见的各种"人手写"的写法。
    /// </summary>
    public static class TargetExtractor
    {
        /// <summary>分隔符：空白、逗号、分号、竖线等</summary>
        private static readonly char[] Separators = new char[]
        {
            ' ', '\t', ',', '，', ';', '；', '|', '=', '、'
        };

        /// <summary>解析一个单元格（或一行文本）</summary>
        public static CellParse Parse(string text)
        {
            var res = new CellParse();
            if (text == null) return res;

            string s = Normalize(text);
            if (s.Length == 0) return res;

            List<string> segs = SplitSegments(s);
            bool foundTarget = false;

            for (int i = 0; i < segs.Count; i++)
            {
                string seg = segs[i];
                if (seg.Length == 0) continue;

                string target, rest;
                if (TryExtract(seg, out target, out rest))
                {
                    res.Targets.Add(target);
                    foundTarget = true;
                    if (rest.Length > 0)
                        res.Remark = Append(res.Remark, rest);
                }
                else if (foundTarget)
                {
                    // 目标之后的文字算说明；目标之前的（序号、表头）忽略
                    res.Remark = Append(res.Remark, seg);
                }
            }
            return res;
        }

        /// <summary>只取目标，不取说明</summary>
        public static List<string> ParseTargets(string text)
        {
            return Parse(text).Targets;
        }

        private static string Append(string a, string b)
        {
            if (a.Length == 0) return b;
            if (b.Length == 0) return a;
            return a + " / " + b;
        }

        /// <summary>去掉 BOM、不间断空格、全角空格转半角、首尾空白</summary>
        public static string Normalize(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '﻿') continue;          // BOM / 零宽不换行空格
                if (c == ' ') { sb.Append(' '); continue; }   // 不间断空格
                if (c == '　') { sb.Append(' '); continue; }   // 全角空格
                if (c == '​' || c == '‌' || c == '‍') continue; // 零宽字符
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        private static List<string> SplitSegments(string s)
        {
            var list = new List<string>();
            int start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (Array.IndexOf(Separators, s[i]) >= 0)
                {
                    if (i > start) list.Add(s.Substring(start, i - start));
                    start = i + 1;
                }
            }
            if (start < s.Length) list.Add(s.Substring(start));
            return list;
        }

        /// <summary>从一个片段里取出目标（可能带"IP:"这类前缀）</summary>
        private static bool TryExtract(string seg, out string target, out string rest)
        {
            target = null;
            rest = "";
            seg = seg.Trim();
            if (seg.Length == 0) return false;

            // 形如 "IP:" / "IP地址：" / "ip address:" 的标签前缀
            int colon = -1;
            for (int k = 0; k < seg.Length && k < 12; k++)
            {
                char c = seg[k];
                if (c == ':' || c == '：') { colon = k; break; }
                if (!char.IsLetterOrDigit(c) && c != ' ' && c != '　') break;
            }
            if (colon > 0)
            {
                string after = seg.Substring(colon + 1).Trim();
                if (after.Length > 0)
                {
                    string t2, r2;
                    if (TryExtractRaw(after, out t2, out r2))
                    {
                        target = t2;
                        rest = r2;
                        return true;
                    }
                }
            }

            return TryExtractRaw(seg, out target, out rest);
        }

        private static bool TryExtractRaw(string seg, out string target, out string rest)
        {
            target = null;
            rest = "";
            seg = seg.Trim();
            if (seg.Length == 0) return false;

            if (seg[0] >= '0' && seg[0] <= '9')
                return TryExtractIpForm(seg, out target, out rest);

            if ((seg[0] >= 'a' && seg[0] <= 'z') || (seg[0] >= 'A' && seg[0] <= 'Z'))
            {
                int i = 0;
                while (i < seg.Length && IsHostChar(seg[i])) i++;
                string cand = seg.Substring(0, i);
                while (cand.Length > 0 && cand[cand.Length - 1] == '.') cand = cand.Substring(0, cand.Length - 1);
                if (cand.Length > 0 && cand.IndexOf('.') > 0 && TextParser.IsValidHost(cand))
                {
                    target = cand;
                    rest = seg.Substring(i).Trim();
                    return true;
                }
            }
            return false;
        }

        private static bool IsHostChar(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                   (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.';
        }

        /// <summary>解析以数字开头的形式：IP / CIDR / 带端口 / 范围 / 带中文注释</summary>
        private static bool TryExtractIpForm(string seg, out string target, out string rest)
        {
            target = null;
            rest = "";
            int i = 0;
            string[] octets = new string[4];

            for (int p = 0; p < 4; p++)
            {
                int start = i;
                int v = 0, d = 0;
                while (i < seg.Length && seg[i] >= '0' && seg[i] <= '9' && d < 3)
                {
                    v = v * 10 + (seg[i] - '0');
                    i++; d++;
                }
                if (d == 0) return false;
                if (v > 255) return false;
                octets[p] = seg.Substring(start, d);
                if (p < 3)
                {
                    if (i < seg.Length && seg[i] == '.') i++;
                    else return false;      // 不足四段，不算 IPv4
                }
            }

            string ip = octets[0] + "." + octets[1] + "." + octets[2] + "." + octets[3];

            // 网段 192.168.1.0/24
            if (i < seg.Length && seg[i] == '/')
            {
                int j = i + 1;
                int pv = 0, d = 0;
                while (j < seg.Length && seg[j] >= '0' && seg[j] <= '9' && d < 2)
                {
                    pv = pv * 10 + (seg[j] - '0');
                    j++; d++;
                }
                if (d > 0 && pv >= 0 && pv <= 32)
                {
                    target = ip + "/" + pv.ToString();
                    rest = seg.Substring(j).Trim();
                    return true;
                }
                target = ip;
                rest = seg.Substring(i).Trim();
                return true;
            }

            // 带端口 192.168.1.1:8080
            if (i < seg.Length && seg[i] == ':')
            {
                int j = i + 1;
                while (j < seg.Length && seg[j] >= '0' && seg[j] <= '9') j++;
                target = ip;
                rest = j > i + 1 ? ("端口 " + seg.Substring(i + 1, j - i - 1)) : "";
                return true;
            }

            // 范围 192.168.1.1-50 或 192.168.1.1-192.168.1.50
            if (i < seg.Length && seg[i] == '-')
            {
                string after = seg.Substring(i + 1).Trim();
                int j = 0, d = 0, v2 = 0;
                while (j < after.Length && after[j] >= '0' && after[j] <= '9' && d < 3)
                {
                    v2 = v2 * 10 + (after[j] - '0');
                    j++; d++;
                }
                if (d > 0 && j == after.Length)
                {
                    target = ip + "-" + v2.ToString();     // 末位范围
                    rest = "";
                    return true;
                }
                string t2, r2;
                if (after.Length > 0 && TryExtractRaw(after, out t2, out r2))
                {
                    target = ip + "-" + t2;
                    rest = r2;
                    return true;
                }
            }

            target = ip;
            rest = seg.Substring(i).Trim();
            return true;
        }
    }
}
