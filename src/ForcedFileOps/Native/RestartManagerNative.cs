using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ForcedFileOps
{
    internal static class RestartManagerNative
    {
        public const int CchRmMaxAppName = 255;
        public const int CchRmMaxSvcName = 63;
        public const int CchRmSessionKey = 32;

        [StructLayout(LayoutKind.Sequential)]
        public struct RmUniqueProcess
        {
            public int ProcessId;
            public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct RmProcessInfo
        {
            public RmUniqueProcess Process;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchRmMaxAppName + 1)]
            public string AppName;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchRmMaxSvcName + 1)]
            public string ServiceShortName;

            public int ApplicationType;
            public uint AppStatus;
            public uint TsSessionId;

            [MarshalAs(UnmanagedType.Bool)]
            public bool Restartable;
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        public static extern int RmStartSession(out uint sessionHandle, int flags, StringBuilder sessionKey);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        public static extern int RmEndSession(uint sessionHandle);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        public static extern int RmRegisterResources(uint sessionHandle, uint fileCount, string[] fileNames,
            uint applicationCount, RmUniqueProcess[] applications, uint serviceCount, string[] serviceNames);

        [DllImport("rstrtmgr.dll")]
        public static extern int RmGetList(uint sessionHandle, out uint procInfoNeeded, ref uint procInfo,
            [In, Out] RmProcessInfo[] affectedApps, ref uint rebootReasons);
    }
}
