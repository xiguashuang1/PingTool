using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace PingTool
{
    /// <summary>一个待写入的单元格</summary>
    public class SheetUpdate
    {
        public int Row;        // 1 基行号
        public int Col;        // 1 基列号
        public string Text;    // 文本内容
        public bool IsNumber;  // true 时按数值写入
        public double Number;
    }

    /// <summary>
    /// 在保留原有全部内容（其它工作表、样式、公式）的前提下，
    /// 修改 xlsx 里某个工作表的指定单元格。
    /// </summary>
    public static class XlsxEditor
    {
        private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        /// <summary>
        /// 把更新写回原文件。返回写回后的文件字节；出错时 error 非空。
        /// </summary>
        public static byte[] Apply(byte[] original, string sheetName, List<SheetUpdate> updates, out string error)
        {
            error = null;
            if (original == null || original.Length == 0) { error = "原文件内容为空"; return null; }
            if (updates == null || updates.Count == 0) { error = "没有要写入的内容"; return null; }

            // 1) 把原包里的所有部件读进内存
            var order = new List<string>();
            var parts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            using (MemoryStream ms = new MemoryStream(original, false))
            using (ZipArchive zip = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    order.Add(e.FullName);
                    if (e.FullName.EndsWith("/")) { parts[e.FullName] = new byte[0]; continue; }
                    using (Stream s = e.Open())
                    using (MemoryStream buf = new MemoryStream())
                    {
                        s.CopyTo(buf);
                        parts[e.FullName] = buf.ToArray();
                    }
                }
            }

            // 2) 找到目标工作表对应的部件
            string partName = ResolveSheetPart(parts, sheetName);
            if (partName == null || !parts.ContainsKey(partName))
            {
                error = "找不到工作表 '" + sheetName + "' 对应的文件部件";
                return null;
            }

            // 3) 改工作表 XML
            byte[] sheetBytes = parts[partName];

            XmlDocument doc = new XmlDocument();
            doc.PreserveWhitespace = true;
            using (MemoryStream ms = new MemoryStream(sheetBytes, false)) doc.Load(ms);

            XmlNamespaceManager ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("d", MainNs);

            XmlElement sheetData = doc.SelectSingleNode("//d:sheetData", ns) as XmlElement;
            if (sheetData == null) { error = "工作表结构异常（找不到 sheetData）"; return null; }

            int maxCol = 0;
            for (int i = 0; i < updates.Count; i++)
            {
                SheetUpdate u = updates[i];
                if (u.Row < 1 || u.Col < 1) continue;
                SetCell(doc, ns, sheetData, u.Row, u.Col, u);
                if (u.Col > maxCol) maxCol = u.Col;
            }

            UpdateDimension(doc, ns, maxCol);

            // 4) 重新打包
            using (MemoryStream outMs = new MemoryStream())
            {
                using (ZipArchive outZip = new ZipArchive(outMs, ZipArchiveMode.Create, true))
                {
                    for (int i = 0; i < order.Count; i++)
                    {
                        string name = order[i];
                        ZipArchiveEntry ne = outZip.CreateEntry(name, CompressionLevel.Optimal);
                        using (Stream s = ne.Open())
                        {
                            byte[] data;
                            if (name == partName)
                            {
                                using (MemoryStream x = new MemoryStream())
                                {
                                    doc.Save(x);
                                    data = x.ToArray();
                                }
                            }
                            else
                            {
                                data = parts[name];
                            }
                            s.Write(data, 0, data.Length);
                        }
                    }
                }
                return outMs.ToArray();
            }
        }

        /// <summary>按工作表名查出它在 zip 里的部件路径</summary>
        public static string ResolveSheetPart(Dictionary<string, byte[]> parts, string sheetName)
        {
            byte[] wbBytes;
            if (!parts.TryGetValue("xl/workbook.xml", out wbBytes)) return null;

            var idToName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (MemoryStream ms = new MemoryStream(wbBytes, false))
            using (XmlReader xr = XmlReader.Create(ms))
            {
                while (xr.Read())
                {
                    if (xr.NodeType != XmlNodeType.Element || xr.LocalName != "sheet") continue;
                    string nm = GetAttr(xr, "name");
                    string rid = GetAttr(xr, "id");
                    if (nm != null && rid != null) idToName[nm] = rid;
                }
            }

            string rid2;
            if (!idToName.TryGetValue(sheetName ?? "", out rid2)) return null;

            byte[] relBytes;
            if (!parts.TryGetValue("xl/_rels/workbook.xml.rels", out relBytes)) return null;

            string target = null;
            using (MemoryStream ms = new MemoryStream(relBytes, false))
            using (XmlReader xr = XmlReader.Create(ms))
            {
                while (xr.Read())
                {
                    if (xr.NodeType != XmlNodeType.Element || xr.LocalName != "Relationship") continue;
                    string id = GetAttr(xr, "Id");
                    string tg = GetAttr(xr, "Target");
                    if (id != null && id == rid2 && tg != null) { target = tg; break; }
                }
            }
            if (target == null) return null;

            string entry;
            if (target.StartsWith("/")) entry = target.TrimStart('/');
            else if (target.StartsWith("xl/")) entry = target;
            else entry = "xl/" + target;
            return entry;
        }

        private static string GetAttr(XmlReader xr, string localName)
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

        // ---------------- 单元格写入 ----------------

        private static void SetCell(XmlDocument doc, XmlNamespaceManager ns, XmlElement sheetData,
                                    int rowNum, int colNum, SheetUpdate u)
        {
            XmlElement row = FindRow(doc, sheetData, rowNum);
            if (row == null)
            {
                row = doc.CreateElement("row", MainNs);
                row.SetAttribute("r", rowNum.ToString());
                InsertRowInOrder(doc, sheetData, row, rowNum);
            }

            string colName = ColName(colNum);
            string cellRef = colName + rowNum.ToString();

            XmlElement cell = FindCell(row, colNum);
            if (cell == null)
            {
                cell = doc.CreateElement("c", MainNs);
                cell.SetAttribute("r", cellRef);
                InsertCellInOrder(doc, row, cell, colNum);
            }

            // 清掉原有内容
            while (cell.HasChildNodes) cell.RemoveChild(cell.FirstChild);
            cell.RemoveAttribute("t");
            cell.RemoveAttribute("s");   // 保留样式更好，这里先去掉避免样式索引错位

            if (u.IsNumber)
            {
                XmlElement v = doc.CreateElement("v", MainNs);
                v.InnerText = u.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                cell.AppendChild(v);
            }
            else
            {
                cell.SetAttribute("t", "inlineStr");
                XmlElement isEl = doc.CreateElement("is", MainNs);
                XmlElement t = doc.CreateElement("t", MainNs);
                XmlAttribute space = doc.CreateAttribute("xml", "space", "http://www.w3.org/XML/1998/namespace");
                space.Value = "preserve";
                t.Attributes.Append(space);
                t.InnerText = u.Text ?? "";
                isEl.AppendChild(t);
                cell.AppendChild(isEl);
            }
        }

        private static XmlElement FindRow(XmlDocument doc, XmlElement sheetData, int rowNum)
        {
            foreach (XmlNode n in sheetData.ChildNodes)
            {
                XmlElement e = n as XmlElement;
                if (e == null || e.LocalName != "row") continue;
                string r = e.GetAttribute("r");
                int rn;
                if (int.TryParse(r, out rn) && rn == rowNum) return e;
            }
            return null;
        }

        private static void InsertRowInOrder(XmlDocument doc, XmlElement sheetData, XmlElement row, int rowNum)
        {
            XmlNode before = null;
            foreach (XmlNode n in sheetData.ChildNodes)
            {
                XmlElement e = n as XmlElement;
                if (e == null || e.LocalName != "row") continue;
                int rn;
                if (int.TryParse(e.GetAttribute("r"), out rn) && rn > rowNum) { before = e; break; }
            }
            if (before != null) sheetData.InsertBefore(row, before);
            else sheetData.AppendChild(row);
        }

        private static XmlElement FindCell(XmlElement row, int colNum)
        {
            foreach (XmlNode n in row.ChildNodes)
            {
                XmlElement e = n as XmlElement;
                if (e == null || e.LocalName != "c") continue;
                int c = ColIndexFromRef(e.GetAttribute("r"));
                if (c == colNum) return e;
            }
            return null;
        }

        private static void InsertCellInOrder(XmlDocument doc, XmlElement row, XmlElement cell, int colNum)
        {
            XmlNode before = null;
            foreach (XmlNode n in row.ChildNodes)
            {
                XmlElement e = n as XmlElement;
                if (e == null || e.LocalName != "c") continue;
                int c = ColIndexFromRef(e.GetAttribute("r"));
                if (c > colNum) { before = e; break; }
            }
            if (before != null) row.InsertBefore(cell, before);
            else row.AppendChild(cell);
        }

        private static void UpdateDimension(XmlDocument doc, XmlNamespaceManager ns, int maxCol)
        {
            if (maxCol <= 0) return;
            XmlElement dim = doc.SelectSingleNode("//d:dimension", ns) as XmlElement;
            if (dim == null) return;
            string refr = dim.GetAttribute("ref");
            if (string.IsNullOrEmpty(refr)) return;

            string[] parts = refr.Split(':');
            string endRef = parts.Length > 1 ? parts[1] : parts[0];
            int endCol = ColIndexFromRef(endRef);
            int endRow = 0;
            string digits = "";
            for (int i = 0; i < endRef.Length; i++)
            {
                if (endRef[i] >= '0' && endRef[i] <= '9') digits += endRef[i];
                else digits = "";
            }
            int.TryParse(digits, out endRow);

            string startRef = parts[0];
            if (endCol < maxCol) endCol = maxCol;
            dim.SetAttribute("ref", startRef + ":" + ColName(endCol) + endRow.ToString());
        }

        /// <summary>1 基列号 -> 列字母（1 -> A，26 -> Z，27 -> AA）</summary>
        public static string ColName(int colNum)
        {
            string s = "";
            int i = colNum;
            while (i > 0)
            {
                int rem = (i - 1) % 26;
                s = (char)('A' + rem) + s;
                i = (i - 1) / 26;
            }
            return s;
        }

        /// <summary>"BC12" -> 54（1 基列号）；无字母返回 -1</summary>
        public static int ColIndexFromRef(string cellRef)
        {
            if (string.IsNullOrEmpty(cellRef)) return -1;
            int idx = 0, n = 0;
            for (int i = 0; i < cellRef.Length; i++)
            {
                char c = cellRef[i];
                if (c >= 'A' && c <= 'Z') { idx = idx * 26 + (c - 'A' + 1); n++; }
                else if (c >= 'a' && c <= 'z') { idx = idx * 26 + (c - 'a' + 1); n++; }
                else break;
            }
            return n == 0 ? -1 : idx;   // 1 基
        }
    }
}
