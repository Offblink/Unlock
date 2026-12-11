using System;
using System.Collections.Generic;
using System.Text;

namespace ForcedFileOps
{
    internal static class RestartManagerScanner
    {
        public static List<Holder> Scan(IReadOnlyList<ScanTarget> targets, out string error)
        {
            error = null;
            var holders = new List<Holder>();
            if (targets == null || targets.Count == 0) return holders;

            var files = new List<string>();
            foreach (ScanTarget t in targets)
            {
                if (!string.IsNullOrEmpty(t.FullPath)) files.Add(t.FullPath);
            }
            if (files.Count == 0) return holders;
            // RmRegisterResources 的资源数有实际上限，超出部分交由句柄扫描处理
            if (files.Count > 4096) files = files.GetRange(0, 4096);

            uint session = 0;
            var key = new StringBuilder(RestartManagerNative.CchRmSessionKey + 1);
            int rc = RestartManagerNative.RmStartSession(out session, 0, key);
            if (rc != 0)
            {
                error = "RmStartSession 失败: " + rc;
                return holders;
            }

            try
            {
                rc = RestartManagerNative.RmRegisterResources(
                    session, (uint)files.Count, files.ToArray(), 0, null, 0, null);
                if (rc != 0)
                {
                    error = "RmRegisterResources 失败: " + rc;
                    return holders;
                }

                uint needed = 0;
                uint count = 0;
                uint reasons = 0;
                rc = RestartManagerNative.RmGetList(session, out needed, ref count, null, ref reasons);

                RestartManagerNative.RmProcessInfo[] infos = null;
                if (rc == NativeMethods.ErrorMoreData && needed > 0)
                {
                    infos = new RestartManagerNative.RmProcessInfo[needed];
                    count = needed;
                    rc = RestartManagerNative.RmGetList(session, out needed, ref count, infos, ref reasons);
                }

                if (rc != 0)
                {
                    error = "RmGetList 失败: " + rc;
                    return holders;
                }

                if (infos == null) return holders;

                var seen = new HashSet<int>();
                int limit = (int)Math.Min(count, (uint)infos.Length);
                for (int i = 0; i < limit; i++)
                {
                    int pid = infos[i].Process.ProcessId;
                    if (pid <= 0 || !seen.Add(pid)) continue;
                    holders.Add(new Holder
                    {
                        Pid = pid,
                        ProcessName = ProcessInfo.Name(pid) ?? infos[i].AppName,
                        ImagePath = ProcessInfo.ImagePath(pid),
                        SessionId = (int)infos[i].TsSessionId,
                        Restartable = infos[i].Restartable,
                        Source = HolderSource.RestartManager
                    });
                }
            }
            finally
            {
                RestartManagerNative.RmEndSession(session);
            }

            return holders;
        }
    }
}
