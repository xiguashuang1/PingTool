using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PingTool
{
    /// <summary>
    /// 控制台输出封装。
    /// 目标是「真实控制台」时直接调 WriteConsoleW（Unicode API），
    /// 完全绕开系统代码页，英文 / 中文 Windows 上中文都能正常显示；
    /// 输出被重定向到文件或管道时，写 UTF-8 字节。
    /// </summary>
    public static class Out
    {
        private const int STD_OUTPUT_HANDLE = -11;
        private const int STD_ERROR_HANDLE = -12;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetConsoleMode(IntPtr hConsoleHandle, out uint lpMode);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool WriteConsoleW(IntPtr hConsoleOutput, char[] lpBuffer, int nCharsToWrite, out int lpCharsWritten, IntPtr lpReserved);

        private static readonly IntPtr OutHandle = GetStdHandle(STD_OUTPUT_HANDLE);
        private static readonly IntPtr ErrHandle = GetStdHandle(STD_ERROR_HANDLE);

        private static readonly bool OutIsConsole = IsConsole(OutHandle);
        private static readonly bool ErrIsConsole = IsConsole(ErrHandle);

        private static readonly Stream OutStream = SafeOpenStandardOutput();
        private static readonly Stream ErrStream = SafeOpenStandardError();

        private static bool IsConsole(IntPtr h)
        {
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return false;
            uint mode;
            return GetConsoleMode(h, out mode);
        }

        private static Stream SafeOpenStandardOutput()
        {
            try { return Console.OpenStandardOutput(); } catch { return Stream.Null; }
        }

        private static Stream SafeOpenStandardError()
        {
            try { return Console.OpenStandardError(); } catch { return Stream.Null; }
        }

        public static void Write(string s)
        {
            if (s == null) return;
            if (OutIsConsole)
            {
                char[] buf = s.ToCharArray();
                int written;
                WriteConsoleW(OutHandle, buf, buf.Length, out written, IntPtr.Zero);
            }
            else
            {
                byte[] b = new UTF8Encoding(false).GetBytes(s);
                OutStream.Write(b, 0, b.Length);
                OutStream.Flush();
            }
        }

        public static void WriteLine()
        {
            Write("\r\n");
        }

        public static void WriteLine(string s)
        {
            Write(s);
            Write("\r\n");
        }

        public static void WriteLine(string format, params object[] args)
        {
            WriteLine(string.Format(format, args));
        }

        public static void ErrorLine(string s)
        {
            if (s == null) return;
            if (ErrIsConsole)
            {
                char[] buf = s.ToCharArray();
                int written;
                WriteConsoleW(ErrHandle, buf, buf.Length, out written, IntPtr.Zero);
            }
            else
            {
                byte[] b = new UTF8Encoding(false).GetBytes(s);
                ErrStream.Write(b, 0, b.Length);
                ErrStream.Flush();
            }
        }

        public static void ErrorLine(string format, params object[] args)
        {
            ErrorLine(string.Format(format, args));
        }
    }
}
