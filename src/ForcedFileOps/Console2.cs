using System;
using System.IO;

namespace ForcedFileOps
{
    /// <summary>
    /// WinExe 没有控制台：stdout 被父进程重定向时照常可用，否则写入静默丢弃。
    /// --log 额外给一份文件副本，供无控制台的自动化场景取证。
    /// </summary>
    internal static class Console2
    {
        private static string _logPath;

        public static void SetLog(string path)
        {
            _logPath = string.IsNullOrEmpty(path) ? null : path;
            if (_logPath != null)
            {
                try
                {
                    string dir = Path.GetDirectoryName(_logPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                }
                catch
                {
                    // 日志不可写不影响主流程
                }
            }
        }

        public static void WriteLine(string text)
        {
            Write(text + Environment.NewLine);
        }

        public static void Write(string text)
        {
            try
            {
                Console.Out.Write(text);
                Console.Out.Flush();
            }
            catch
            {
                // 没有 stdout（WinExe 从 Explorer 启动）时忽略
            }

            if (_logPath == null) return;
            try
            {
                File.AppendAllText(_logPath, text);
            }
            catch
            {
                // 同上
            }
        }
    }
}
