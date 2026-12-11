using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ForcedFileOps
{
    internal static class DirOps
    {
        /// <summary>深度优先枚举目录树。不跟随重解析点（联接/符号链接只处理链接本身）。</summary>
        public static void Walk(string root, List<string> files, List<string> directories,
            int maxEntries, out bool truncated)
        {
            files.Clear();
            directories.Clear();
            truncated = false;

            var stack = new Stack<string>();
            stack.Push(root);

            while (stack.Count > 0)
            {
                string directory = stack.Pop();
                directories.Add(directory);
                if (maxEntries > 0 && files.Count + directories.Count >= maxEntries)
                {
                    truncated = true;
                    return;
                }

                string[] entries;
                try
                {
                    entries = Directory.GetFileSystemEntries(directory);
                }
                catch
                {
                    continue;
                }

                foreach (string entry in entries)
                {
                    FileAttributes attributes;
                    try { attributes = File.GetAttributes(entry); }
                    catch { continue; }

                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                            directories.Add(entry); // 链接本身
                        else
                            stack.Push(entry);
                    }
                    else
                    {
                        files.Add(entry);
                    }
                }
            }
        }

        public static bool CopyTree(string sourceRoot, string destinationRoot, IOpSink sink, out string error)
        {
            error = null;
            var files = new List<string>();
            var directories = new List<string>();
            bool truncated;
            Walk(sourceRoot, files, directories, 0, out truncated);

            string source = sourceRoot.TrimEnd('\\');
            string destination = destinationRoot.TrimEnd('\\');

            try
            {
                Directory.CreateDirectory(PathUtil.Ext(destination));
            }
            catch (Exception ex)
            {
                error = "创建目标目录失败: " + ex.Message;
                return false;
            }

            foreach (string directory in directories.OrderBy(x => x.Length))
            {
                string relative = Relative(source, directory);
                if (relative.Length == 0) continue;
                try
                {
                    Directory.CreateDirectory(PathUtil.Ext(PathUtil.Combine(destination, relative)));
                }
                catch (Exception ex)
                {
                    error = "创建目录失败 " + directory + ": " + ex.Message;
                    return false;
                }
            }

            int done = 0;
            foreach (string file in files)
            {
                if (sink.IsCancelled)
                {
                    error = "已取消";
                    return false;
                }

                string relative = Relative(source, file);
                string target = PathUtil.Combine(destination, relative);
                try
                {
                    File.Copy(PathUtil.Ext(file), PathUtil.Ext(target), false);
                    File.SetLastWriteTimeUtc(PathUtil.Ext(target), File.GetLastWriteTimeUtc(PathUtil.Ext(file)));
                }
                catch (Exception ex)
                {
                    error = "复制 " + file + " 失败: " + ex.Message;
                    return false;
                }

                done++;
                if (done % 50 == 0) sink.Progress(done, files.Count);
            }

            return true;
        }

        /// <summary>尽力删除整棵树（用于回滚），失败静默。</summary>
        public static void DeleteTreeQuiet(string root)
        {
            if (string.IsNullOrEmpty(root)) return;

            var files = new List<string>();
            var directories = new List<string>();
            bool truncated;
            Walk(root, files, directories, 0, out truncated);

            foreach (string file in files)
            {
                try
                {
                    File.SetAttributes(PathUtil.Ext(file), FileAttributes.Normal);
                    File.Delete(PathUtil.Ext(file));
                }
                catch { }
            }

            foreach (string directory in directories.OrderByDescending(x => x.Length))
            {
                try { Directory.Delete(PathUtil.Ext(directory), false); }
                catch { }
            }
        }

        private static string Relative(string root, string path)
        {
            string r = root.TrimEnd('\\');
            string p = path.TrimEnd('\\');
            if (p.Length <= r.Length) return string.Empty;
            return p.Substring(r.Length).TrimStart('\\');
        }
    }
}
