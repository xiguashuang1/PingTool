using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace PingTool
{
    /// <summary>回写结果报告</summary>
    public class WriteBackReport
    {
        public string BackupPath = "";
        public string ResultColumn = "";
        public string LatencyColumn = "";
        public string TimeColumn = "";
        public int UpdatedRows;
        public int SkippedRows;
        public string Timestamp = "";
        public bool ReusedStatusColumn;
    }

    /// <summary>
    /// 把检测结果写回原 xlsx 工作表，并记录检测时间。
    /// 原文件会自动先备份一份。
    /// </summary>
    public static class WriteBack
    {
        private static readonly string[] ResultHeaders = { "状态", "检测结果", "连通状态", "结果", "ping结果", "PING结果" };
        private static readonly string[] LatencyHeaders = { "延迟", "延迟(ms)", "平均延迟", "丢包率", "丢包(%)" };
        private static readonly string[] TimeHeaders = { "检测时间", "测试时间", "测试日期", "检测日期" };

        public static WriteBackReport ApplyToFile(string path, string sheetName, BatchResult batch,
                                                   LoadedTargets loaded, out string error)
        {
            error = null;
            var rep = new WriteBackReport();

            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                error = "找不到原文件: " + path;
                return null;
            }
            if (batch == null || batch.Rows.Count == 0)
            {
                error = "没有检测结果可写回";
                return null;
            }

            byte[] original = FileHelper.ReadAllBytesSafe(path);

            // 读一遍原表，用于识别表头和已有列
            List<XlsxSheetData> sheets = XlsxReader.ReadAll(original);
            XlsxSheetData sheet = null;
            for (int i = 0; i < sheets.Count; i++)
            {
                if (string.Equals(sheets[i].Name, sheetName, StringComparison.OrdinalIgnoreCase)) { sheet = sheets[i]; break; }
            }
            if (sheet == null)
            {
                error = "原文件里找不到工作表: " + sheetName;
                return null;
            }

            // 表头行 = 第一个有 IP 的行的上一行
            int minSrcRow = int.MaxValue;
            for (int i = 0; i < batch.Rows.Count; i++)
            {
                int idx = batch.Rows[i].Index - 1;
                if (idx < 0 || idx >= loaded.SrcRows.Count) continue;
                if (loaded.SrcRows[idx] >= 0 && loaded.SrcRows[idx] < minSrcRow) minSrcRow = loaded.SrcRows[idx];
            }
            int headerRow = minSrcRow == int.MaxValue ? -1 : minSrcRow - 1;   // 0 基；-1 表示没有表头

            int maxUsedCol = 0;
            for (int r = 0; r < sheet.Rows.Count; r++)
                if (sheet.Rows[r].Count > maxUsedCol) maxUsedCol = sheet.Rows[r].Count;

            // 找已有列（0 基），没有就追加到末尾
            int resultCol = FindHeaderColumn(sheet, headerRow, ResultHeaders);
            int latencyCol = FindHeaderColumn(sheet, headerRow, LatencyHeaders);
            int timeCol = FindHeaderColumn(sheet, headerRow, TimeHeaders);

            int nextCol = maxUsedCol;
            if (resultCol < 0) { resultCol = nextCol; nextCol++; }
            if (latencyCol < 0) { latencyCol = nextCol; nextCol++; }
            if (timeCol < 0) { timeCol = nextCol; nextCol++; }
            rep.ReusedStatusColumn = resultCol < maxUsedCol;

            // 组装写入内容
            var updates = new List<SheetUpdate>();
            string ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            rep.Timestamp = ts;

            if (headerRow >= 0)
            {
                AddText(updates, headerRow + 1, resultCol + 1, "状态");
                AddText(updates, headerRow + 1, latencyCol + 1, "延迟(ms)");
                AddText(updates, headerRow + 1, timeCol + 1, "检测时间");
            }

            for (int i = 0; i < batch.Rows.Count; i++)
            {
                ProbeResultRow row = batch.Rows[i];
                int idx = row.Index - 1;
                if (idx < 0 || idx >= loaded.SrcRows.Count) { rep.SkippedRows++; continue; }
                int srcRow = loaded.SrcRows[idx];
                int srcCol = loaded.SrcCols[idx];
                if (srcRow < 0 || srcCol < 0) { rep.SkippedRows++; continue; }

                int excelRow = srcRow + 1;    // 1 基
                AddText(updates, excelRow, resultCol + 1, row.Success ? "通" : "不通");
                if (row.AvgMs >= 0)
                    AddNumber(updates, excelRow, latencyCol + 1, row.AvgMs);
                AddText(updates, excelRow, timeCol + 1, ts);
                rep.UpdatedRows++;
            }

            if (updates.Count == 0)
            {
                error = "没有可写回的行（地址与原表单元格的对应关系丢失）";
                return null;
            }

            // 应用修改
            string applyErr;
            byte[] modified = XlsxEditor.Apply(original, sheetName, updates, out applyErr);
            if (modified == null)
            {
                error = "写回失败: " + applyErr;
                return null;
            }

            // 备份原文件
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                string name = Path.GetFileNameWithoutExtension(path);
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                string backup = Path.Combine(dir, name + "_备份_" + stamp + Path.GetExtension(path));
                File.WriteAllBytes(backup, original);
                rep.BackupPath = backup;
            }
            catch (Exception ex)
            {
                error = "备份失败（已中止写回）: " + ex.Message;
                return null;
            }

            try
            {
                File.WriteAllBytes(path, modified);
            }
            catch (Exception ex)
            {
                error = "写入原文件失败（可能文件正被 Excel/WPS 独占，或没有写权限）: " + ex.Message;
                return null;
            }

            rep.ResultColumn = XlsxEditor.ColName(resultCol + 1);
            rep.LatencyColumn = XlsxEditor.ColName(latencyCol + 1);
            rep.TimeColumn = XlsxEditor.ColName(timeCol + 1);
            return rep;
        }

        private static void AddText(List<SheetUpdate> list, int row, int col, string text)
        {
            list.Add(new SheetUpdate { Row = row, Col = col, Text = text, IsNumber = false });
        }

        private static void AddNumber(List<SheetUpdate> list, int row, int col, double v)
        {
            list.Add(new SheetUpdate { Row = row, Col = col, IsNumber = true, Number = v });
        }

        private static int FindHeaderColumn(XlsxSheetData sheet, int headerRow, string[] names)
        {
            if (headerRow < 0 || headerRow >= sheet.Rows.Count) return -1;
            List<string> row = sheet.Rows[headerRow];
            for (int c = 0; c < row.Count; c++)
            {
                string h = (row[c] ?? "").Trim();
                if (h.Length == 0) continue;
                for (int i = 0; i < names.Length; i++)
                {
                    if (string.Equals(h, names[i], StringComparison.OrdinalIgnoreCase)) return c;
                }
            }
            return -1;
        }
    }
}
