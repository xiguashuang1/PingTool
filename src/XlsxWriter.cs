using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PingTool
{
    /// <summary>
    /// 极简 xlsx 写出器：手写 OOXML，用 inlineStr 存字符串，
    /// 不依赖 Excel、不依赖任何第三方库。
    /// </summary>
    public static class XlsxWriter
    {
        /// <summary>把二维字符串表写成 xlsx</summary>
        public static void Write(string path, string sheetName, List<string> headers, List<List<string>> rows)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(path)) File.Delete(path);

            using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                WriteEntry(zip, "[Content_Types].xml", ContentTypesXml());
                WriteEntry(zip, "_rels/.rels", RootRelsXml());
                WriteEntry(zip, "xl/workbook.xml", WorkbookXml(sheetName));
                WriteEntry(zip, "xl/_rels/workbook.xml.rels", WorkbookRelsXml());
                WriteEntry(zip, "xl/styles.xml", StylesXml());
                WriteEntry(zip, "xl/worksheets/sheet1.xml", SheetXml(headers, rows));
            }
        }

        private static void WriteEntry(ZipArchive zip, string name, string content)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (Stream s = entry.Open())
            {
                byte[] data = new UTF8Encoding(false).GetBytes(content);
                s.Write(data, 0, data.Length);
            }
        }

        private static string Esc(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(s.Length + 16);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    case '\'': sb.Append("&apos;"); break;
                    default:
                        // 去掉 XML 1.0 不允许的控制字符
                        if (c < 0x20 && c != '\t' && c != '\n' && c != '\r') break;
                        sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        private static string ContentTypesXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
                "</Types>";
        }

        private static string RootRelsXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                "</Relationships>";
        }

        private static string WorkbookXml(string sheetName)
        {
            string name = Esc(string.IsNullOrEmpty(sheetName) ? "Sheet1" : sheetName);
            if (name.Length > 31) name = name.Substring(0, 31);
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" " +
                "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                "<sheets><sheet name=\"" + name + "\" sheetId=\"1\" r:id=\"rId1\"/></sheets>" +
                "</workbook>";
        }

        private static string WorkbookRelsXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
                "</Relationships>";
        }

        private static string StylesXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                "<fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
                "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill>" +
                "<fill><patternFill patternType=\"gray125\"/></fill></fills>" +
                "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
                "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                "<cellXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs>" +
                "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
                "</styleSheet>";
        }

        private static string SheetXml(List<string> headers, List<List<string>> rows)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            sb.Append("<sheetData>");

            int rowNum = 1;
            if (headers != null && headers.Count > 0)
            {
                sb.Append("<row r=\"").Append(rowNum).Append("\">");
                for (int c = 0; c < headers.Count; c++)
                {
                    sb.Append(Cell(XlsxReader.ColName(c), rowNum, headers[c], true));
                }
                sb.Append("</row>");
                rowNum++;
            }

            if (rows != null)
            {
                for (int r = 0; r < rows.Count; r++)
                {
                    List<string> row = rows[r];
                    if (row == null) continue;
                    sb.Append("<row r=\"").Append(rowNum).Append("\">");
                    for (int c = 0; c < row.Count; c++)
                    {
                        sb.Append(Cell(XlsxReader.ColName(c), rowNum, row[c], true));
                    }
                    sb.Append("</row>");
                    rowNum++;
                }
            }

            sb.Append("</sheetData></worksheet>");
            return sb.ToString();
        }

        private static string Cell(string colName, int rowNum, string value, bool asText)
        {
            string ref1 = colName + rowNum.ToString(CultureInfo.InvariantCulture);
            if (value == null) value = "";
            // 纯数字写成真正的数值单元格，Excel 里才能直接排序/求平均
            double num;
            if (IsNumeric(value) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out num))
                return "<c r=\"" + ref1 + "\"><v>" + value + "</v></c>";
            return "<c r=\"" + ref1 + "\" t=\"inlineStr\"><is><t xml:space=\"preserve\">" + Esc(value) + "</t></is></c>";
        }

        private static bool IsNumeric(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            bool hasDigit = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '0' && c <= '9') { hasDigit = true; continue; }
                if (c == '.' || c == '-' || c == '+' || c == 'e' || c == 'E') continue;
                return false;
            }
            return hasDigit;
        }
    }
}
