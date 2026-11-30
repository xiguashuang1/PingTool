using System;
using System.IO;
using System.Text;

namespace PingTool
{
    /// <summary>
    /// 文件读取辅助。
    /// 关键点：用 FileShare.ReadWrite 打开，
    /// 这样即使表格正被 Excel / WPS 打开着，也能正常读取。
    /// </summary>
    public static class FileHelper
    {
        public static byte[] ReadAllBytesSafe(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            using (MemoryStream ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                return ms.ToArray();
            }
        }

        /// <summary>读取文本，自动识别 UTF-8 / UTF-16 / GBK(ANSI) 编码与 BOM</summary>
        public static string ReadAllTextSafe(string path)
        {
            return DecodeText(ReadAllBytesSafe(path));
        }

        public static string DecodeText(byte[] b)
        {
            if (b == null || b.Length == 0) return "";

            // BOM
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
                return new UTF8Encoding(false).GetString(b, 3, b.Length - 3);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE)
                return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);

            // 无 BOM：先按严格 UTF-8 试，失败再按系统 ANSI(GBK) 试
            try
            {
                return new UTF8Encoding(false, true).GetString(b);
            }
            catch (DecoderFallbackException)
            {
                try
                {
                    return Encoding.GetEncoding(936).GetString(b);
                }
                catch (Exception)
                {
                    return Encoding.Default.GetString(b);
                }
            }
        }
    }
}
