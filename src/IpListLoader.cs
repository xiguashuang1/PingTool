using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PingTool
{
    /// <summary>加载后的目标清单</summary>
    public class LoadedTargets
    {
        public List<string> Addresses = new List<string>();
        public List<string> Remarks = new List<string>();
        public string SourceName = "";
        public string SheetName = "";
        public int ColumnIndex = -1;      // 0 基，第一个 IP 列
        public string ColumnName = "";   // 列字母，如 "A"
        /// <summary>所有被选中的 IP 列（0 基）。一张表里可能有多个 IP 列</summary>
        public List<int> ColumnIndexes = new List<int>();

        /// <summary>每个地址在原表里的行号（0 基），-1 表示无法对应。用于回写结果</summary>
        public List<int> SrcRows = new List<int>();

        /// <summary>每个地址在原表里的列号（0 基），-1 表示无法对应。用于回写结果</summary>
        public List<int> SrcCols = new List<int>();
        public int TotalRows = 0;
        public int SkippedInvalid = 0;
        public int DuplicatesRemoved = 0;
        public int ExpandedFromRanges = 0;
        public List<string> Warnings = new List<string>();

        /// <summary>各工作表扫描到的地址数量，排查问题时用</summary>
        public string SheetScanInfo = "";

        /// <summary>工作表是否为自动挑选</summary>
        public bool SheetAutoSelected;

        public int Count { get { return Addresses.Count; } }
    }

    /// <summary>
    /// 统一入口：把 txt / csv / xlsx / 粘贴文本 解析成目标地址清单。
    /// </summary>
    public static class IpListLoader
    {
        /// <summary>选工作表时，每个表最多扫描多少行（够判断表内是否有地址即可）</summary>
        private const int SheetScanRowLimit = 300;

        // ------------------------------------------------------------------
        // 文本 / 粘贴
        // ------------------------------------------------------------------
        public static LoadedTargets FromText(string text)
        {
            var res = new LoadedTargets();
            res.SourceName = "粘贴文本";
            res.ColumnIndex = -1;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] lines = (text ?? "").Split(new string[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = TargetExtractor.Normalize(lines[i]);
                if (line.Length == 0) continue;
                if (line.StartsWith("#") || line.StartsWith("//")) continue;

                int hash = line.IndexOf('#');
                if (hash >= 0) line = TargetExtractor.Normalize(line.Substring(0, hash));
                if (line.Length == 0) continue;

                CellParse cp = TargetExtractor.Parse(line);
                if (cp.Targets.Count == 0)
                {
                    res.SkippedInvalid++;
                    if (res.Warnings.Count < 50) res.Warnings.Add("无法识别为地址的行已跳过: " + line);
                    continue;
                }
                for (int k = 0; k < cp.Targets.Count; k++)
                    AddTarget(res, cp.Targets[k], cp.Remark, seen);
            }
            return res;
        }

        // ------------------------------------------------------------------
        // Excel
        // ------------------------------------------------------------------
        public static LoadedTargets FromFile(string path, string sheetSpec, int colSpec)
        {
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            if (ext == ".xlsx")
                return FromXlsx(path, sheetSpec, colSpec);

            // 自动识别编码（BOM / UTF-8 / GBK），文件被 Excel 打开时也能读
            LoadedTargets r = FromText(FileHelper.ReadAllTextSafe(path));
            r.SourceName = Path.GetFileName(path);
            return r;
        }

        public static LoadedTargets FromXlsx(string path, string sheetSpec, int colSpec)
        {
            var res = new LoadedTargets();
            res.SourceName = Path.GetFileName(path);

            List<XlsxSheetData> sheets = XlsxReader.ReadAll(path);
            if (sheets.Count == 0)
                throw new InvalidOperationException("该 xlsx 里没有找到任何工作表（文件可能是空的，或不是标准 xlsx 格式）。");

            // --- 选工作表 ---
            XlsxSheetData sheet = null;
            var scanInfo = new StringBuilder();

            if (!string.IsNullOrEmpty(sheetSpec))
            {
                int num;
                if (int.TryParse(sheetSpec, NumberStyles.Integer, CultureInfo.InvariantCulture, out num) && num >= 1 && num <= sheets.Count)
                {
                    sheet = sheets[num - 1];
                }
                else
                {
                    for (int i = 0; i < sheets.Count; i++)
                    {
                        if (string.Equals(sheets[i].Name, sheetSpec, StringComparison.OrdinalIgnoreCase))
                        {
                            sheet = sheets[i];
                            break;
                        }
                    }
                }
                if (sheet == null)
                    throw new InvalidOperationException("找不到工作表: " + sheetSpec + "（该文件共有 " + sheets.Count + " 个工作表）");
            }
            else
            {
                // 自动挑地址最多的工作表
                int bestIdx = -1;
                long bestCount = 0;
                for (int i = 0; i < sheets.Count; i++)
                {
                    long c = CountTargets(sheets[i], SheetScanRowLimit);
                    if (scanInfo.Length > 0) scanInfo.Append("，");
                    scanInfo.Append(sheets[i].Name).Append("=").Append(c);
                    if (c > bestCount) { bestCount = c; bestIdx = i; }
                }
                res.SheetScanInfo = scanInfo.ToString();
                sheet = sheets[bestIdx >= 0 ? bestIdx : 0];
                res.SheetAutoSelected = true;
            }

            res.SheetName = sheet.Name;
            res.TotalRows = sheet.Rows.Count;

            // --- 解析全部单元格（缓存） ---
            int maxCols = 0;
            for (int r = 0; r < sheet.Rows.Count; r++)
                if (sheet.Rows[r].Count > maxCols) maxCols = sheet.Rows[r].Count;

            var cache = new Dictionary<string, CellParse>();
            var counts = new int[maxCols];
            for (int r = 0; r < sheet.Rows.Count; r++)
            {
                for (int c = 0; c < sheet.Rows[r].Count; c++)
                {
                    string cell = sheet.Rows[r][c];
                    if (string.IsNullOrEmpty(cell)) continue;
                    CellParse cp = ParseCell(cell);
                    if (cp.Targets.Count == 0) continue;
                    cache[r + "|" + c] = cp;
                    counts[c] += cp.Targets.Count;
                }
            }

            // --- 选列 ---
            // 一张表里可能有多个 IP 列（例如 A座/B座/C座 并列排布），
            // 所以取"地址数够多"的所有列，而不是只取最多的那一列。
            var chosenCols = new List<int>();
            if (colSpec >= 0)
            {
                chosenCols.Add(colSpec);
            }
            else
            {
                int best = 0;
                for (int c = 0; c < maxCols; c++) if (counts[c] > best) best = counts[c];
                if (best == 0)
                {
                    throw new InvalidOperationException(
                        "在工作表『" + sheet.Name + "』里没有找到 IP 地址。"
                        + (res.SheetScanInfo.Length > 0 ? "（各表扫描到的地址数：" + res.SheetScanInfo + "）" : "")
                        + "请确认 IP 是否在文本里，或用 --col 指定列号。");
                }
                // 阈值：至少包含地址最多的那一列；其余列达到它的 40%（且不少于 3 个）也一并纳入
                int threshold = Math.Min(best, Math.Max(3, (int)Math.Ceiling(best * 0.4)));
                for (int c = 0; c < maxCols; c++) if (counts[c] >= threshold) chosenCols.Add(c);
            }

            res.ColumnIndexes = chosenCols;
            res.ColumnIndex = chosenCols.Count > 0 ? chosenCols[0] : -1;
            res.ColumnName = chosenCols.Count > 0 ? XlsxReader.ColName(chosenCols[0]) : "";
            if (chosenCols.Count > 1)
            {
                var names = new List<string>();
                for (int i = 0; i < chosenCols.Count; i++) names.Add(XlsxReader.ColName(chosenCols[i]));
                res.ColumnName = string.Join("、", names.ToArray());
            }

            // --- 提取 ---
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int r = 0; r < sheet.Rows.Count; r++)
            {
                for (int ci = 0; ci < chosenCols.Count; ci++)
                {
                    int chosen = chosenCols[ci];
                    CellParse cp;
                    if (!cache.TryGetValue(r + "|" + chosen, out cp))
                    {
                        string raw = CellAt(sheet, r, chosen);
                        if (string.IsNullOrEmpty(raw)) continue;
                        res.SkippedInvalid++;
                        continue;
                    }

                    // 备注 = 本格里的说明 + 右侧相邻列的文字
                    string remark = cp.Remark;
                    string next = CellAt(sheet, r, chosen + 1);
                    if (!string.IsNullOrEmpty(next))
                    {
                        CellParse np = ParseCell(next);
                        string note = np.Targets.Count == 0 ? TargetExtractor.Normalize(next) : np.Remark;
                        if (note.Length > 0)
                            remark = remark.Length > 0 ? remark + " / " + note : note;
                    }

                    for (int k = 0; k < cp.Targets.Count; k++)
                        AddTarget(res, cp.Targets[k], remark, seen, r, chosen);
                }
            }
            return res;
        }

        private static string CellAt(XlsxSheetData sheet, int row, int col)
        {
            if (row < 0 || row >= sheet.Rows.Count) return "";
            List<string> r = sheet.Rows[row];
            if (col < 0 || col >= r.Count) return "";
            return r[col] == null ? "" : r[col];
        }

        /// <summary>
        /// 解析单元格；如果是 Excel 存成数字的 IP（3232235777）也还原成点分十进制。
        /// </summary>
        private static CellParse ParseCell(string cell)
        {
            CellParse cp = TargetExtractor.Parse(cell);
            if (cp.Targets.Count == 0)
            {
                string numIp = TextParser.TryNumberToIp(cell);
                if (numIp != null)
                {
                    cp = new CellParse();
                    cp.Targets.Add(numIp);
                }
            }
            return cp;
        }

        /// <summary>统计一个工作表里能识别出的地址数量（最多扫 limit 行）</summary>
        public static long CountTargets(XlsxSheetData sheet, int limit)
        {
            long n = 0;
            int rows = Math.Min(sheet.Rows.Count, limit);
            for (int r = 0; r < rows; r++)
            {
                List<string> row = sheet.Rows[r];
                for (int c = 0; c < row.Count; c++)
                {
                    if (string.IsNullOrEmpty(row[c])) continue;
                    n += ParseCell(row[c]).Targets.Count;
                }
            }
            return n;
        }

        // ------------------------------------------------------------------
        // 公共
        // ------------------------------------------------------------------
        private static void AddTarget(LoadedTargets res, string addressField, string remark, HashSet<string> seen,
                                      int srcRow = -1, int srcCol = -1)
        {
            if (string.IsNullOrEmpty(addressField)) return;

            string addr = addressField.Trim();
            if (addr.Length == 0) return;

            string err;
            List<string> expanded = TextParser.Expand(addr, out err);
            if (err != null)
            {
                res.SkippedInvalid++;
                res.Warnings.Add("无法解析: " + addr + " (" + err + ")");
                return;
            }
            if (expanded.Count == 0)
            {
                res.SkippedInvalid++;
                return;
            }
            if (expanded.Count > 1) res.ExpandedFromRanges++;

            for (int i = 0; i < expanded.Count; i++)
            {
                string a = expanded[i];
                if (!TextParser.IsValidTarget(a))
                {
                    res.SkippedInvalid++;
                    if (res.Warnings.Count < 50)
                        res.Warnings.Add("非法地址已跳过: " + a);
                    continue;
                }
                if (!seen.Add(a))
                {
                    res.DuplicatesRemoved++;
                    continue;
                }
                res.Addresses.Add(a);
                res.Remarks.Add(remark);
                // 网段展开出来的多个地址只把第一个对应回原单元格
                res.SrcRows.Add(i == 0 ? srcRow : -1);
                res.SrcCols.Add(i == 0 ? srcCol : -1);
            }
        }
    }
}
