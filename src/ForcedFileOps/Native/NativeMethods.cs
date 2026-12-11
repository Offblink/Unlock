using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ForcedFileOps
{
    internal static class NativeMethods
    {
        // ---- Win32 错误码 ----
        public const int ErrorAccessDenied = 5;
        public const int ErrorFileNotFound = 2;
        public const int ErrorPathNotFound = 3;
        public const int ErrorSharingViolation = 32;
        public const int ErrorAlreadyExists = 183;
        public const int ErrorMoreData = 234;
        public const int ErrorWriteProtect = 19;

        // ---- 文件 ----
        public const uint Delete = 0x00010000;
        public const uint FileReadAttributes = 0x0080;
        public const uint FileWriteAttributes = 0x0100;
        public const uint ShareRead = 0x00000001;
        public const uint ShareWrite = 0x00000002;
        public const uint ShareDelete = 0x00000004;
        public const uint OpenExisting = 3;
        public const uint FlagBackupSemantics = 0x02000000;
        public const uint FlagOpenReparsePoint = 0x00200000;
        public const uint MoveFileDelayUntilReboot = 0x00000004;
        public const uint AttributeReadOnly = 0x00000001;
        public const int FileTypeDisk = 1;

        // FileDispositionInfoEx（Win10 1709+）
        public const int FileDispositionInfoEx = 21;
        public const uint DispositionDelete = 0x00000001;
        public const uint DispositionPosixSemantics = 0x00000002;

        // ---- 进程 ----
        public const uint ProcessTerminate = 0x0001;
        public const uint ProcessDupHandle = 0x0040;
        public const uint ProcessQueryLimitedInformation = 0x1000;
        public const uint DuplicateSameAccess = 0x00000002;
        public const uint WmClose = 0x0010;

        // ---- NtQueryObject / NtQuerySystemInformation ----
        public const int SystemExtendedHandleInformation = 64;
        public const int ObjectNameInformation = 1;
        public const int ObjectTypeInformation = 2;
        public const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
        public const int HandleEntrySize64 = 40;

        [StructLayout(LayoutKind.Sequential)]
        public struct UnicodeString
        {
            public ushort Length;
            public ushort MaximumLength;
            public IntPtr Buffer;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct FileDispositionInfoExData
        {
            public uint Flags;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool DeleteFileW(string fileName);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool RemoveDirectoryW(string pathName);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool MoveFileExW(string existingFileName, string newFileName, uint flags);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFileW(string fileName, uint desiredAccess, uint shareMode,
            IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetFileInformationByHandle(IntPtr file, int informationClass,
            IntPtr information, uint bufferSize);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern uint GetFileAttributesW(string fileName);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetFileAttributesW(string fileName, uint attributes);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags,
            StringBuilder exeName, ref uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint GetFileType(IntPtr file);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool DuplicateHandle(IntPtr sourceProcess, IntPtr sourceHandle,
            IntPtr targetProcess, out IntPtr targetHandle, uint desiredAccess, bool inheritHandle, uint options);

        [DllImport("kernel32.dll")]
        public static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern uint QueryDosDeviceW(string deviceName, StringBuilder targetPath, uint maxChars);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);

        public delegate bool EnumWindowsProc(IntPtr window, IntPtr param);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("ntdll.dll")]
        public static extern int NtQuerySystemInformation(int informationClass, IntPtr information,
            int informationLength, out int returnLength);

        [DllImport("ntdll.dll")]
        public static extern int NtQueryObject(IntPtr handle, int informationClass, IntPtr information,
            int informationLength, out int returnLength);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        // ---- shell 图标 ----
        public const uint ShgfiIcon = 0x00000100;
        public const uint ShgfiLargeIcon = 0x00000000;
        public const uint ShgfiUseFileAttributes = 0x00000010;
        public const uint FileAttributeDirectory = 0x00000010;
        public const uint FileAttributeNormal = 0x00000080;
        public const int DwmwaUseImmersiveDarkMode = 20;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct ShFileInfo
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SHGetFileInfo(string path, uint attributes,
            ref ShFileInfo info, uint size, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr icon);
    }
}
