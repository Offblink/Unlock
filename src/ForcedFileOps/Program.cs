using System;
using System.Windows.Forms;

namespace ForcedFileOps
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);

            CliOptions cli;
            try
            {
                cli = CliOptions.Parse(args);
            }
            catch (CliException ex)
            {
                Console2.WriteLine(ex.Message);
                Console2.WriteLine(CliOptions.Usage);
                return ExitCodes.BadArguments;
            }

            switch (cli.Command)
            {
                case CliCommand.Help:
                    Console2.WriteLine(CliOptions.Usage);
                    return ExitCodes.Ok;
                case CliCommand.Install:
                    return MenuRegistration.Install();
                case CliCommand.Uninstall:
                    return MenuRegistration.Uninstall();
                case CliCommand.Selftest:
                    return SelfTest.Run(cli.LogPath);
                case CliCommand.Hold:
                    return FixtureHold.Run(cli);
                case CliCommand.Action:
                    return RunAction(cli);
                default:
                    Console2.WriteLine("未实现的命令: " + cli.Command);
                    return ExitCodes.BadArguments;
            }
        }

        private static int RunAction(CliOptions cli)
        {
            PathTarget target;
            string error;
            if (!PathTarget.TryCreate(cli.Path, cli.Action, cli.AllowSystem, out target, out error))
            {
                Console2.WriteLine(error);
                return ExitCodes.BadArguments;
            }

            ScanResult scan = HolderScanner.Scan(
                new[] { new ScanTarget { FullPath = target.FullPath, IsDirectory = target.IsDirectory } });

            Console2.WriteLine("占用方: " + scan.Holders.Count + (scan.TimedOut ? "（扫描超时）" : ""));
            foreach (Holder holder in scan.Holders)
            {
                Console2.WriteLine("  " + holder.Pid + "\t" + holder.ProcessName + "\t" +
                    (holder.HeldPath ?? "") + "\t" + holder.Source);
            }
            if (!string.IsNullOrEmpty(scan.Note)) Console2.WriteLine("扫描提示: " + scan.Note);

            Console2.WriteLine("UI 尚未实现: " + cli.Action + " " + target.FullPath);
            return ExitCodes.BadArguments;
        }
    }
}
