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
                case CliCommand.Scan:
                    return RunScan(cli);
                case CliCommand.Schedule:
                    return Scheduler.RunManifest(cli.ManifestPath, cli.LogPath);
                case CliCommand.Action:
                    return RunAction(cli);
                default:
                    Console2.WriteLine("未实现的命令: " + cli.Command);
                    return ExitCodes.BadArguments;
            }
        }

        private static int RunScan(CliOptions cli)
        {
            PathTarget target;
            string error;
            if (!PathTarget.TryCreate(cli.Path, cli.Action, true, out target, out error))
            {
                Console2.WriteLine(error);
                return ExitCodes.BadArguments;
            }
            ScanResult scan = HolderScanner.Scan(
                new[] { new ScanTarget { FullPath = target.FullPath, IsDirectory = target.IsDirectory } },
                TimeSpan.FromSeconds(6));
            new ConsoleSink().Holders(scan.Holders);
            if (scan.TimedOut) Console2.WriteLine("扫描超时（结果为部分）");
            if (!string.IsNullOrEmpty(scan.Note)) Console2.WriteLine("提示: " + scan.Note);
            return ExitCodes.Ok;
        }

        private static int RunAction(CliOptions cli)
        {
            PathTarget target;
            string error;
            if (!PathTarget.TryCreate(cli.Path, cli.Action, cli.AllowSystem, out target, out error))
            {
                Console2.WriteLine(error);
                if (!cli.NoUi)
                    MessageBox.Show(error, "ForcedFileOps", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return ExitCodes.BadArguments;
            }

            bool needsArgument = cli.Action == ActionKind.Move || cli.Action == ActionKind.Rename;
            if (cli.NoUi)
            {
                if (needsArgument && string.IsNullOrEmpty(cli.Dest))
                {
                    Console2.WriteLine(cli.Action == ActionKind.Move
                        ? "缺少 --dest <目标目录>"
                        : "缺少 --dest <新名称>");
                    return ExitCodes.BadArguments;
                }

                var engine = new Engine(new ConsoleSink());
                OpResult result = engine.Run(target, cli.Action, cli.Dest, cli.AllowSystem);
                Console2.WriteLine(result.Message);
                return result.ExitCode;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var form = new MainForm(cli, target))
            {
                Application.Run(form);
                return form.ExitCode;
            }
        }
    }
}
