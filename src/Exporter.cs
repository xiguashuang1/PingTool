using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PingTool
{
    /// <summary>结果导出：CSV（UTF-8 BOM，Excel 直接打开不乱码）与 XLSX</summary>
    public static class Exporter
    {
        public static readonly List<string> Headers = new List<string>()
        {
            "序号", "IP地址", "结果", "最小(ms)", "平均(ms)", "最大(ms)", "丢包(%)", "备注"
        };

        public static List<List<string>> BuildRows(BatchResult batch, IList<string> remarks, bool onlyFail)
        {
            var rows = new List<List<string>>();
            for (int i = 0; i < batch.Rows.Count; i++)
            {
                ProbeResultRow r = batch.Rows[i];
                if (onlyFail && r.Success) continue;
                var row = new List<string>();
                row.Add(r.Index.ToString(CultureInfo.InvariantCulture));
                row.Add(r.Address);
                row.Add(r.StatusText);
                row.Add(r.MinMs < 0 ? "" : r.MinMs.ToString("0", CultureInfo.InvariantCulture));
                row.Add(r.AvgMs < 0 ? "" : r.AvgMs.ToString("0.0", CultureInfo.InvariantCulture));
                row.Add(r.MaxMs < 0 ? "" : r.MaxMs.ToString("0", CultureInfo.InvariantCulture));
                row.Add(r.LossPercent.ToString("0.#", CultureInfo.InvariantCulture));
                string remark = r.Detail;
                // 备注按输入序号对应，避免并发完成后顺序错位
                if (remarks != null && r.Index >= 1 && r.Index <= remarks.Count && remarks[r.Index - 1].Length > 0)
                    remark = remark.Length > 0 ? remark + " / " + remarks[r.Index - 1] : remarks[r.Index - 1];
                row.Add(remark);
                rows.Add(row);
            }
            return rows;
        }

        public static void Export(string path, BatchResult batch, IList<string> remarks, bool onlyFail, bool noHeader)
        {
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            List<List<string>> rows = BuildRows(batch, remarks, onlyFail);
            if (ext == ".xlsx")
            {
                XlsxWriter.Write(path, "检测结果", noHeader ? null : Headers, rows);
            }
            else
            {
                WriteCsv(path, rows, noHeader);
            }
        }

        private static void WriteCsv(string path, List<List<string>> rows, bool noHeader)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var sb = new StringBuilder();
            if (!noHeader)
            {
                for (int i = 0; i < Headers.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(CsvCell(Headers[i]));
                }
                sb.Append("\r\n");
            }
            for (int r = 0; r < rows.Count; r++)
            {
                List<string> row = rows[r];
                for (int c = 0; c < row.Count; c++)
                {
                    if (c > 0) sb.Append(',');
                    sb.Append(CsvCell(row[c]));
                }
                sb.Append("\r\n");
            }

            // UTF-8 with BOM，Excel 双击打开不乱码
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }

        private static string CsvCell(string s)
        {
            if (s == null) return "";
            if (s.IndexOf(',') < 0 && s.IndexOf('"') < 0 && s.IndexOf('\n') < 0 && s.IndexOf('\r') < 0)
                return s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        // ------------------------------------------------------------------
        // 扫描结果的导出
        // ------------------------------------------------------------------
        public static readonly List<string> ScanHeaders = new List<string>()
        {
            "序号", "IP地址", "响应时间(ms)", "状态"
        };

        /// <summary>导出扫描结果（只含在线设备）</summary>
        public static void ExportScan(string path, List<ProbeResultRow> live)
        {
            var rows = new List<List<string>>();
            for (int i = 0; i < live.Count; i++)
            {
                ProbeResultRow r = live[i];
                var row = new List<string>();
                row.Add(r.Index.ToString(CultureInfo.InvariantCulture));
                row.Add(r.Address);
                row.Add(r.AvgMs >= 0 ? r.AvgMs.ToString("0", CultureInfo.InvariantCulture) : "");
                row.Add(r.Success ? "在线" : "无响应");
                rows.Add(row);
            }

            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            if (ext == ".xlsx")
            {
                XlsxWriter.Write(path, "扫描结果", ScanHeaders, rows);
                return;
            }

            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var sb = new StringBuilder();
            for (int i = 0; i < ScanHeaders.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(CsvCell(ScanHeaders[i]));
            }
            sb.Append("\r\n");
            for (int r = 0; r < rows.Count; r++)
            {
                for (int c = 0; c < rows[r].Count; c++)
                {
                    if (c > 0) sb.Append(',');
                    sb.Append(CsvCell(rows[r][c]));
                }
                sb.Append("\r\n");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }

        // ------------------------------------------------------------------
        // ARP 扫描 / 嗅探结果的导出
        // ------------------------------------------------------------------
        public static readonly List<string> ArpHeaders = new List<string>()
        {
            "序号", "IP地址", "MAC地址", "厂商"
        };

        public static void ExportArp(string path, List<ArpEntry> entries)
        {
            var rows = new List<List<string>>();
            for (int i = 0; i < entries.Count; i++)
            {
                ArpEntry e = entries[i];
                var row = new List<string>();
                row.Add((i + 1).ToString(CultureInfo.InvariantCulture));
                row.Add(e.Ip);
                row.Add(e.Mac);
                row.Add(e.Vendor);
                rows.Add(row);
            }
            WriteTable(path, ArpHeaders, rows, "ARP扫描");
        }

        public static readonly List<string> SniffHeaders = new List<string>()
        {
            "源MAC", "目的MAC", "源IP", "目的IP", "协议", "包数", "字节"
        };

        public static void ExportSniff(string path, List<SniffFlow> flows)
        {
            var rows = new List<List<string>>();
            for (int i = 0; i < flows.Count; i++)
            {
                SniffFlow f = flows[i];
                var row = new List<string>();
                row.Add(f.SrcMac);
                row.Add(f.DstMac);
                row.Add(f.SrcIp);
                row.Add(f.DstIp);
                row.Add(f.Proto);
                row.Add(f.Count.ToString(CultureInfo.InvariantCulture));
                row.Add(f.Bytes.ToString(CultureInfo.InvariantCulture));
                rows.Add(row);
            }
            WriteTable(path, SniffHeaders, rows, "嗅探结果");
        }

        /// <summary>按扩展名写出表格（.xlsx 或 .csv）</summary>
        private static void WriteTable(string path, List<string> headers, List<List<string>> rows, string sheetName)
        {
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            if (ext == ".xlsx")
            {
                XlsxWriter.Write(path, sheetName, headers, rows);
                return;
            }

            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var sb = new StringBuilder();
            for (int i = 0; i < headers.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(CsvCell(headers[i]));
            }
            sb.Append("\r\n");
            for (int r = 0; r < rows.Count; r++)
            {
                for (int c = 0; c < rows[r].Count; c++)
                {
                    if (c > 0) sb.Append(',');
                    sb.Append(CsvCell(rows[r][c]));
                }
                sb.Append("\r\n");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }
    }
}
