using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace ForcedFileOps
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

    internal static class SelfTest
    {
        public static int Run(string logPath)
        {
            if (!string.IsNullOrEmpty(logPath)) Console2.SetLog(logPath);
            Console2.WriteLine("ForcedFileOps selftest");
            Console2.WriteLine("起始: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            var harness = new Harness();
            harness.Test("安装/卸载右键菜单", MenuRoundTrip);

            return harness.Report();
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
                    Harness.AssertEqual("ForcedFileOps.Menu", mount.GetValue("ExtendedSubCommandsKey"), "菜单指向");
                    Harness.AssertEqual("Single", mount.GetValue("MultiSelectModel"), "多选策略");
                }

                using (RegistryKey dir = Registry.CurrentUser.OpenSubKey(MenuRegistration.MountDirectory))
                    Harness.Assert(dir != null, "文件夹菜单键未创建");

                using (RegistryKey cmd = Registry.CurrentUser.OpenSubKey(
                    MenuRegistration.SubMenuKey + @"\shell\01move\command"))
                {
                    Harness.Assert(cmd != null, "移动命令键未创建");
                    string value = cmd.GetValue(null) as string;
                    Harness.Assert(value != null && value.Contains("--action move \"%1\""), "移动命令串不对: " + value);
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
    }
}
