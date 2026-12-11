using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Unlock
{
    /// <summary>HKCU 右键级联菜单：免管理员、免 COM、免重启 Explorer（spec §3.1）。</summary>
    internal static class MenuRegistration
    {
        internal const string MountFile = @"Software\Classes\*\shell\Unlock";
        internal const string MountDirectory = @"Software\Classes\Directory\shell\Unlock";
        internal const string MountLink = @"Software\Classes\lnkfile\shell\Unlock";
        internal const string SubMenuKey = @"Software\Classes\Unlock.Menu";
        private const string SubMenuRelative = "Unlock.Menu";
        private const string Verb = "Unlock(&U)";
        private const uint ShcneAssocChanged = 0x08000000;

        public static int Install()
        {
            try
            {
                string exe = Application.ExecutablePath;
                string icon = "\"" + exe + "\",0";

                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(MountFile))
                    WriteMount(key, icon);
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(MountDirectory))
                    WriteMount(key, icon);
                // .lnk 的类专属词条：Shell 对 * 词条会先解析到目标，这里拿到的是快捷方式本身
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(MountLink))
                    WriteMount(key, icon);

                string prefix = "\"" + exe + "\" ";
                WriteCommand("01move", "强制移动到…", prefix + "--action move --path \"%1\"");
                WriteCommand("02delete", "强制删除", prefix + "--action delete --path \"%1\"");
                WriteCommand("03rename", "强制重命名…", prefix + "--action rename --path \"%1\"");

                RefreshShell();
                Console2.WriteLine("已安装右键菜单: " + exe);
                return ExitCodes.Ok;
            }
            catch (Exception ex)
            {
                Console2.WriteLine("安装失败: " + ex.Message);
                return ExitCodes.BadArguments;
            }
        }

        public static int Uninstall()
        {
            try
            {
                DeleteTree(MountFile);
                DeleteTree(MountDirectory);
                DeleteTree(MountLink);
                DeleteTree(SubMenuKey);
                RefreshShell();
                Console2.WriteLine("已卸载右键菜单");
                return ExitCodes.Ok;
            }
            catch (Exception ex)
            {
                Console2.WriteLine("卸载失败: " + ex.Message);
                return ExitCodes.BadArguments;
            }
        }

        public static bool IsInstalled()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(MountFile))
                return key != null;
        }

        private static void WriteMount(RegistryKey key, string icon)
        {
            key.SetValue("MUIVerb", Verb, RegistryValueKind.String);
            key.SetValue("Icon", icon, RegistryValueKind.String);
            key.SetValue("ExtendedSubCommandsKey", SubMenuRelative, RegistryValueKind.String);
            key.SetValue("MultiSelectModel", "Single", RegistryValueKind.String);
        }

        private static void WriteCommand(string keyName, string verb, string command)
        {
            string path = SubMenuKey + @"\shell\" + keyName;
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(path))
                key.SetValue("MUIVerb", verb, RegistryValueKind.String);
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(path + @"\command"))
                key.SetValue(null, command, RegistryValueKind.String);
        }

        private static void DeleteTree(string path)
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(path, false);
            }
            catch (ArgumentException)
            {
                // 不存在即视为已删除
            }
        }

        private static void RefreshShell()
        {
            SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
    }
}
