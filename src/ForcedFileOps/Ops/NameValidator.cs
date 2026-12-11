using System;

namespace ForcedFileOps
{
    internal static class NameValidator
    {
        private static readonly string[] Reserved =
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        public static bool Validate(string name, out string error)
        {
            error = null;

            if (string.IsNullOrWhiteSpace(name))
            {
                error = "名称不能为空";
                return false;
            }
            if (name == "." || name == "..")
            {
                error = "名称非法";
                return false;
            }
            if (name.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
            {
                error = "名称含非法字符 \\ / : * ? \" < > |";
                return false;
            }
            foreach (char c in name)
            {
                if (c < 32)
                {
                    error = "名称含控制字符";
                    return false;
                }
            }
            if (name.Length > 255)
            {
                error = "名称超过 255 个字符";
                return false;
            }
            if (name.EndsWith(" ", StringComparison.Ordinal) || name.EndsWith(".", StringComparison.Ordinal))
            {
                error = "名称不能以空格或点结尾";
                return false;
            }

            string baseName = name;
            int dot = name.IndexOf('.');
            if (dot >= 0) baseName = name.Substring(0, dot);
            if (Array.Exists(Reserved, r => string.Equals(r, baseName, StringComparison.OrdinalIgnoreCase)))
            {
                error = "保留设备名不能用作名称: " + baseName;
                return false;
            }

            return true;
        }
    }
}
