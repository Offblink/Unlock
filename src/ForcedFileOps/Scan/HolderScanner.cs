using System;
using System.Collections.Generic;

namespace ForcedFileOps
{
    internal static class HolderScanner
    {
        public static ScanResult Scan(IReadOnlyList<ScanTarget> targets, TimeSpan? handleTimeout = null)
        {
            var result = new ScanResult();
            string error;

            List<Holder> fromRm = RestartManagerScanner.Scan(targets, out error);
            if (!string.IsNullOrEmpty(error)) result.Note = error;
            result.Holders.AddRange(fromRm);

            // RM 未给结果，或目标是目录（子项占用 RM 看不到）时才跑昂贵的句柄枚举。
            bool needHandleScan = fromRm.Count == 0 || ContainsDirectory(targets);
            if (needHandleScan)
            {
                bool timedOut;
                List<Holder> fromHandles = HandleScanner.Scan(
                    targets, handleTimeout ?? TimeSpan.FromSeconds(2), out timedOut);
                result.TimedOut = timedOut;

                foreach (Holder holder in fromHandles)
                {
                    Holder existing = result.Holders.Find(delegate(Holder h) { return h.Pid == holder.Pid; });
                    if (existing == null)
                    {
                        result.Holders.Add(holder);
                    }
                    else if (string.IsNullOrEmpty(existing.HeldPath))
                    {
                        existing.HeldPath = holder.HeldPath;
                    }
                }
            }

            foreach (Holder holder in result.Holders)
            {
                if (string.IsNullOrEmpty(holder.ProcessName))
                    holder.ProcessName = ProcessInfo.Name(holder.Pid) ?? "?";
                if (holder.SessionId == 0)
                    holder.SessionId = ProcessInfo.SessionId(holder.Pid);
                if (string.IsNullOrEmpty(holder.ImagePath))
                    holder.ImagePath = ProcessInfo.ImagePath(holder.Pid);
            }

            result.Holders.Sort(delegate(Holder a, Holder b)
            {
                if (a.SessionId != b.SessionId) return a.SessionId.CompareTo(b.SessionId);
                return string.Compare(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase);
            });

            return result;
        }

        private static bool ContainsDirectory(IReadOnlyList<ScanTarget> targets)
        {
            foreach (ScanTarget target in targets)
                if (target.IsDirectory) return true;
            return false;
        }
    }
}
