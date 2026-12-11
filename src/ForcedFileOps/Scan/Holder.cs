using System;

namespace ForcedFileOps
{
    internal enum HolderSource
    {
        RestartManager,
        HandleTable
    }

    internal enum HolderState
    {
        Holding,
        CloseRequested,
        Terminated,
        Released,
        Failed
    }

    internal sealed class Holder
    {
        public int Pid;
        public string ProcessName;
        public string ImagePath;
        public int SessionId;
        public bool Restartable;
        public HolderSource Source;
        public string HeldPath;

        public string Display
        {
            get
            {
                string name = string.IsNullOrEmpty(ProcessName) ? "?" : ProcessName;
                return name + " (" + Pid + ")";
            }
        }

        public bool IsCriticalProcess
        {
            get
            {
                if (Pid <= 4) return true;
                string name = (ProcessName ?? string.Empty);
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - 4);
                switch (name.ToLowerInvariant())
                {
                    case "system":
                    case "registry":
                    case "smss":
                    case "csrss":
                    case "wininit":
                    case "services":
                    case "lsass":
                    case "winlogon":
                        return true;
                    default:
                        return false;
                }
            }
        }
    }

    internal sealed class ScanTarget
    {
        public string FullPath;
        public bool IsDirectory;

        public static ScanTarget File(string path)
        {
            return new ScanTarget { FullPath = path, IsDirectory = false };
        }

        public static ScanTarget Directory_(string path)
        {
            return new ScanTarget { FullPath = path, IsDirectory = true };
        }

        public bool Matches(string candidate)
        {
            if (string.IsNullOrEmpty(candidate)) return false;
            string target = FullPath.TrimEnd('\\');
            if (IsDirectory)
            {
                if (string.Equals(candidate.TrimEnd('\\'), target, StringComparison.OrdinalIgnoreCase))
                    return true;
                return candidate.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase);
            }
            return string.Equals(candidate, FullPath, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal sealed class ScanResult
    {
        public readonly System.Collections.Generic.List<Holder> Holders =
            new System.Collections.Generic.List<Holder>();

        public bool TimedOut;
        public string Note;

        public bool HasHolders
        {
            get { return Holders.Count > 0; }
        }
    }
}
