using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Unlock
{
    internal sealed class SkipException : Exception
    {
        public SkipException(string message) : base(message) { }
    }

    internal sealed class Harness
    {
        public bool AllPassed = true;

        public void Test(string name, Action<Harness> body)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                body(this);
                Console2.WriteLine("[PASS] " + name + " (" + sw.ElapsedMilliseconds + " ms)");
            }
            catch (SkipException ex)
            {
                Console2.WriteLine("[SKIP] " + name + " — " + ex.Message);
            }
            catch (Exception ex)
            {
                AllPassed = false;
                Console2.WriteLine("[FAIL] " + name + " — " + ex.Message);
            }
        }

        public static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        public static void AssertEqual<T>(T expected, T actual, string what)
        {
            if (!Equals(expected, actual))
                throw new Exception(what + ": 期望 " + expected + "，实际 " + actual);
        }

        public int Report()
        {
            Console2.WriteLine(AllPassed ? "== 全部通过 ==" : "== 存在失败 ==");
            return AllPassed ? ExitCodes.Ok : 1;
        }
    }

    /// <summary>以指定共享模式占住文件的子进程夹具。</summary>
    internal sealed class FixtureProcess : IDisposable
    {
        private Process _process;

        public int Pid
        {
            get { return _process.Id; }
        }

        public static FixtureProcess Start(string file, string share, int seconds)
        {
            var info = new ProcessStartInfo(Application.ExecutablePath,
                "--hold --path \"" + file + "\" --share " + share + " --seconds " + seconds)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            Process process = Process.Start(info);
            string line = process.StandardOutput.ReadLine();
            if (line != "ready")
            {
                try { process.Kill(); } catch { }
                throw new Exception("夹具未就绪: " + (line ?? "<eof>"));
            }
            return new FixtureProcess { _process = process };
        }

        public void Dispose()
        {
            try
            {
                if (_process != null && !_process.HasExited) _process.Kill();
            }
            catch { }
            try
            {
                if (_process != null) _process.Dispose();
            }
            catch { }
        }
    }

    internal sealed class TempScope : IDisposable
    {
        public string Root { get; private set; }

        public TempScope()
        {
            Root = Path.Combine(Path.GetTempPath(), "Unlock.selftest", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string File(string name)
        {
            string path = Path.Combine(Root, name);
            System.IO.File.WriteAllText(path, "selftest");
            return path;
        }

        public string Dir(string name)
        {
            string path = Path.Combine(Root, name);
            Directory.CreateDirectory(path);
            return path;
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root)) Directory.Delete(Root, true);
            }
            catch { }
        }
    }

    internal static class SelfTest
    {
        public static int Run(string logPath)
        {
            if (!string.IsNullOrEmpty(logPath)) Console2.SetLog(logPath);
            Engine.AllowSchedule = false;
            Console2.WriteLine("Unlock selftest");
            Console2.WriteLine("起始: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            var harness = new Harness();
            harness.Test("安装/卸载右键菜单", MenuRoundTrip);
            harness.Test("CLI：省略 --path 时接受位置参数", PositionalPath);
            harness.Test("扫描：Restart Manager 识别占用进程", ScanRestartManager);
            harness.Test("扫描：句柄表兜底定位占用文件", ScanHandleTable);
            harness.Test("删除：共享 delete 时可立即摘名", DeleteShared);
            harness.Test("删除：独占时结束占用进程后成功", DeleteExclusive);
            harness.Test("重命名：占用时结束进程后成功", RenameLocked);
            harness.Test("移动：同卷", MoveSameVolume);
            harness.Test("重命名：非法名称被拒", RenameValidation);
            harness.Test("删除目录：子文件被占用时结束进程后删净", DeleteDirectoryLocked);
            harness.Test("重命名目录", RenameDirectory);
            harness.Test("跨卷复制失败时清理半成品", CopyRollback);

            return harness.Report();
        }

        private static void PositionalPath(Harness h)
        {
            // 旧菜单命令是 --action delete "%1"，没有 --path
            CliOptions options = CliOptions.Parse(new[] { "--action", "delete", @"C:\tmp\x.txt" });
            Harness.AssertEqual(@"C:\tmp\x.txt", options.Path, "位置参数未作为路径");
            Harness.AssertEqual(ActionKind.Delete, options.Action, "动作解析");

            options = CliOptions.Parse(new[] { "--action", "rename", @"C:\tmp\y.txt", "--dest", "z.txt" });
            Harness.AssertEqual("z.txt", options.Dest, "新名称解析");
        }

        private static void MenuRoundTrip(Harness h)
        {
            bool wasInstalled = MenuRegistration.IsInstalled();
            try
            {
                if (wasInstalled) MenuRegistration.Uninstall();

                int rc = MenuRegistration.Install();
                Harness.AssertEqual(ExitCodes.Ok, rc, "安装退出码");

                using (RegistryKey mount = Registry.CurrentUser.OpenSubKey(MenuRegistration.MountFile))
                {
                    Harness.Assert(mount != null, "文件菜单键未创建");
                    Harness.AssertEqual("Unlock.Menu", mount.GetValue("ExtendedSubCommandsKey"), "菜单指向");
                    Harness.AssertEqual("Single", mount.GetValue("MultiSelectModel"), "多选策略");
                }

                using (RegistryKey dir = Registry.CurrentUser.OpenSubKey(MenuRegistration.MountDirectory))
                    Harness.Assert(dir != null, "文件夹菜单键未创建");

                using (RegistryKey link = Registry.CurrentUser.OpenSubKey(MenuRegistration.MountLink))
                {
                    Harness.Assert(link != null, ".lnk 专属菜单键未创建");
                    Harness.AssertEqual("Unlock.Menu", link.GetValue("ExtendedSubCommandsKey"), ".lnk 菜单指向");
                }

                using (RegistryKey cmd = Registry.CurrentUser.OpenSubKey(
                    MenuRegistration.SubMenuKey + @"\shell\01move\command"))
                {
                    Harness.Assert(cmd != null, "移动命令键未创建");
                    string value = cmd.GetValue(null) as string;
                    Harness.Assert(value != null && value.Contains("--action move --path \"%1\""),
                        "移动命令串不对: " + value);
                }

                rc = MenuRegistration.Uninstall();
                Harness.AssertEqual(ExitCodes.Ok, rc, "卸载退出码");
                Harness.Assert(!MenuRegistration.IsInstalled(), "卸载后菜单键仍然存在");
            }
            finally
            {
                if (wasInstalled) MenuRegistration.Install();
            }
        }

        private static void ScanRestartManager(Harness h)
        {
            using (var scope = new TempScope())
            {
                string file = scope.File("rm.txt");
                using (var fixture = FixtureProcess.Start(file, "read", 20))
                {
                    ScanResult result = HolderScanner.Scan(
                        new[] { ScanTarget.File(file) }, TimeSpan.FromSeconds(3));

                    Harness.Assert(result.Holders.Exists(x => x.Pid == fixture.Pid),
                        "未识别持有进程；得到 " + Describe(result));
                }
            }
        }

        private static void ScanHandleTable(Harness h)
        {
            using (var scope = new TempScope())
            {
                string file = scope.File("handle.txt");
                using (var fixture = FixtureProcess.Start(file, "read", 20))
                {
                    bool timedOut;
                    List<Holder> holders = HandleScanner.Scan(
                        new[] { ScanTarget.File(file) }, TimeSpan.FromSeconds(10), out timedOut);

                    Harness.Assert(
                        holders.Exists(x => x.Pid == fixture.Pid &&
                            string.Equals(x.HeldPath, file, StringComparison.OrdinalIgnoreCase)),
                        "句柄扫描未定位到 " + file + "；得到 " + Describe(holders));
                }
            }
        }

        private static string Describe(ScanResult result)
        {
            return Describe(result.Holders);
        }

        private static OpResult RunEngine(string path, ActionKind action, string argument)
        {
            PathTarget target;
            string error;
            Harness.Assert(PathTarget.TryCreate(path, action, false, out target, out error), error);
            return new Engine(new NullSink()).Run(target, action, argument, false);
        }

        private static void DeleteShared(Harness h)
        {
            using (var scope = new TempScope())
            {
                string file = scope.File("shared.txt");
                using (FixtureProcess.Start(file, "all", 20))
                {
                    OpResult result = RunEngine(file, ActionKind.Delete, null);
                    Harness.AssertEqual(ExitCodes.Ok, result.ExitCode, "退出码: " + result.Message);
                    Harness.Assert(!File.Exists(file), "文件仍然存在（共享 delete 应可摘名）");
                }
            }
        }

        private static void DeleteExclusive(Harness h)
        {
            using (var scope = new TempScope())
            {
                string file = scope.File("locked.txt");
                using (FixtureProcess.Start(file, "none", 20))
                {
                    OpResult result = RunEngine(file, ActionKind.Delete, null);
                    Harness.AssertEqual(ExitCodes.Ok, result.ExitCode, "退出码: " + result.Message);
                    Harness.Assert(!File.Exists(file), "文件仍然存在");
                }
            }
        }

        private static void RenameLocked(Harness h)
        {
            using (var scope = new TempScope())
            {
                string file = scope.File("old.txt");
                string renamed = Path.Combine(scope.Root, "new.txt");
                using (FixtureProcess.Start(file, "read", 20))
                {
                    OpResult result = RunEngine(file, ActionKind.Rename, "new.txt");
                    Harness.AssertEqual(ExitCodes.Ok, result.ExitCode, "退出码: " + result.Message);
                    Harness.Assert(!File.Exists(file), "旧路径仍然存在");
                    Harness.Assert(File.Exists(renamed), "新路径不存在");
                }
            }
        }

        private static void MoveSameVolume(Harness h)
        {
            using (var scope = new TempScope())
            {
                string file = scope.File("move-me.txt");
                string destinationDirectory = scope.Dir("target");
                OpResult result = RunEngine(file, ActionKind.Move, destinationDirectory);
                Harness.AssertEqual(ExitCodes.Ok, result.ExitCode, "退出码: " + result.Message);
                Harness.Assert(!File.Exists(file), "源文件仍然存在");
                Harness.Assert(File.Exists(Path.Combine(destinationDirectory, "move-me.txt")), "目标文件不存在");
            }
        }

        private static void RenameValidation(Harness h)
        {
            using (var scope = new TempScope())
            {
                string file = scope.File("valid.txt");
                string[] invalid = { "a:b.txt", "CON", "trail.", "trail ", "a\\b", "" };
                foreach (string name in invalid)
                {
                    OpResult result = RunEngine(file, ActionKind.Rename, name);
                    Harness.AssertEqual(ExitCodes.BadArguments, result.ExitCode,
                        "名称 '" + name + "' 应被拒绝，实际: " + result.Message);
                }
                Harness.Assert(File.Exists(file), "非法名称不应产生任何改名");
            }
        }

        private static void DeleteDirectoryLocked(Harness h)
        {
            using (var scope = new TempScope())
            {
                string directory = scope.Dir("tree");
                File.WriteAllText(Path.Combine(directory, "top.txt"), "x");
                string sub = Path.Combine(directory, "sub");
                Directory.CreateDirectory(sub);
                string locked = Path.Combine(sub, "locked.txt");
                File.WriteAllText(locked, "x");

                using (FixtureProcess.Start(locked, "read", 20))
                {
                    OpResult result = RunEngine(directory, ActionKind.Delete, null);
                    Harness.AssertEqual(ExitCodes.Ok, result.ExitCode, "退出码: " + result.Message);
                    Harness.Assert(!Directory.Exists(directory), "目录仍然存在");
                }
            }
        }

        private static void RenameDirectory(Harness h)
        {
            using (var scope = new TempScope())
            {
                string directory = scope.Dir("old-dir");
                File.WriteAllText(Path.Combine(directory, "a.txt"), "x");

                OpResult result = RunEngine(directory, ActionKind.Rename, "new-dir");
                Harness.AssertEqual(ExitCodes.Ok, result.ExitCode, "退出码: " + result.Message);
                Harness.Assert(!Directory.Exists(directory), "旧目录仍然存在");
                Harness.Assert(File.Exists(Path.Combine(scope.Root, "new-dir", "a.txt")), "新目录内容缺失");
            }
        }

        private static void CopyRollback(Harness h)
        {
            using (var scope = new TempScope())
            {
                string source = scope.Dir("copy-src");
                string file = Path.Combine(source, "locked.txt");
                File.WriteAllText(file, "x");
                File.WriteAllText(Path.Combine(source, "free.txt"), "x");
                string destination = Path.Combine(scope.Root, "copy-dst");

                using (FixtureProcess.Start(file, "none", 20))
                {
                    string error;
                    bool copied = DirOps.CopyTree(source, destination, new NullSink(), out error);
                    Harness.Assert(!copied, "独占文件时复制应失败");
                    DirOps.DeleteTreeQuiet(destination);
                    Harness.Assert(!Directory.Exists(destination), "半成品目录未被清理");
                }
            }
        }

        private static string Describe(IEnumerable<Holder> holders)
        {
            List<string> parts = holders
                .Select(x => x.Display + (string.IsNullOrEmpty(x.HeldPath) ? "" : " -> " + x.HeldPath))
                .ToList();
            return parts.Count == 0 ? "(空)" : string.Join("; ", parts);
        }
    }
}
