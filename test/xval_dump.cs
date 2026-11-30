using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PingTool;

// 把本工具的 xlsx 解析结果导出，供外部独立实现（openpyxl）逐格比对。
// 属于交叉验证工具链的一部分，随仓库保留。
class XvalDump
{
    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        string path = args[0];
        string outDir = args.Length > 1 ? args[1] : ".";

        List<XlsxSheetData> sheets = XlsxReader.ReadAll(path);
        var sb = new StringBuilder();
        sb.AppendLine("SHEETS\t" + sheets.Count);
        for (int i = 0; i < sheets.Count; i++)
        {
            XlsxSheetData s = sheets[i];
            sb.AppendLine("SHEET\t" + i + "\t" + s.Name + "\tROWS\t" + s.Rows.Count);
            for (int r = 0; r < s.Rows.Count; r++)
            {
                List<string> row = s.Rows[r];
                var cells = new List<string>();
                for (int c = 0; c < row.Count; c++)
                {
                    string v = row[c] ?? "";
                    v = v.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
                    cells.Add(v);
                }
                sb.AppendLine("ROW\t" + s.Name + "\t" + (r + 1) + "\t" + string.Join("\t", cells.ToArray()));
            }
        }

        // 工具识别出的地址清单
        LoadedTargets lt = IpListLoader.FromFile(path, null, -1);
        sb.AppendLine("LOAD\t" + lt.SheetName + "\t" + lt.ColumnName + "\t" + lt.Count);
        for (int i = 0; i < lt.Addresses.Count; i++)
            sb.AppendLine("ADDR\t" + lt.Addresses[i] + "\t" + (lt.Remarks.Count > i ? lt.Remarks[i] : ""));

        File.WriteAllText(Path.Combine(outDir, "xval_dump.tsv"), sb.ToString(), new UTF8Encoding(false));
        Console.WriteLine("dumped " + lt.Count + " addresses from sheet '" + lt.SheetName + "' col " + lt.ColumnName);
    }
}
