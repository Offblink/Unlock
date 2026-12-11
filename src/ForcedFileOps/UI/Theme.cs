using System;
using Microsoft.Win32;
using System.Drawing;

namespace ForcedFileOps
{
    internal static class Theme
    {
        public static readonly bool Dark = ReadDark();

        public static Color Background
        {
            get { return Dark ? Color.FromArgb(32, 32, 32) : SystemColors.Window; }
        }

        public static Color Panel
        {
            get { return Dark ? Color.FromArgb(41, 41, 41) : Color.FromArgb(250, 250, 250); }
        }

        public static Color Foreground
        {
            get { return Dark ? Color.FromArgb(232, 232, 232) : SystemColors.WindowText; }
        }

        public static Color Muted
        {
            get { return Dark ? Color.FromArgb(154, 154, 154) : Color.FromArgb(96, 96, 96); }
        }

        public static Color Border
        {
            get { return Dark ? Color.FromArgb(64, 64, 64) : Color.FromArgb(224, 224, 224); }
        }

        public static Color Selection
        {
            get { return Dark ? Color.FromArgb(38, 79, 120) : Color.FromArgb(229, 241, 251); }
        }

        public static Color Accent
        {
            get { return Color.FromArgb(15, 108, 189); }
        }

        public static Color Danger
        {
            get { return Dark ? Color.FromArgb(240, 120, 120) : Color.FromArgb(196, 43, 28); }
        }

        public static Font UiFont(float size, FontStyle style)
        {
            string[] preferred = { "Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI" };
            foreach (string name in preferred)
            {
                try
                {
                    var font = new Font(name, size, style);
                    if (string.Equals(font.Name, name, StringComparison.OrdinalIgnoreCase))
                        return font;
                    font.Dispose();
                }
                catch
                {
                    // 继续尝试下一个
                }
            }
            return new Font(FontFamily.GenericSansSerif, size, style);
        }

        private static bool ReadDark()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                    if (value is int) return (int)value == 0;
                }
            }
            catch
            {
                // 读不到就按浅色
            }
            return false;
        }
    }

    internal static class Dpi
    {
        public static float Factor(IntPtr window)
        {
            uint dpi = NativeMethods.GetDpiForWindow(window);
            return dpi == 0 ? 1f : dpi / 96f;
        }

        public static int Scale(float factor, int value)
        {
            return (int)Math.Round(value * factor);
        }
    }
}
