using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PingTool
{
    /// <summary>控制台工具：挂接父控制台（GUI 模式下隐藏控制台）、表格排版</summary>
    public static class ConsoleUtil
    {
        private const int STD_OUTPUT_HANDLE = -11;
        private const int STD_ERROR_HANDLE = -12;
        private const uint ATTACH_PARENT_PROCESS = 0xFFFFFFFF;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(uint dwProcessId);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AllocConsole();
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeConsole();
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        /// <summary>
        /// 确保进程有可用的标准输出。GUI 启动（无参数）时不需要控制台；
        /// 命令行模式下若没有有效句柄（被资源管理器启动 / 无父控制台），则挂接或新建控制台。
        /// </summary>
        /// <summary>返回 true 表示本次是新建的控制台（进程被资源管理器直接启动）</summary>
        public static bool EnsureConsole()
        {
            if (HasValidStdHandle()) return false;

            bool created = false;
            if (!AttachConsole(ATTACH_PARENT_PROCESS))
            {
                created = AllocConsole();
            }
            ReopenStreams();
            return created;
        }

        /// <summary>GUI 模式下释放控制台，避免多出一个黑窗口</summary>
        public static void ReleaseConsole()
        {
            FreeConsole();
        }

        private static bool HasValidStdHandle()
        {
            IntPtr h = GetStdHandle(STD_OUTPUT_HANDLE);
            return h != IntPtr.Zero && h != new IntPtr(-1);
        }

        private static void ReopenStreams()
        {
            try
            {
                Stream stdout = Console.OpenStandardOutput();
                Console.SetOut(new StreamWriter(stdout, new UTF8Encoding(false)) { AutoFlush = true });
            }
            catch { }
            try
            {
                Stream stderr = Console.OpenStandardError();
                Console.SetError(new StreamWriter(stderr, new UTF8Encoding(false)) { AutoFlush = true });
            }
            catch { }
            try
            {
                Stream stdin = Console.OpenStandardInput();
                Console.SetIn(new StreamReader(stdin, Encoding.UTF8));
            }
            catch { }
        }

        /// <summary>字符串显示宽度（中文等全角字符按 2 计）</summary>
        public static int DisplayWidth(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int w = 0;
            for (int i = 0; i < s.Length; i++)
                w += IsWide(s[i]) ? 2 : 1;
            return w;
        }

        public static bool IsWide(char c)
        {
            int u = c;
            return (u >= 0x1100 && u <= 0x115F) ||
                   (u >= 0x2E80 && u <= 0xA4CF) ||
                   (u >= 0xAC00 && u <= 0xD7A3) ||
                   (u >= 0xF900 && u <= 0xFAFF) ||
                   (u >= 0xFE30 && u <= 0xFE6F) ||
                   (u >= 0xFF00 && u <= 0xFF60) ||
                   (u >= 0xFFE0 && u <= 0xFFE6);
        }

        public static string PadRight(string s, int width)
        {
            s = s ?? "";
            int w = DisplayWidth(s);
            if (w >= width) return s;
            return s + new string(' ', width - w);
        }

        public static string PadLeft(string s, int width)
        {
            s = s ?? "";
            int w = DisplayWidth(s);
            if (w >= width) return s;
            return new string(' ', width - w) + s;
        }

        /// <summary>按显示宽度截断，超长用 … 结尾</summary>
        public static string Truncate(string s, int width)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (DisplayWidth(s) <= width) return s;
            var sb = new StringBuilder();
            int w = 0;
            for (int i = 0; i < s.Length; i++)
            {
                int cw = IsWide(s[i]) ? 2 : 1;
                if (w + cw > width - 1) break;
                sb.Append(s[i]);
                w += cw;
            }
            sb.Append('…');
            return sb.ToString();
        }

        /// <summary>把一行键值对排版成整齐的两列</summary>
        public static void WriteKV(string key, string value)
        {
            Out.WriteLine("  " + PadRight(key, 14) + " : " + value);
        }
    }
}
