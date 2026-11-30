using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace PingTool
{
    /// <summary>一个工作表的内容（按行存储，每行是单元格文本）</summary>
    public class XlsxSheetData
    {
        public string Name = "";
        public List<List<string>> Rows = new List<List<string>>();
    }

    /// <summary>
    /// 极简 xlsx 读取器：直接用 zip + xml 解析，不依赖 Excel、不依赖任何第三方库。
    /// 支持 sharedStrings、inlineStr、数字、布尔。
    /// </summary>
    public static class XlsxReader
    {
        public static List<XlsxSheetData> ReadAll(string path)
        {
            // 以共享方式读入内存：文件正被 Excel/WPS 打开时也能读
            return ReadAll(FileHelper.ReadAllBytesSafe(path));
        }

        public static List<XlsxSheetData> ReadAll(byte[] bytes)
        {
            var sheets = new List<XlsxSheetData>();
            using (MemoryStream ms = new MemoryStream(bytes, false))
            using (ZipArchive zip = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                List<string> shared = ReadSharedStrings(zip);

                // workbook.xml -> sheet 名称与 r:id
                var sheetRefs = new List<KeyValuePair<string, string>>();
                XDocumentInfo wd = ReadWorkbook(zip);
                foreach (KeyValuePair<string, string> kv in wd.Sheets)
                    sheetRefs.Add(kv);

                // rels -> r:id 对应的部件路径
                Dictionary<string, string> rels = ReadWorkbookRels(zip);

                foreach (KeyValuePair<string, string> kv in sheetRefs)
                {
                    string part = null;
                    if (!rels.TryGetValue(kv.Value, out part))
                        part = "worksheets/" + kv.Value + ".xml"; // 兜底
                    string entryName = "xl/" + part.TrimStart('/').Replace("/xl/", "");
                    if (part.StartsWith("/xl/")) entryName = part.TrimStart('/');
                    else if (part.StartsWith("xl/")) entryName = part;

                    ZipArchiveEntry entry = zip.GetEntry(entryName);
                    if (entry == null)
                    {
                        // 再兜底：按顺序找 worksheets/sheetN.xml
                        entry = zip.GetEntry("xl/worksheets/sheet1.xml");
                        if (entry == null) continue;
                    }
                    XlsxSheetData data = ReadSheet(entry, kv.Key, shared);
                    sheets.Add(data);
                }
            }
            return sheets;
        }

        private class XDocumentInfo
        {
            public List<KeyValuePair<string, string>> Sheets = new List<KeyValuePair<string, string>>();
        }

        private static Dictionary<string, string> ReadWorkbookRels(ZipArchive zip)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            ZipArchiveEntry e = zip.GetEntry("xl/_rels/workbook.xml.rels");
            if (e == null) return map;
            using (Stream s = e.Open())
            using (XmlReader xr = XmlReader.Create(s))
            {
                while (xr.Read())
                {
                    if (xr.NodeType == XmlNodeType.Element && xr.LocalName == "Relationship")
                    {
                        string id = Attr(xr, "Id");
                        string target = Attr(xr, "Target");
                        if (id != null && target != null) map[id] = target;
                    }
                }
            }
            return map;
        }

        private static XDocumentInfo ReadWorkbook(ZipArchive zip)
        {
            var info = new XDocumentInfo();
            ZipArchiveEntry e = zip.GetEntry("xl/workbook.xml");
            if (e == null) return info;
            using (Stream s = e.Open())
            using (XmlReader xr = XmlReader.Create(s))
            {
                while (xr.Read())
                {
                    if (xr.NodeType == XmlNodeType.Element && xr.LocalName == "sheet")
                    {
                        string name = Attr(xr, "name");
                        string rid = Attr(xr, "id");
                        info.Sheets.Add(new KeyValuePair<string, string>(name ?? "", rid ?? ""));
                    }
                }
            }
            return info;
        }

        private static string Attr(XmlReader xr, string localName)
        {
            if (xr.AttributeCount == 0) return null;
            for (int i = 0; i < xr.AttributeCount; i++)
            {
                xr.MoveToAttribute(i);
                if (xr.LocalName == localName)
                {
                    string v = xr.Value;
                    xr.MoveToElement();
                    return v;
                }
            }
            xr.MoveToElement();
            return null;
        }

        /// <summary>
        /// 读取 sharedStrings.xml。
        /// 注意：Excel / WPS 保存的 xlsx 用的都是共享字符串（t="s"），
        /// 这里必须逐个 &lt;si&gt; 解析出文本，否则单元格只剩下索引号。
        /// </summary>
        private static List<string> ReadSharedStrings(ZipArchive zip)
        {
            var list = new List<string>();
            ZipArchiveEntry e = zip.GetEntry("xl/sharedStrings.xml");
            if (e == null) return list;

            using (Stream s = e.Open())
            using (XmlReader xr = XmlReader.Create(s))
            {
                while (xr.Read())
                {
                    if (xr.NodeType != XmlNodeType.Element || xr.LocalName != "si") continue;

                    // 用子树读取器，把 <si> 内部整体交给它处理，
                    // 避免 ReadElementContentAsString 把 </si> 结束标签吃掉
                    var sb = new StringBuilder();
                    using (XmlReader sub = xr.ReadSubtree())
                    {
                        while (sub.Read())
                        {
                            if (sub.NodeType != XmlNodeType.Element || sub.LocalName != "t") continue;
                            if (sub.IsEmptyElement) continue;
                            sb.Append(sub.ReadElementContentAsString());
                        }
                    }
                    list.Add(sb.ToString());
                }
            }
            return list;
        }

        private static XlsxSheetData ReadSheet(ZipArchiveEntry entry, string name, List<string> shared)
        {
            var data = new XlsxSheetData();
            data.Name = name;

            List<string> curRow = null;
            int curRowNum = 0;
            int autoCol = 0;

            using (Stream s = entry.Open())
            using (XmlReader xr = XmlReader.Create(s))
            {
                while (xr.Read())
                {
                    if (xr.NodeType == XmlNodeType.Element && xr.LocalName == "row")
                    {
                        curRow = new List<string>();
                        string r = Attr(xr, "r");
                        int rn;
                        if (r != null && int.TryParse(r, NumberStyles.Integer, CultureInfo.InvariantCulture, out rn) && rn > 0)
                            curRowNum = rn;
                        else
                            curRowNum = data.Rows.Count + 1;
                        autoCol = 0;
                    }
                    else if (xr.NodeType == XmlNodeType.Element && xr.LocalName == "c")
                    {
                        if (curRow == null) { curRow = new List<string>(); curRowNum = data.Rows.Count + 1; }

                        string cref = Attr(xr, "r");
                        string ctype = Attr(xr, "t");
                        int col = ColIndexFromRef(cref);
                        if (col < 0) { col = autoCol; }
                        autoCol = col + 1;

                        string raw = "";
                        if (!xr.IsEmptyElement)
                        {
                            int cellDepth = xr.Depth;
                            while (!xr.EOF)
                            {
                                if (xr.NodeType == XmlNodeType.EndElement && xr.LocalName == "c" && xr.Depth == cellDepth)
                                    break;
                                if (xr.NodeType == XmlNodeType.Element && (xr.LocalName == "v" || xr.LocalName == "t"))
                                {
                                    if (xr.IsEmptyElement) { /* 空值 */ }
                                    else raw = xr.ReadElementContentAsString();
                                    continue;
                                }
                                if (!xr.Read()) break;
                            }
                        }

                        string value = raw;
                        if (!string.IsNullOrEmpty(ctype) && ctype == "s")
                        {
                            int idx;
                            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx) &&
                                idx >= 0 && idx < shared.Count)
                                value = shared[idx];
                        }
                        else if (!string.IsNullOrEmpty(ctype) && ctype == "b")
                        {
                            value = raw == "1" ? "TRUE" : "FALSE";
                        }

                        while (curRow.Count < col) curRow.Add("");
                        if (curRow.Count == col) curRow.Add(value);
                        else curRow[col] = value;
                    }
                    else if (xr.NodeType == XmlNodeType.EndElement && xr.LocalName == "row")
                    {
                        if (curRow != null)
                        {
                            while (data.Rows.Count < curRowNum - 1) data.Rows.Add(new List<string>());
                            if (data.Rows.Count == curRowNum - 1) data.Rows.Add(curRow);
                            else data.Rows[curRowNum - 1] = curRow;
                        }
                        curRow = null;
                    }
                }
            }
            return data;
        }

        /// <summary>"BC12" -> 54（0 基列号）；无字母返回 -1</summary>
        public static int ColIndexFromRef(string cellRef)
        {
            if (string.IsNullOrEmpty(cellRef)) return -1;
            int idx = 0;
            int n = 0;
            for (int i = 0; i < cellRef.Length; i++)
            {
                char c = cellRef[i];
                if (c >= 'A' && c <= 'Z') { idx = idx * 26 + (c - 'A' + 1); n++; }
                else if (c >= 'a' && c <= 'z') { idx = idx * 26 + (c - 'a' + 1); n++; }
                else break;
            }
            return n == 0 ? -1 : idx - 1;
        }

        /// <summary>0 基列号 -> "A" / "AB"</summary>
        public static string ColName(int index)
        {
            string s = "";
            int i = index + 1;
            while (i > 0)
            {
                int rem = (i - 1) % 26;
                s = (char)('A' + rem) + s;
                i = (i - 1) / 26;
            }
            return s;
        }
    }
}
