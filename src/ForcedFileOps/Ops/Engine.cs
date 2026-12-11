using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace ForcedFileOps
{
    /// <summary>执行阶梯（spec §6）：原生尝试 → 结束占用进程 → 仍失败交由排重启。</summary>
    internal sealed class Engine
    {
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

        private OpResult Delete(PathTarget target)
        {
            if (target.IsDirectory) return OpResult.Fail(ExitCodes.BadArguments, "目录操作尚未支持");
            if (_sink.IsCancelled) return OpResult.Fail(ExitCodes.Cancelled, "已取消");

            ScanResult scan = Scan(target.FullPath);
            int error;
            string extra;
            if (TryDeleteWithForce(target.FullPath, scan, out error, out extra))
                return OpResult.Success("已删除" + extra);

            return OpResult.Fail(ExitCodes.StillLocked, "删除失败: " + FileOps.FormatError(error));
        }

        private OpResult Move(PathTarget target, string destinationDirectory)
        {
            if (target.IsDirectory) return OpResult.Fail(ExitCodes.BadArguments, "目录操作尚未支持");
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
                return CrossVolumeMove(target, destination);

            int error;
            if (FileOps.TryMove(target.FullPath, destination, out error))
                return OpResult.Success("已移动");

            if (!FileOps.IsShareConflict(error))
                return OpResult.Fail(ExitCodes.StillLocked, "移动失败: " + FileOps.FormatError(error));

            int terminated;
            ReleaseHolders(Scan(target.FullPath).Holders, out terminated);
            if (MoveWithGrace(target.FullPath, destination, out error))
                return OpResult.Success("已移动" + KilledText(terminated));

            return OpResult.Fail(ExitCodes.StillLocked, "移动失败: " + FileOps.FormatError(error));
        }

        private OpResult CrossVolumeMove(PathTarget target, string destination)
        {
            try
            {
                File.Copy(target.FullPath, destination, false);
            }
            catch (Exception first)
            {
                int terminated;
                ReleaseHolders(Scan(target.FullPath).Holders, out terminated);
                try
                {
                    File.Copy(target.FullPath, destination, false);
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
            if (TryDeleteWithForce(target.FullPath, Scan(target.FullPath), out error, out extra))
                return OpResult.Success("已移动（跨卷：复制后删除源）" + extra);

            TryDeleteCopy(destination);
            return OpResult.Fail(ExitCodes.StillLocked,
                "已复制但无法删除源，副本已回滚: " + FileOps.FormatError(error));
        }

        private OpResult Rename(PathTarget target, string newName)
        {
            if (target.IsDirectory) return OpResult.Fail(ExitCodes.BadArguments, "目录操作尚未支持");

            string error;
            if (!NameValidator.Validate(newName, out error))
                return OpResult.Fail(ExitCodes.BadArguments, error);

            string destination = Path.Combine(target.Parent, newName);
            if (string.Equals(destination, target.FullPath, StringComparison.Ordinal))
                return OpResult.Success("名称未改变");

            // 仅大小写不同：NTFS 需要经临时名两步走
            if (PathUtil.SamePath(destination, target.FullPath))
                return RenameCaseOnly(target, destination);

            if (File.Exists(destination) || Directory.Exists(destination))
                return OpResult.Fail(ExitCodes.BadArguments, "目标已存在同名对象: " + destination);

            int code;
            if (FileOps.TryMove(target.FullPath, destination, out code))
                return OpResult.Success("已重命名");

            if (!FileOps.IsShareConflict(code))
                return OpResult.Fail(ExitCodes.StillLocked, "重命名失败: " + FileOps.FormatError(code));

            int terminated;
            ReleaseHolders(Scan(target.FullPath).Holders, out terminated);
            if (MoveWithGrace(target.FullPath, destination, out code))
                return OpResult.Success("已重命名" + KilledText(terminated));

            return OpResult.Fail(ExitCodes.StillLocked, "重命名失败: " + FileOps.FormatError(code));
        }

        private OpResult RenameCaseOnly(PathTarget target, string destination)
        {
            string temporary = Path.Combine(target.Parent,
                ".ffo-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            int error;
            if (!MoveWithGrace(target.FullPath, temporary, out error))
            {
                int terminated;
                ReleaseHolders(Scan(target.FullPath).Holders, out terminated);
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
            ScanResult again = Scan(path);
            if (again.Holders.Count > 0)
            {
                int more;
                if (!ReleaseHolders(again.Holders, out more)) return false;
                extra += KilledText(more);
                if (DeleteWithGrace(path, out error)) return true;
            }
            return false;
        }

        // 进程结束后句柄释放约有百毫秒级延迟，直接重试会撞 ERROR_SHARING_VIOLATION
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

        private ScanResult Scan(string path)
        {
            ScanResult result = HolderScanner.Scan(new[] { ScanTarget.File(path) });
            _sink.Stage("占用方 " + result.Holders.Count + " 个" + (result.TimedOut ? "（扫描超时）" : ""));
            _sink.Holders(result.Holders);
            return result;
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
