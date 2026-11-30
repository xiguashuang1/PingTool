using System;
using System.IO;
using System.Reflection;
using System.Text;

// 列出 exe 里嵌入的资源（验证收款码与版本信息确实嵌进去了）
class ResChk
{
    static void Main(string[] a)
    {
        try
        {
            Assembly asm = Assembly.LoadFrom(a[0]);
            foreach (string n in asm.GetManifestResourceNames())
            {
                using (Stream s = asm.GetManifestResourceStream(n))
                {
                    int len = 0;
                    string extra = "";
                    if (s != null)
                    {
                        len = (int)s.Length;
                        if (n == "PingTool.buildinfo")
                        {
                            s.Position = 0;
                            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                                extra = "   -> " + sr.ReadToEnd().Trim();
                        }
                    }
                    Console.WriteLine("  " + n + "   " + len + " bytes" + extra);
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("  ERROR: " + ex.GetType().Name);
        }
    }
}
