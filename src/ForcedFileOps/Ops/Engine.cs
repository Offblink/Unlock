using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ForcedFileOps
{
    /// <summary>执行阶梯（spec §6）：原生尝试 → 结束占用进程 → 仍失败排入重启队列。</summary>
    internal sealed class Engine
    {
        /// <summary>selftest 关闭，避免自动化用例弹出 UAC。</summary>
        public static bool AllowSchedule = true;

        private readonly IOpSink _sink;

        public Engine(IOpSink sink)
        {
            _sink = sink;
        }

        public OpResult Run(PathTarget target, ActionKind action, string argument, bool allowSystem)
        {
            try
            {
                switch (action)
                {
                    case ActionKind.Delete:
                        return Delete(target);
                    case ActionKind.Move:
                        return Move(target, argument);
                    case ActionKind.Rename:
                        return Rename(target, argument);
                    default:
                        return OpResult.Fail(ExitCodes.BadArguments, "未知动作");
                }
            }
            catch (Exception ex)
            {
                return OpResult.Fail(ExitCodes.StillLocked, "执行异常: " + ex.Message);
            }
        }

        // ---------------- 删除 ----------------

        private OpResult Delete(PathTarget target)
        {
            if (_sink.IsCancelled) return OpResult.Fail(ExitCodes.Cancelled, "已取消");
            return target.IsDirectory ? DeleteDirectory(target, true) : DeleteFile(target);
        }

        private OpResult DeleteFile(PathTarget target)
        {
            // 快路径：没有占用时直接删，不做任何扫描
            int error;
            if (FileOps.TryDelete(target.FullPath, out error))
                return OpResult.Success("已删除");
            if (!FileOps.IsShareConflict(error))
                return OpResult.Fail(ExitCodes.StillLocked, "删除失败: " + FileOps.FormatError(error));

            ScanResult scan = Scan(target);
            int terminated;
            if (!ReleaseHolders(scan.Holders, out terminated))
                return OpResult.Fail(ExitCodes.Cancelled, "已取消");

            string extra = KilledText(terminated);
            if (DeleteWithGrace(target.FullPath, out error))
                return OpResult.Success("已删除" + extra);

            // 再扫一轮：首次扫描可能超时或漏项
            ScanResult again = ScanFile(target.FullPath);
            int more;
            if (!ReleaseHolders(again.Holders, out more))
                return OpResult.Fail(ExitCodes.Cancelled, "已取消");
            extra += KilledText(more);
            if (DeleteWithGrace(target.FullPath, out error))
                return OpResult.Success("已删除" + extra);

            return ScheduleAfterFailure(
                new[] { new ScheduleEntry { Source = target.FullPath } },
                "仍被占用（" + FileOps.FormatError(error) + "）");
        }

        private OpResult DeleteDirectory(PathTarget target, bool allowSchedule)
        {
            var files = new List<string>();
            var directories = new List<string>();
            bool truncated;
            DirOps.Walk(target.FullPath, files, directories, 0, out truncated);

            _sink.Stage(files.Count + " 个文件 / " + directories.Count + " 个目录");

            var failedFiles = new List<string>();
            int processed = 0;
            foreach (string file in files)
            {
                if (_sink.IsCancelled)
                    return OpResult.Fail(ExitCodes.Cancelled, "已取消（已删除的部分保留）");
                int error;
                if (!FileOps.TryDelete(file, out error)) failedFiles.Add(file);
                processed++;
                if (processed % 50 == 0) _sink.Progress(processed, files.Count);
            }

            var failedDirectories = new List<string>();
            foreach (string directory in directories.OrderByDescending(x => x.Length))
            {
                int error;
                if (!FileOps.TryRemoveDirectory(directory, out error)) failedDirectories.Add(directory);
            }

            if (failedFiles.Count == 0 && failedDirectories.Count == 0)
                return OpResult.Success(CountText(files.Count, directories.Count));

            ScanResult scan = Scan(target);
            int terminated = 0;
            if (!ReleaseHolders(scan.Holders, out terminated))
                return OpResult.Fail(ExitCodes.Cancelled, "已取消");

            List<string> stillFiles;
            List<string> stillDirectories;
            RetryFailed(failedFiles, failedDirectories, out stillFiles, out stillDirectories);

            // 第二轮：重新扫描（首轮可能超时/漏项），再结束一次并重试
            if (stillFiles.Count > 0 || stillDirectories.Count > 0)
            {
                ScanResult again = Scan(target);
                int more;
                if (!ReleaseHolders(again.Holders, out more))
                    return OpResult.Fail(ExitCodes.Cancelled, "已取消");
                terminated += more;
                RetryFailed(stillFiles, stillDirectories, out stillFiles, out stillDirectories);
            }

            if (stillFiles.Count == 0 && stillDirectories.Count == 0)
                return OpResult.Success(CountText(files.Count, directories.Count) + KilledText(terminated));

            string reason = "仍有 " + stillFiles.Count + " 个文件 / " + stillDirectories.Count + " 个目录无法删除";
            if (!allowSchedule || !AllowSchedule)
                return OpResult.Fail(ExitCodes.StillLocked, reason);

            var entries = new List<ScheduleEntry>();
            foreach (string file in stillFiles)
                entries.Add(new ScheduleEntry { Source = file });
            foreach (string directory in stillDirectories.OrderByDescending(x => x.Length))
                entries.Add(new ScheduleEntry { Source = directory });

            return ScheduleAfterFailure(entries, reason);
        }

        private void RetryFailed(List<string> failedFiles, List<string> failedDirectories,
            out List<string> stillFiles, out List<string> stillDirectories)
        {
            stillFiles = new List<string>();
            foreach (string file in failedFiles)
            {
                int error;
                if (!DeleteWithGrace(file, out error)) stillFiles.Add(file);
            }

            stillDirectories = new List<string>();
            foreach (string directory in failedDirectories.OrderByDescending(x => x.Length))
            {
                int error;
                if (!FileOps.TryRemoveDirectory(directory, out error)) stillDirectories.Add(directory);
            }
        }

        private bool TryDeleteWithForce(string path, ScanResult scan, out int error, out string extra)
        {
            extra = "";
            if (FileOps.TryDelete(path, out error)) return true;
            if (_sink.IsCancelled) return false;
            if (!FileOps.IsShareConflict(error)) return false;

            int terminated;
            if (!ReleaseHolders(scan.Holders, out terminated)) return false;
            extra = KilledText(terminated);

            if (DeleteWithGrace(path, out error)) return true;
            if (_sink.IsCancelled) return false;

            // 再扫一轮：首次扫描可能漏掉后来的持有者
            ScanResult again = ScanFile(path);
            if (again.Holders.Count > 0)
            {
                int more;
                if (!ReleaseHolders(again.Holders, out more)) return false;
                extra += KilledText(more);
                if (DeleteWithGrace(path, out error)) return true;
            }
            return false;
        }

        // ---------------- 移动 ----------------

        private OpResult Move(PathTarget target, string destinationDirectory)
        {
            if (string.IsNullOrEmpty(destinationDirectory))
                return OpResult.Fail(ExitCodes.BadArguments, "缺少目标目录");

            string root;
            try
            {
                root = Path.GetFullPath(destinationDirectory);
            }
            catch (Exception ex)
            {
                return OpResult.Fail(ExitCodes.BadArguments, "目标目录非法: " + ex.Message);
            }

            if (!Directory.Exists(root))
                return OpResult.Fail(ExitCodes.BadArguments, "目标目录不存在: " + root);

            string destination = Path.Combine(root, target.Name);
            if (PathUtil.SamePath(destination, target.FullPath))
                return OpResult.Success("源与目标相同，未移动");
            if (File.Exists(destination) || Directory.Exists(destination))
                return OpResult.Fail(ExitCodes.BadArguments, "目标已存在同名对象: " + destination);

            if (!target.IsSameVolumeAs(destination))
            {
                return target.IsDirectory
                    ? CrossVolumeMoveDirectory(target, destination)
                    : CrossVolumeMoveFile(target, destination);
            }

            int error;
            if (FileOps.TryMove(target.FullPath, destination, out error))
                return OpResult.Success("已移动");

            if (!FileOps.IsShareConflict(error))
                return OpResult.Fail(ExitCodes.StillLocked, "移动失败: " + FileOps.FormatError(error));

            ScanResult scan = Scan(target);
            int terminated;
            if (!ReleaseHolders(scan.Holders, out terminated))
                return OpResult.Fail(ExitCodes.Cancelled, "已取消");

            if (MoveWithGrace(target.FullPath, destination, out error))
                return OpResult.Success("已移动" + KilledText(terminated));

            return ScheduleAfterFailure(
                new[] { new ScheduleEntry { Source = target.FullPath, Destination = destination } },
                "移动失败: " + FileOps.FormatError(error));
        }

        private OpResult CrossVolumeMoveFile(PathTarget target, string destination)
        {
            try
            {
                File.Copy(PathUtil.Ext(target.FullPath), PathUtil.Ext(destination), false);
            }
            catch (Exception first)
            {
                int terminated;
                ReleaseHolders(Scan(target).Holders, out terminated);
                try
                {
                    File.Copy(PathUtil.Ext(target.FullPath), PathUtil.Ext(destination), false);
                }
                catch (Exception second)
                {
                    TryDeleteCopy(destination);
                    return OpResult.Fail(ExitCodes.StillLocked,
                        "跨卷复制失败: " + second.Message + "（首次: " + first.Message + "）");
                }
            }

            int error;
            string extra;
            if (TryDeleteWithForce(target.FullPath, Scan(target), out error, out extra))
                return OpResult.Success("已移动（跨卷：复制后删除源）" + extra);

            TryDeleteCopy(destination);
            return OpResult.Fail(ExitCodes.StillLocked,
                "已复制但无法删除源，副本已回滚: " + FileOps.FormatError(error));
        }

        private OpResult CrossVolumeMoveDirectory(PathTarget target, string destination)
        {
            _sink.Stage("跨卷复制目录…");
            string error;
            if (!DirOps.CopyTree(target.FullPath, destination, _sink, out error))
            {
                DirOps.DeleteTreeQuiet(destination);
                return OpResult.Fail(ExitCodes.StillLocked, "复制失败，已回滚: " + error);
            }

            OpResult deleted = DeleteDirectory(target, false);
            if (!deleted.Ok)
            {
                DirOps.DeleteTreeQuiet(destination);
                return OpResult.Fail(deleted.ExitCode, "已复制但无法删除源，副本已回滚: " + deleted.Message);
            }

            return OpResult.Success("已移动（跨卷：复制后删除源）");
        }

        // ---------------- 重命名 ----------------

        private OpResult Rename(PathTarget target, string newName)
        {
            string error;
            if (!NameValidator.Validate(newName, out error))
                return OpResult.Fail(ExitCodes.BadArguments, error);

            string destination = Path.Combine(target.Parent, newName);
            if (string.Equals(destination, target.FullPath, StringComparison.Ordinal))
                return OpResult.Success("名称未改变");

            if (PathUtil.SamePath(destination, target.FullPath))
                return RenameCaseOnly(target, destination);

            if (File.Exists(destination) || Directory.Exists(destination))
                return OpResult.Fail(ExitCodes.BadArguments, "目标已存在同名对象: " + destination);

            int code;
            if (FileOps.TryMove(target.FullPath, destination, out code))
                return OpResult.Success("已重命名");

            if (!FileOps.IsShareConflict(code))
                return OpResult.Fail(ExitCodes.StillLocked, "重命名失败: " + FileOps.FormatError(code));

            ScanResult scan = Scan(target);
            int terminated;
            if (!ReleaseHolders(scan.Holders, out terminated))
                return OpResult.Fail(ExitCodes.Cancelled, "已取消");

            if (MoveWithGrace(target.FullPath, destination, out code))
                return OpResult.Success("已重命名" + KilledText(terminated));

            return ScheduleAfterFailure(
                new[] { new ScheduleEntry { Source = target.FullPath, Destination = destination } },
                "重命名失败: " + FileOps.FormatError(code));
        }

        private OpResult RenameCaseOnly(PathTarget target, string destination)
        {
            string temporary = Path.Combine(target.Parent,
                ".ffo-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            int error;
            if (!MoveWithGrace(target.FullPath, temporary, out error))
            {
                int terminated;
                ReleaseHolders(Scan(target).Holders, out terminated);
                if (!MoveWithGrace(target.FullPath, temporary, out error))
                    return OpResult.Fail(ExitCodes.StillLocked, "重命名失败: " + FileOps.FormatError(error));
            }

            if (!FileOps.TryMove(temporary, destination, out error))
            {
                FileOps.TryMove(temporary, target.FullPath, out error);
                return OpResult.Fail(ExitCodes.StillLocked, "大小写重命名失败，已回滚");
            }
            return OpResult.Success("已重命名");
        }

        // ---------------- 公共部件 ----------------

        private OpResult ScheduleAfterFailure(IList<ScheduleEntry> entries, string reason)
        {
            string error;
            int rc = Scheduler.Run(entries, out error);
            if (rc == ExitCodes.Ok)
                return OpResult.Fail(ExitCodes.Scheduled, reason + " → 已排入重启队列，重启后生效");
            if (rc == ExitCodes.NeedAdmin)
                return OpResult.Fail(ExitCodes.NeedAdmin, reason + "；需要管理员权限才能排入重启队列");
            return OpResult.Fail(ExitCodes.StillLocked, reason + "；排入重启队列失败: " + error);
        }

        private bool DeleteWithGrace(string path, out int error)
        {
            error = 0;
            for (int i = 0; i < 20; i++)
            {
                if (FileOps.TryDelete(path, out error)) return true;
                if (!FileOps.IsShareConflict(error)) return false;
                if (_sink.IsCancelled) return false;
                Thread.Sleep(100);
            }
            return false;
        }

        private bool MoveWithGrace(string source, string destination, out int error)
        {
            error = 0;
            for (int i = 0; i < 20; i++)
            {
                if (FileOps.TryMove(source, destination, out error)) return true;
                if (!FileOps.IsShareConflict(error)) return false;
                if (_sink.IsCancelled) return false;
                Thread.Sleep(100);
            }
            return false;
        }

        /// <summary>结束占用进程。菜单点击已视为授权，这里不再询问。</summary>
        private bool ReleaseHolders(IList<Holder> holders, out int terminated)
        {
            terminated = 0;
            foreach (Holder holder in holders)
            {
                if (_sink.IsCancelled) return false;
                if (holder.IsCriticalProcess)
                {
                    _sink.HolderState(holder.Pid, HolderState.Failed);
                    continue;
                }
                if (!ProcessInfo.IsAlive(holder.Pid))
                {
                    _sink.HolderState(holder.Pid, HolderState.Released);
                    continue;
                }

                _sink.HolderState(holder.Pid, HolderState.CloseRequested);

                // GUI 程序先给一次自己关闭（可保存数据）的机会，1 秒
                if (ProcessInfo.PostCloseToWindows(holder.Pid))
                {
                    for (int i = 0; i < 10; i++)
                    {
                        Thread.Sleep(100);
                        if (!ProcessInfo.IsAlive(holder.Pid)) break;
                        if (_sink.IsCancelled) return false;
                    }
                }

                if (!ProcessInfo.IsAlive(holder.Pid))
                {
                    _sink.HolderState(holder.Pid, HolderState.Released);
                    continue;
                }

                if (ProcessInfo.Terminate(holder.Pid))
                {
                    terminated++;
                    _sink.HolderState(holder.Pid, HolderState.Terminated);
                }
                else
                {
                    _sink.HolderState(holder.Pid, HolderState.Failed);
                }
            }
            return true;
        }

        private ScanResult Scan(PathTarget target)
        {
            return ScanTargets(target.IsDirectory
                ? ScanTarget.Directory_(target.FullPath)
                : ScanTarget.File(target.FullPath));
        }

        private ScanResult ScanFile(string path)
        {
            return ScanTargets(ScanTarget.File(path));
        }

        private ScanResult ScanTargets(ScanTarget scanTarget)
        {
            TimeSpan timeout = scanTarget.IsDirectory
                ? TimeSpan.FromSeconds(5)
                : TimeSpan.FromSeconds(3);
            ScanResult result = HolderScanner.Scan(new[] { scanTarget }, timeout);
            _sink.Stage("占用方 " + result.Holders.Count + " 个" + (result.TimedOut ? "（扫描超时）" : ""));
            _sink.Holders(result.Holders);
            return result;
        }

        private static string CountText(int files, int directories)
        {
            return "已删除 " + files + " 个文件 / " + directories + " 个目录";
        }

        private static string KilledText(int terminated)
        {
            return terminated > 0 ? "，结束了 " + terminated + " 个进程" : "";
        }

        private static void TryDeleteCopy(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // 回滚失败时保留诊断信息，不掩盖原始错误
            }
        }
    }
}
