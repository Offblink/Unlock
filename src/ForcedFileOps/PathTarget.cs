using System;
using System.IO;

namespace ForcedFileOps
{
    /// <summary>被操作对象的校验结果。构造即完成全部前置拒绝规则（spec §6.1）。</summary>
    internal sealed class PathTarget
    {
        public string FullPath { get; private set; }
        public string Root { get; private set; }
        public bool IsDirectory { get; private set; }
        public bool IsReparsePoint { get; private set; }
        public long Size { get; private set; }

        public string Name
        {
            get
            {
                string trimmed = FullPath.TrimEnd('\\');
                string name = Path.GetFileName(trimmed);
                return string.IsNullOrEmpty(name) ? trimmed : name;
            }
        }

        public string Parent
        {
            get
            {
                string trimmed = FullPath.TrimEnd('\\');
                return Path.GetDirectoryName(trimmed);
            }
        }

        public static bool TryCreate(string raw, ActionKind action, bool allowSystem,
            out PathTarget target, out string error)
        {
            target = null;
            error = null;

            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "路径为空";
                return false;
            }

            string full;
            try
            {
                full = Path.GetFullPath(raw.Trim().Trim('"'));
            }
            catch (Exception ex)
            {
                error = "路径非法: " + ex.Message;
                return false;
            }

            FileAttributes attr;
            try
            {
                attr = File.GetAttributes(full);
            }
            catch (FileNotFoundException)
            {
                error = "对象不存在: " + full;
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                error = "对象不存在: " + full;
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                error = "无权访问: " + full;
                return false;
            }
            catch (Exception ex)
            {
                error = "无法访问: " + ex.Message;
                return false;
            }

            bool isDir = (attr & FileAttributes.Directory) != 0;
            string root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root))
            {
                error = "无法确定所在卷: " + full;
                return false;
            }

            if (string.Equals(full.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                error = "不能操作卷根目录: " + full;
                return false;
            }

            if (root.StartsWith(@"\\", StringComparison.Ordinal))
            {
                error = "不支持网络路径: " + full;
                return false;
            }

            try
            {
                if (new DriveInfo(root).DriveType == DriveType.Network)
                {
                    error = "不支持网络路径: " + full;
                    return false;
                }
            }
            catch
            {
                // 虚拟卷 / 无法枚举的卷，放行，由后续操作报真实错误
            }

            if (action == ActionKind.Delete && !allowSystem && IsUnderSystemDirectory(full))
            {
                error = "拒绝删除系统目录下的对象（确有必要请加 --allow-system）: " + full;
                return false;
            }

            long size = 0;
            if (!isDir)
            {
                try { size = new FileInfo(full).Length; }
                catch { size = 0; }
            }

            target = new PathTarget
            {
                FullPath = full,
                Root = root,
                IsDirectory = isDir,
                IsReparsePoint = (attr & FileAttributes.ReparsePoint) != 0,
                Size = size
            };
            return true;
        }

        private static bool IsUnderSystemDirectory(string path)
        {
            return IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows))
                || IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
                || IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        }

        public static bool IsUnder(string path, string directory)
        {
            if (string.IsNullOrEmpty(directory)) return false;
            string dir = directory.TrimEnd('\\') + "\\";
            string p = path.EndsWith("\\", StringComparison.Ordinal) ? path : path + "\\";
            return p.StartsWith(dir, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>同卷判断：网络路径与非盘符根在调用前已被拒绝。</summary>
        public bool IsSameVolumeAs(string otherFullPath)
        {
            string a = Path.GetPathRoot(FullPath);
            string b = Path.GetPathRoot(otherFullPath);
            return !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
