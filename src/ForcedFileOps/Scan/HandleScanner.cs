using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ForcedFileOps
{
    /// <summary>
    /// 句柄表兜底：SystemExtendedHandleInformation 枚举全系统句柄，
    /// 用「自己开的探针文件句柄 → 反查其 ObjectTypeIndex」确定 File 类型，
    /// 再用 GetFileType 排除管道（NtQueryObject 在同步管道上会挂死），
    /// 最后取路径与目标比对。整段跑在工作线程上，超时返回已收集的部分结果。
    /// </summary>
    internal static class HandleScanner
    {
        private const int MaxBuffer = 256 * 1024 * 1024;

        internal static bool Verbose =
            string.Equals(Environment.GetEnvironmentVariable("FFO_VERBOSE"), "1", StringComparison.Ordinal);

        // SYSTEM_HANDLE_TABLE_ENTRY_INFO_EX 在 x64 / x86 下的布局不同
        private static readonly bool Is64 = IntPtr.Size == 8;
        private static readonly int EntrySize = Is64 ? 40 : 28;
        private static readonly int OffsetPid = Is64 ? 8 : 4;
        private static readonly int OffsetHandle = Is64 ? 16 : 8;
        private static readonly int OffsetTypeIndex = Is64 ? 30 : 16;
        private static readonly int OffsetEntries = Is64 ? 16 : 8;

        public static List<Holder> Scan(IReadOnlyList<ScanTarget> targets, TimeSpan timeout, out bool timedOut)
        {
            var found = new List<Holder>();
            timedOut = false;
            if (targets == null || targets.Count == 0) return found;
            var gate = new object();

            var worker = new Thread(delegate()
            {
                try { ScanCore(targets, found, gate); }
                catch (Exception ex)
                {
                    if (Verbose) Console2.WriteLine("[handle] 扫描异常: " + ex.Message);
                }
            });
            worker.IsBackground = true;
            worker.Start();
            timedOut = !worker.Join(timeout);

            lock (gate) return new List<Holder>(found);
        }

        private static void ScanCore(IReadOnlyList<ScanTarget> targets, List<Holder> found, object gate)
        {
            IntPtr buffer = IntPtr.Zero;
            var processHandles = new Dictionary<int, IntPtr>();
            IntPtr probe = IntPtr.Zero;
            try
            {
                // 探针：一个已知属于本进程的文件句柄 → 在句柄表里查出 File 的 ObjectTypeIndex
                probe = NativeMethods.CreateFileW(targets[0].FullPath,
                    NativeMethods.FileReadAttributes,
                    NativeMethods.ShareRead | NativeMethods.ShareWrite | NativeMethods.ShareDelete,
                    IntPtr.Zero, NativeMethods.OpenExisting,
                    NativeMethods.FlagBackupSemantics | NativeMethods.FlagOpenReparsePoint,
                    IntPtr.Zero);

                buffer = QueryHandleTable();
                if (buffer == IntPtr.Zero) return;

                long count = Marshal.ReadIntPtr(buffer, 0).ToInt64();
                long entries = buffer.ToInt64() + OffsetEntries;
                if (Verbose) Console2.WriteLine("[handle] 句柄总数 " + count + "，探针=" + probe.ToInt64());

                ushort fileTypeIndex = 0;
                bool hasFileType = false;
                if (probe != IntPtr.Zero)
                {
                    int self = Process.GetCurrentProcess().Id;
                    long probeValue = probe.ToInt64();
                    for (long i = 0; i < count; i++)
                    {
                        long entry = entries + i * EntrySize;
                        if ((int)Marshal.ReadIntPtr(new IntPtr(entry), OffsetPid).ToInt64() != self) continue;
                        if (Marshal.ReadIntPtr(new IntPtr(entry), OffsetHandle).ToInt64() != probeValue) continue;
                        fileTypeIndex = (ushort)Marshal.ReadInt16(new IntPtr(entry), OffsetTypeIndex);
                        hasFileType = true;
                        break;
                    }
                }

                if (probe != IntPtr.Zero)
                {
                    NativeMethods.CloseHandle(probe);
                    probe = IntPtr.Zero;
                }

                if (Verbose)
                    Console2.WriteLine("[handle] File 类型索引: " + (hasFileType ? fileTypeIndex.ToString() : "未学到，改用类型名"));

                var typeNames = new Dictionary<ushort, string>();
                var typeAttempts = new Dictionary<ushort, int>();
                Dictionary<string, string> driveMap = BuildDriveMap();
                if (Verbose)
                {
                    var keys = new List<string>(driveMap.Keys);
                    Console2.WriteLine("[handle] 盘符映射: " + string.Join(", ", keys.ToArray()));
                }

                int fileHandles = 0, diskHandles = 0, namedHandles = 0;

                for (long i = 0; i < count; i++)
                {
                    long entry = entries + i * EntrySize;
                    int pid = (int)Marshal.ReadIntPtr(new IntPtr(entry), OffsetPid).ToInt64();
                    if (pid <= 4) continue;

                    ushort typeIndex = (ushort)Marshal.ReadInt16(new IntPtr(entry), OffsetTypeIndex);

                    if (hasFileType)
                    {
                        if (typeIndex != fileTypeIndex) continue;
                    }
                    else
                    {
                        string typeName;
                        if (!typeNames.TryGetValue(typeIndex, out typeName))
                        {
                            int attempts;
                            typeAttempts.TryGetValue(typeIndex, out attempts);
                            if (attempts >= 256) continue;
                            typeAttempts[typeIndex] = attempts + 1;

                            IntPtr probeValue = Marshal.ReadIntPtr(new IntPtr(entry), OffsetHandle);
                            typeName = ResolveTypeName(pid, probeValue, processHandles);
                            if (typeName == null) continue;
                            typeNames[typeIndex] = typeName;
                        }
                        if (!string.Equals(typeName, "File", StringComparison.OrdinalIgnoreCase)) continue;
                    }

                    fileHandles++;

                    IntPtr sourceHandle = Marshal.ReadIntPtr(new IntPtr(entry), OffsetHandle);
                    IntPtr process = GetProcessHandle(pid, processHandles);
                    if (process == IntPtr.Zero) continue;

                    IntPtr duplicate;
                    if (!NativeMethods.DuplicateHandle(process, sourceHandle,
                        NativeMethods.GetCurrentProcess(), out duplicate, 0, false,
                        NativeMethods.DuplicateSameAccess))
                        continue;

                    try
                    {
                        // 管道/设备共享 File 对象类型，GetFileType 是不阻塞的第一道过滤
                        if (NativeMethods.GetFileType(duplicate) != NativeMethods.FileTypeDisk) continue;
                        diskHandles++;

                        string devicePath = QueryName(duplicate);
                        if (devicePath == null) continue;
                        namedHandles++;
                        if (Verbose && namedHandles <= 5)
                            Console2.WriteLine("[handle] 样例: " + devicePath);

                        string dosPath = ToDosPath(devicePath, driveMap);
                        if (dosPath == null) continue;

                        foreach (ScanTarget target in targets)
                        {
                            if (!target.Matches(dosPath)) continue;
                            lock (gate)
                            {
                                int existing = found.FindIndex(delegate(Holder h)
                                {
                                    return h.Pid == pid && string.Equals(h.HeldPath, dosPath, StringComparison.OrdinalIgnoreCase);
                                });
                                if (existing < 0)
                                {
                                    found.Add(new Holder
                                    {
                                        Pid = pid,
                                        Source = HolderSource.HandleTable,
                                        HeldPath = dosPath
                                    });
                                }
                            }
                            break;
                        }
                    }
                    finally
                    {
                        NativeMethods.CloseHandle(duplicate);
                    }
                }

                if (Verbose)
                    Console2.WriteLine("[handle] File 句柄 " + fileHandles + "，可读类型 " + diskHandles +
                        "，取到名字 " + namedHandles + "，命中 " + found.Count);
            }
            finally
            {
                if (probe != IntPtr.Zero) NativeMethods.CloseHandle(probe);
                foreach (IntPtr handle in processHandles.Values)
                {
                    if (handle != IntPtr.Zero) NativeMethods.CloseHandle(handle);
                }
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            }
        }

        private static IntPtr QueryHandleTable()
        {
            int size = 1 << 20;
            while (size <= MaxBuffer)
            {
                IntPtr buffer = Marshal.AllocHGlobal(size);
                int returned;
                int status = NativeMethods.NtQuerySystemInformation(
                    NativeMethods.SystemExtendedHandleInformation, buffer, size, out returned);
                if (status == 0) return buffer;

                Marshal.FreeHGlobal(buffer);
                if (status != NativeMethods.StatusInfoLengthMismatch)
                {
                    if (Verbose) Console2.WriteLine("[handle] NtQuerySystemInformation 失败: 0x" + status.ToString("X8"));
                    return IntPtr.Zero;
                }
                size = Math.Max(size * 2, returned);
            }
            return IntPtr.Zero;
        }

        private static IntPtr GetProcessHandle(int pid, Dictionary<int, IntPtr> cache)
        {
            IntPtr handle;
            if (cache.TryGetValue(pid, out handle)) return handle;
            handle = NativeMethods.OpenProcess(NativeMethods.ProcessDupHandle, false, pid);
            cache[pid] = handle;
            return handle;
        }

        private static string ResolveTypeName(int pid, IntPtr handle, Dictionary<int, IntPtr> cache)
        {
            IntPtr process = GetProcessHandle(pid, cache);
            if (process == IntPtr.Zero) return null;

            IntPtr duplicate;
            if (!NativeMethods.DuplicateHandle(process, handle, NativeMethods.GetCurrentProcess(),
                out duplicate, 0, false, NativeMethods.DuplicateSameAccess))
                return null;

            try
            {
                const int size = 1024;
                IntPtr buffer = Marshal.AllocHGlobal(size);
                try
                {
                    int returned;
                    int status = NativeMethods.NtQueryObject(duplicate,
                        NativeMethods.ObjectTypeInformation, buffer, size, out returned);
                    if (status != 0) return null;
                    var name = (NativeMethods.UnicodeString)Marshal.PtrToStructure(
                        buffer, typeof(NativeMethods.UnicodeString));
                    if (name.Buffer == IntPtr.Zero || name.Length == 0) return null;
                    return Marshal.PtrToStringUni(name.Buffer, name.Length / 2);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(duplicate);
            }
        }

        private static string QueryName(IntPtr handle)
        {
            int size = 0x1000;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                IntPtr buffer = Marshal.AllocHGlobal(size);
                try
                {
                    int returned;
                    int status = NativeMethods.NtQueryObject(handle,
                        NativeMethods.ObjectNameInformation, buffer, size, out returned);
                    if (status == NativeMethods.StatusInfoLengthMismatch && attempt == 0)
                    {
                        size = Math.Max(size, returned);
                        continue;
                    }
                    if (status != 0) return null;

                    var name = (NativeMethods.UnicodeString)Marshal.PtrToStructure(
                        buffer, typeof(NativeMethods.UnicodeString));
                    if (name.Buffer == IntPtr.Zero || name.Length == 0) return null;
                    return Marshal.PtrToStringUni(name.Buffer, name.Length / 2);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            return null;
        }

        private static Dictionary<string, string> BuildDriveMap()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                string name = drive.Name;
                if (name.Length < 2) continue;
                var target = new StringBuilder(1024);
                uint length = NativeMethods.QueryDosDeviceW(name.Substring(0, 2), target, 1024);
                if (length == 0) continue;
                string device = target.ToString();
                if (!string.IsNullOrEmpty(device)) map[device] = name.TrimEnd('\\');
            }
            return map;
        }

        private static string ToDosPath(string devicePath, Dictionary<string, string> driveMap)
        {
            if (devicePath.StartsWith(@"\??\", StringComparison.Ordinal))
                devicePath = devicePath.Substring(4);

            string best = null;
            string bestDrive = null;
            foreach (KeyValuePair<string, string> pair in driveMap)
            {
                if (!devicePath.StartsWith(pair.Key, StringComparison.OrdinalIgnoreCase)) continue;
                if (best != null && pair.Key.Length <= best.Length) continue;
                best = pair.Key;
                bestDrive = pair.Value;
            }
            if (best == null) return null;
            return bestDrive + devicePath.Substring(best.Length);
        }
    }
}
