using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 目录大小计算：递归累加文件长度，带容量/数量上限保护，异常目录跳过。
/// 不跟随符号链接 / junction（否则会成环或重复计数：
/// 跟随会成环并重复计数）。仅用于 UI 展示，读操作不修改文件系统。
/// </summary>
public static class FolderSizeCalculator
{
    public const int MaxFiles = 100_000;

    public static long Compute(string path, int maxFiles = MaxFiles) => Compute(path, default, maxFiles);

    /// <summary>
    /// 带取消的版本：跨越上万文件的目录在导航/卸载后应能立即中断，而不是算完 10 万个文件才退出
    /// （后台线程池资源/响应性问题）。取消时抛 OperationCanceledException。
    /// </summary>
    public static long Compute(string path, CancellationToken cancellationToken, int maxFiles = MaxFiles)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return 0;
        long total = 0;
        int visited = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            Walk(path, seen, ref visited, maxFiles, ref total, cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return total;
    }

    static void Walk(string dir, HashSet<string> seen, ref int visited, int maxFiles, ref long total,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string key = PathSafety.NormalizeKey(dir);
        if (!seen.Add(key)) return;

        // 性能关键：EnumerateFileSystemInfos 一次系统调用同时携带 Attributes 与 Length
        // （Windows 上来自 FindFirstFileEx 的枚举数据）。旧实现「EnumerateFiles +
        // new FileInfo(f).Length + IsReparsePoint(GetAttributes)」每个文件要 2~3 次
        // 额外 stat，大目录上仅此一项就慢一倍以上。visited 上限语义保持只计文件。
        foreach (FileSystemInfo info in new DirectoryInfo(dir).EnumerateFileSystemInfos())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            if (info is FileInfo file)
            {
                if (visited++ >= maxFiles) return;
                try { total += file.Length; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            else if (info is DirectoryInfo sub)
            {
                Walk(sub.FullName, seen, ref visited, maxFiles, ref total, cancellationToken);
                if (visited >= maxFiles) return;
            }
        }
    }
}
