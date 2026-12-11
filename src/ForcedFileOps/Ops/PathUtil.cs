using System;
using System.IO;

namespace ForcedFileOps
{
    internal static class PathUtil
    {
        /// <summary>P/Invoke 一律走 \\?\ 形式，绕过 MAX_PATH。</summary>
        public static string Ext(string path)
        {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            if (path.StartsWith(@"\\.\", StringComparison.Ordinal)) return path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        public static bool SamePath(string a, string b)
        {
            return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        public static string Combine(string directory, string name)
        {
            return Path.Combine(directory.TrimEnd('\\') + "\\", name);
        }
    }
}
