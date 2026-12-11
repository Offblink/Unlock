using System;
using System.Runtime.InteropServices;

namespace ForcedFileOps
{
    internal static class FileOps
    {
        public static bool TryDelete(string path, out int error)
        {
            error = 0;
            ClearReadOnly(path);

            if (NativeMethods.DeleteFileW(PathUtil.Ext(path))) return true;
            error = Marshal.GetLastWin32Error();

            // 共享冲突 / 拒绝访问时试一次 POSIX 语义摘名
            if (error == NativeMethods.ErrorSharingViolation || error == NativeMethods.ErrorAccessDenied)
            {
                int posixError;
                if (TryPosixDelete(path, out posixError)) return true;
                if (posixError != 0) error = posixError;
            }
            return false;
        }

        public static bool TryMove(string source, string destination, out int error)
        {
            if (NativeMethods.MoveFileExW(PathUtil.Ext(source), PathUtil.Ext(destination), 0))
            {
                error = 0;
                return true;
            }
            error = Marshal.GetLastWin32Error();
            return false;
        }

        public static bool TryRemoveDirectory(string path, out int error)
        {
            if (NativeMethods.RemoveDirectoryW(PathUtil.Ext(path)))
            {
                error = 0;
                return true;
            }
            error = Marshal.GetLastWin32Error();
            return false;
        }

        /// <summary>排入 PendingFileRenameOperations：destination 为 null 表示删除。需要管理员。</summary>
        public static bool TrySchedule(string source, string destination, out int error)
        {
            bool ok = NativeMethods.MoveFileExW(
                PathUtil.Ext(source),
                destination == null ? null : PathUtil.Ext(destination),
                NativeMethods.MoveFileDelayUntilReboot);
            error = ok ? 0 : Marshal.GetLastWin32Error();
            return ok;
        }

        public static bool IsShareConflict(int error)
        {
            return error == NativeMethods.ErrorSharingViolation
                || error == NativeMethods.ErrorAccessDenied;
        }

        public static string FormatError(int error)
        {
            switch (error)
            {
                case NativeMethods.ErrorSharingViolation: return "文件正被占用 (32)";
                case NativeMethods.ErrorAccessDenied: return "拒绝访问 (5)";
                case NativeMethods.ErrorFileNotFound:
                case NativeMethods.ErrorPathNotFound: return "对象不存在 (" + error + ")";
                case NativeMethods.ErrorAlreadyExists: return "目标已存在 (183)";
                default: return "Win32 错误 " + error;
            }
        }

        private static void ClearReadOnly(string path)
        {
            uint attributes = NativeMethods.GetFileAttributesW(PathUtil.Ext(path));
            if (attributes == 0xFFFFFFFF) return;
            if ((attributes & NativeMethods.AttributeReadOnly) == 0) return;
            NativeMethods.SetFileAttributesW(PathUtil.Ext(path), attributes & ~NativeMethods.AttributeReadOnly);
        }

        private static bool TryPosixDelete(string path, out int error)
        {
            error = 0;
            IntPtr handle = NativeMethods.CreateFileW(
                PathUtil.Ext(path),
                NativeMethods.Delete,
                NativeMethods.ShareRead | NativeMethods.ShareWrite | NativeMethods.ShareDelete,
                IntPtr.Zero,
                NativeMethods.OpenExisting,
                NativeMethods.FlagBackupSemantics | NativeMethods.FlagOpenReparsePoint,
                IntPtr.Zero);

            if (handle == new IntPtr(-1))
            {
                error = Marshal.GetLastWin32Error();
                return false;
            }

            try
            {
                var info = new NativeMethods.FileDispositionInfoExData
                {
                    Flags = NativeMethods.DispositionDelete | NativeMethods.DispositionPosixSemantics
                };
                int size = Marshal.SizeOf(typeof(NativeMethods.FileDispositionInfoExData));
                IntPtr buffer = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(info, buffer, false);
                    if (!NativeMethods.SetFileInformationByHandle(
                        handle, NativeMethods.FileDispositionInfoEx, buffer, (uint)size))
                    {
                        error = Marshal.GetLastWin32Error();
                        return false;
                    }
                    return true;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }
    }
}
