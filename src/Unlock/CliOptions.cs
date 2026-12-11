using System;
using System.Collections.Generic;

namespace Unlock
{
    internal enum CliCommand
    {
        Action,
        Install,
        Uninstall,
        Selftest,
        Scan,
        Hold,
        Schedule,
        Help
    }

    internal enum ActionKind
    {
        Move,
        Delete,
        Rename
    }

    internal sealed class CliException : Exception
    {
        public CliException(string message) : base(message) { }
    }

    internal sealed class CliOptions
    {
        public CliCommand Command = CliCommand.Action;
        public ActionKind Action;
        public string Path;
        public string Dest;
        public bool AllowSystem;
        public bool NoUi;
        public bool Create;
        public string LogPath;
        public string ManifestPath;
        public string Share;
        public int Seconds;

        public const string Usage =
            "Unlock — 强制移动 / 删除 / 重命名被占用的对象\r\n" +
            "用法:\r\n" +
            "  Unlock.exe --action <move|delete|rename> --path \"<路径>\" [--dest \"<目标>\"] [--allow-system] [--no-ui]\r\n" +
            "  Unlock.exe --install | --uninstall\r\n" +
            "  Unlock.exe --selftest [--log \"<日志路径>\"]\r\n" +
            "退出码: 0 成功 / 1 取消 / 2 参数或路径非法 / 3 仍被占用 / 4 已排重启 / 5 需要管理员";

        public static CliOptions Parse(IReadOnlyList<string> args)
        {
            var o = new CliOptions();
            bool commandSet = false;
            ActionKind? action = null;

            for (int i = 0; i < args.Count; i++)
            {
                string a = args[i];
                switch (a.ToLowerInvariant())
                {
                    case "-h":
                    case "--help":
                    case "/?":
                        o.Command = CliCommand.Help;
                        commandSet = true;
                        break;
                    case "--install":
                        o.Command = CliCommand.Install;
                        commandSet = true;
                        break;
                    case "--uninstall":
                        o.Command = CliCommand.Uninstall;
                        commandSet = true;
                        break;
                    case "--selftest":
                        o.Command = CliCommand.Selftest;
                        commandSet = true;
                        break;
                    case "--scan":
                        o.Command = CliCommand.Scan;
                        commandSet = true;
                        break;
                    case "--hold":
                        o.Command = CliCommand.Hold;
                        commandSet = true;
                        break;
                    case "--schedule":
                        o.Command = CliCommand.Schedule;
                        commandSet = true;
                        break;
                    case "--allow-system":
                        o.AllowSystem = true;
                        break;
                    case "--no-ui":
                        o.NoUi = true;
                        break;
                    case "--create":
                        o.Create = true;
                        break;
                    case "--action":
                        action = ParseAction(Value(args, ref i, a));
                        o.Command = CliCommand.Action;
                        commandSet = true;
                        break;
                    case "--path":
                        o.Path = Value(args, ref i, a);
                        break;
                    case "--dest":
                        o.Dest = Value(args, ref i, a);
                        break;
                    case "--log":
                        o.LogPath = Value(args, ref i, a);
                        break;
                    case "--manifest":
                        o.ManifestPath = Value(args, ref i, a);
                        break;
                    case "--share":
                        o.Share = Value(args, ref i, a).ToLowerInvariant();
                        break;
                    case "--seconds":
                        o.Seconds = ParseInt(Value(args, ref i, a));
                        break;
                    default:
                        // 兼容省略 --path 的旧菜单注册：单个非选项参数视为路径
                        if (!a.StartsWith("-", StringComparison.Ordinal)
                            && string.IsNullOrEmpty(o.Path)
                            && (o.Command == CliCommand.Action || o.Command == CliCommand.Hold || o.Command == CliCommand.Scan))
                        {
                            o.Path = a;
                            break;
                        }
                        throw new CliException("未知参数: " + a);
                }
            }

            if (!commandSet) throw new CliException("缺少命令");

            if (o.Command == CliCommand.Action)
            {
                if (action == null) throw new CliException("缺少 --action <move|delete|rename>");
                o.Action = action.Value;
                if (string.IsNullOrEmpty(o.Path)) throw new CliException("缺少 --path");
            }

            if (o.Command == CliCommand.Scan && string.IsNullOrEmpty(o.Path))
                throw new CliException("--scan 需要 --path");

            if (o.Command == CliCommand.Hold)
            {
                if (string.IsNullOrEmpty(o.Path)) throw new CliException("--hold 需要 --path");
                if (string.IsNullOrEmpty(o.Share)) o.Share = "read";
                if (o.Seconds <= 0) o.Seconds = 30;
            }

            if (o.Command == CliCommand.Schedule && string.IsNullOrEmpty(o.ManifestPath))
                throw new CliException("--schedule 需要 --manifest");

            return o;
        }

        private static ActionKind ParseAction(string value)
        {
            if (string.Equals(value, "move", StringComparison.OrdinalIgnoreCase)) return ActionKind.Move;
            if (string.Equals(value, "delete", StringComparison.OrdinalIgnoreCase)) return ActionKind.Delete;
            if (string.Equals(value, "rename", StringComparison.OrdinalIgnoreCase)) return ActionKind.Rename;
            throw new CliException("未知动作: " + value);
        }

        private static string Value(IReadOnlyList<string> args, ref int index, string option)
        {
            if (index + 1 >= args.Count) throw new CliException(option + " 缺少取值");
            index++;
            return args[index];
        }

        private static int ParseInt(string value)
        {
            int n;
            if (!int.TryParse(value, out n)) throw new CliException("需要整数: " + value);
            return n;
        }
    }
}
