using System;
using System.Diagnostics;
using System.Text;

namespace ForcedFileOps
{
    internal static class ProcessInfo
    {
        public static string Name(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                    return p.ProcessName + ".exe";
            }
            catch
            {
                return null;
            }
        }

        public static int SessionId(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                    return p.SessionId;
            }
            catch
            {
                return -1;
            }
        }

        public static string ImagePath(int pid)
        {
            IntPtr handle = NativeMethods.OpenProcess(
                NativeMethods.ProcessQueryLimitedInformation, false, pid);
            if (handle == IntPtr.Zero) return null;
            try
            {
                var buffer = new StringBuilder(1024);
                uint size = 1024;
                if (NativeMethods.QueryFullProcessImageNameW(handle, 0, buffer, ref size))
                    return buffer.ToString();
                return null;
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        /// <summary>给指定 PID 的所有可见顶层窗口发 WM_CLOSE（GUI 程序才有的「请它自己关」）。</summary>
        public static bool PostCloseToWindows(int pid)
        {
            bool posted = false;
            NativeMethods.EnumWindows(delegate(IntPtr window, IntPtr param)
            {
                int owner;
                NativeMethods.GetWindowThreadProcessId(window, out owner);
                if (owner != pid) return true;
                if (!NativeMethods.IsWindowVisible(window)) return true;
                if (NativeMethods.PostMessageW(window, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero))
                    posted = true;
                return true;
            }, IntPtr.Zero);
            return posted;
        }

        public static bool Terminate(int pid)
        {
            IntPtr handle = NativeMethods.OpenProcess(NativeMethods.ProcessTerminate, false, pid);
            if (handle == IntPtr.Zero) return false;
            try
            {
                if (!NativeMethods.TerminateProcess(handle, 1)) return false;
                NativeMethods.WaitForSingleObject(handle, 2000);
                return true;
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        public static bool IsAlive(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                    return !p.HasExited;
            }
            catch
            {
                return false;
            }
        }
    }
}
