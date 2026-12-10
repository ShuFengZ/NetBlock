using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NetBlock.Models;

namespace NetBlock.Services
{
    /// <summary>
    /// 安全递归扫描：只收 *.exe；逐目录捕获 IO 类异常不中断整体；
    /// 跳过 ReparsePoint 目录 + visited 集合 + 深度上限，防 junction 死循环。
    /// 只在后台线程调用。
    /// </summary>
    public static class FolderScanner
    {
        private const int MaxDepth = 64;

        public static ScanResult Scan(string root, bool includeSubdirs, IProgress<ScanProgress> progress, CancellationToken ct)
        {
            var result = new ScanResult();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pending = new Stack<(string Dir, int Depth)>();
            pending.Push((root, 0));

            while (pending.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var entry = pending.Pop();
                string dir = entry.Dir;
                int depth = entry.Depth;
                if (!visited.Add(dir)) continue;

                try
                {
                    foreach (string file in Directory.EnumerateFiles(dir))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (string.Equals(Path.GetExtension(file), ".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            result.ExePaths.Add(file);
                            progress?.Report(new ScanProgress { Found = result.ExePaths.Count, CurrentDir = dir });
                        }
                    }
                }
                catch (Exception ex) when (IsIoError(ex))
                {
                    result.SkippedDirs.Add(dir + " (" + ex.GetType().Name + ")");
                }

                if (!includeSubdirs || depth >= MaxDepth) continue;

                try
                {
                    foreach (string sub in Directory.EnumerateDirectories(dir))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                        }
                        catch (Exception ex) when (IsIoError(ex)) { continue; }
                        pending.Push((sub, depth + 1));
                    }
                }
                catch (Exception ex) when (IsIoError(ex))
                {
                    result.SkippedDirs.Add(dir + " (" + ex.GetType().Name + ")");
                }
            }

            result.ExePaths.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        private static bool IsIoError(Exception ex)
        {
            return ex is UnauthorizedAccessException
                || ex is PathTooLongException
                || ex is IOException
                || ex is DirectoryNotFoundException;
        }
    }
}
