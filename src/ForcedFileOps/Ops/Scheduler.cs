using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ForcedFileOps
{
    internal sealed class ScheduleEntry
    {
        public string Source;
        public string Destination; // null = 删除
    }

    /// <summary>
    /// 排入 PendingFileRenameOperations。写 HKLM 需要管理员，
    /// 所以由当前 exe 以 runas 再启动一个自己，通过清单文件传条目。
    /// </summary>
    internal static class Scheduler
    {
        public static int Run(IList<ScheduleEntry> entries, out string error)
        {
            error = null;
            if (entries == null || entries.Count == 0) return ExitCodes.Ok;

            string manifest = Path.Combine(Path.GetTempPath(),
                "ffo-schedule-" + Guid.NewGuid().ToString("N") + ".txt");
            string log = manifest + ".log";

            try
            {
                var lines = new List<string>();
                foreach (ScheduleEntry entry in entries)
                {
                    if (string.IsNullOrEmpty(entry.Source)) continue;
                    lines.Add(entry.Destination == null
                        ? "D\t" + entry.Source
                        : "R\t" + entry.Source + "\t" + entry.Destination);
                }
                File.WriteAllLines(manifest, lines, new UTF8Encoding(false));

                var info = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,
                    "--schedule --manifest \"" + manifest + "\" --log \"" + log + "\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using (Process process = Process.Start(info))
                {
                    process.WaitForExit();
                    if (process.ExitCode == 0) return ExitCodes.Ok;

                    string detail = null;
                    try
                    {
                        if (File.Exists(log)) detail = File.ReadAllText(log).Trim();
                    }
                    catch { }

                    error = "提权子进程失败 (exit " + process.ExitCode + ")";
                    if (!string.IsNullOrEmpty(detail)) error += ": " + detail;
                    return ExitCodes.StillLocked;
                }
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223)
                {
                    error = "已取消管理员权限请求";
                    return ExitCodes.NeedAdmin;
                }
                error = ex.Message;
                return ExitCodes.StillLocked;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return ExitCodes.StillLocked;
            }
            finally
            {
                try { if (File.Exists(manifest)) File.Delete(manifest); } catch { }
                try { if (File.Exists(log)) File.Delete(log); } catch { }
            }
        }

        /// <summary>提权子进程入口。</summary>
        public static int RunManifest(string manifestPath, string logPath)
        {
            if (!string.IsNullOrEmpty(logPath)) Console2.SetLog(logPath);

            string[] lines;
            try
            {
                lines = File.ReadAllLines(manifestPath, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Console2.WriteLine("读取清单失败: " + ex.Message);
                return 1;
            }

            int failures = 0;
            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;

                string[] parts = line.Split('\t');
                if (parts.Length < 2)
                {
                    failures++;
                    continue;
                }

                string kind = parts[0];
                string source = parts[1];
                string destination = parts.Length > 2 ? parts[2] : null;

                int error;
                if (kind == "D")
                {
                    if (!FileOps.TrySchedule(source, null, out error))
                    {
                        Console2.WriteLine("排失败(删除) " + source + " => " + FileOps.FormatError(error));
                        failures++;
                    }
                }
                else if (kind == "R")
                {
                    if (!FileOps.TrySchedule(source, destination, out error))
                    {
                        Console2.WriteLine("排失败(改名) " + source + " => " + FileOps.FormatError(error));
                        failures++;
                    }
                }
                else
                {
                    failures++;
                }
            }

            Console2.WriteLine(failures == 0 ? "已全部排入重启队列" : failures + " 项排入失败");
            return failures == 0 ? 0 : 1;
        }
    }
}
