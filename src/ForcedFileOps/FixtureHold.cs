using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace ForcedFileOps
{
    /// <summary>selftest 夹具：以指定共享模式占住一个文件，打印 ready 后睡到超时。</summary>
    internal static class FixtureHold
    {
        public static int Run(CliOptions cli)
        {
            FileShare share;
            switch ((cli.Share ?? "read").ToLowerInvariant())
            {
                case "all":
                    share = FileShare.ReadWrite | FileShare.Delete;
                    break;
                case "none":
                    share = FileShare.None;
                    break;
                default:
                    share = FileShare.Read;
                    break;
            }

            FileStream stream;
            try
            {
                if (cli.Create && !File.Exists(cli.Path))
                    File.WriteAllText(cli.Path, "fixture");
                stream = new FileStream(cli.Path, FileMode.Open, FileAccess.ReadWrite, share);
            }
            catch (Exception ex)
            {
                Console2.WriteLine("hold-failed: " + ex.Message);
                return ExitCodes.BadArguments;
            }

            using (stream)
            {
                Console2.Write("ready\n");
                Console2.WriteLine("pid=" + Process.GetCurrentProcess().Id);
                Thread.Sleep(Math.Max(1, cli.Seconds) * 1000);
            }
            return ExitCodes.Ok;
        }
    }
}
