using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>文件夹分组排序位置（对应设置 FolderFirst）。</summary>
public static class FolderOrders
{
    public const string First = "靠前";
    public const string Last = "靠后";
    public const string None = "不区分";
}

/// <summary>
/// 纯 BCL 目录枚举：UI 无关、可在任意平台/后台线程调用。
/// </summary>
public static class DirectoryScanner
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
    };

    public static FileEntry[] Scan(
        string path,
        FileSortColumn sortColumn = FileSortColumn.Name,
        bool descending = false,
        bool showHidden = false,
        CancellationToken cancellationToken = default,
        string folderOrder = FolderOrders.First,
        bool showProtectedSystemFiles = false)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return Array.Empty<FileEntry>();

        var entries = new List<FileEntry>();
        try
        {
            foreach (FileSystemInfo info in new DirectoryInfo(path).EnumerateFileSystemInfos("*", Options))
            {
                if (!ShouldInclude(info, showHidden, showProtectedSystemFiles)) continue;
                if (cancellationToken.IsCancellationRequested) break;
                try
                {
                    entries.Add(FileEntry.From(info));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return SortEntries(entries, sortColumn, descending, folderOrder);
    }

    /// <summary>
    /// 目录项纳入列表的可见性规则：
    /// 隐藏文件需 showHidden；System 文件还需 showProtectedSystemFiles 同时为真。
    /// 符号链接/junction 不进入列表（避免展开成环），由树/搜索单独处理。
    /// </summary>
    public static bool ShouldInclude(FileSystemInfo info, bool showHidden, bool showProtectedSystemFiles)
    {
        if (PathSafety.IsReparsePoint(info.FullName)) return false;
        bool hidden = (info.Attributes & FileAttributes.Hidden) != 0;
        bool system = (info.Attributes & FileAttributes.System) != 0;
        if (hidden && !showHidden) return false;
        if (system && (!showHidden || !showProtectedSystemFiles)) return false;
        return true;
    }

    /// <summary>搜索结果硬上限，防止大盘递归搜索一次性物化几十万项撑爆内存（防止撑爆内存）。0 = 不限。</summary>
    public const int DefaultMaxResults = 5000;

    /// <summary>
    /// 按文件名搜索；recursive=true 时包含子目录。
    /// maxResults &gt; 0 时最多收集这么多条（达到即停止枚举，返回前仍完整排序）。
    /// </summary>
    public static FileEntry[] Search(
        string path,
        string query,
        bool recursive,
        FileSortColumn sortColumn = FileSortColumn.Name,
        bool descending = false,
        bool showHidden = false,
        CancellationToken cancellationToken = default,
        bool searchContent = false,
        string folderOrder = FolderOrders.First,
        bool showProtectedSystemFiles = false,
        int maxResults = 0)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return Array.Empty<FileEntry>();
        if (string.IsNullOrWhiteSpace(query)) return Scan(path, sortColumn, descending, showHidden, cancellationToken, folderOrder, showProtectedSystemFiles);

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = recursive,
            // 关键：跳过 junction / 符号链接（ReparsePoint）。Windows 用户目录下有大量
            // “Application Data” 之类的 junction 指回父目录，递归枚举若进入会形成环并卡死
            // （实测 C:\Users\Carey 递归搜索 15 秒不出结果 = 用户看到的“假搜索”）。
            // 隐藏/系统文件不放进 skip，仍由 ShouldInclude 按 showHidden/showProtected 过滤。
            AttributesToSkip = FileAttributes.ReparsePoint,
            MaxRecursionDepth = 32,
        };
        var entries = new List<FileEntry>();
        try
        {
            foreach (FileSystemInfo info in new DirectoryInfo(path).EnumerateFileSystemInfos("*", options))
            {
                if (!ShouldInclude(info, showHidden, showProtectedSystemFiles)) continue;
                if (cancellationToken.IsCancellationRequested) break;
                bool nameHit = info.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!nameHit)
                {
                    // 文件名不命中时，再按内容匹配（仅在开关打开且是文本文件时）。
                    if (!searchContent || info is not FileInfo ||
                        !FileContentSearcher.Matches(info.FullName, query, cancellationToken)) continue;
                }
                try
                {
                    entries.Add(FileEntry.From(info));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (maxResults > 0 && entries.Count >= maxResults) break;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return SortEntries(entries, sortColumn, descending, folderOrder);
    }

    /// <summary>
    /// 跨多个根目录（如整台电脑的各盘符）搜索：逐根调用 Search，合并后统一排序并按 maxResults 截断。
    /// 单盘不可访问/无权限由 Search 内部吞掉，不影响其它盘。
    /// </summary>
    public static FileEntry[] SearchAll(
        IEnumerable<string> paths,
        string query,
        FileSortColumn sortColumn = FileSortColumn.Name,
        bool descending = false,
        bool showHidden = false,
        CancellationToken cancellationToken = default,
        bool searchContent = false,
        string folderOrder = FolderOrders.First,
        bool showProtectedSystemFiles = false,
        int maxResults = 0)
    {
        var all = new List<FileEntry>();
        foreach (string path in paths)
        {
            if (cancellationToken.IsCancellationRequested) break;
            FileEntry[] part = Search(path, query, recursive: true, sortColumn, descending,
                showHidden, cancellationToken, searchContent, folderOrder, showProtectedSystemFiles,
                maxResults > 0 ? maxResults - all.Count : 0);
            all.AddRange(part);
            if (maxResults > 0 && all.Count >= maxResults) break;
        }
        if (maxResults > 0 && all.Count > maxResults) all.RemoveRange(maxResults, all.Count - maxResults);
        return SortEntries(all, sortColumn, descending, folderOrder);
    }

    private static FileEntry[] SortEntries(List<FileEntry> entries, FileSortColumn column, bool descending, string folderOrder = FolderOrders.First)
    {
        entries.Sort((a, b) =>
        {
            // 文件夹分组独立于升降序（分组不受降序翻转影响）。
            if (folderOrder != FolderOrders.None && a.IsDirectory != b.IsDirectory)
            {
                if (folderOrder == FolderOrders.Last) return a.IsDirectory ? 1 : -1;
                return a.IsDirectory ? -1 : 1;
            }
            // 空值（读取失败的时间）恒后置，不参与升降序翻转（空值恒后置）。
            bool aEmpty = IsEmpty(a, column);
            bool bEmpty = IsEmpty(b, column);
            if (aEmpty != bEmpty) return aEmpty ? 1 : -1;

            int result = column switch
            {
                FileSortColumn.Modified => a.LastWriteTime.CompareTo(b.LastWriteTime),
                FileSortColumn.Created => a.CreationTime.CompareTo(b.CreationTime),
                FileSortColumn.Type => string.Compare(a.TypeText, b.TypeText, StringComparison.OrdinalIgnoreCase),
                FileSortColumn.Extension => string.Compare(a.Extension, b.Extension, StringComparison.OrdinalIgnoreCase),
                FileSortColumn.Size => a.Length.CompareTo(b.Length),
                _ => CompareNatural(a.Name, b.Name),
            };
            // 全序兜底：自然序对 A.txt/a.txt 返回 0，必须用原始名再比一次，
            // 否则 List.Sort（不稳定 introsort）会让同键项顺序随机。
            if (result == 0) result = CompareNatural(a.Name, b.Name);
            if (result == 0) result = string.Compare(a.Name, b.Name, StringComparison.Ordinal);
            if (result == 0) result = string.Compare(a.FullPath, b.FullPath, StringComparison.Ordinal);
            return descending ? -result : result;
        });
        return entries.ToArray();
    }

    static bool IsEmpty(FileEntry entry, FileSortColumn column) => column switch
    {
        FileSortColumn.Modified => entry.LastWriteTime == default,
        FileSortColumn.Created => entry.CreationTime == default,
        FileSortColumn.Size => entry.IsDirectory,
        FileSortColumn.Type => string.IsNullOrEmpty(entry.TypeText),
        FileSortColumn.Extension => string.IsNullOrEmpty(entry.Extension),
        _ => string.IsNullOrEmpty(entry.Name),
    };

    /// <summary>
    /// 自然序：file2 排在 file10 之前，同时保持大小写不敏感。
    /// </summary>
    public static int CompareNatural(string left, string right)
    {
        int i = 0;
        int j = 0;
        while (i < left.Length && j < right.Length)
        {
            if (char.IsDigit(left[i]) && char.IsDigit(right[j]))
            {
                int startI = i;
                int startJ = j;
                while (i < left.Length && char.IsDigit(left[i])) i++;
                while (j < right.Length && char.IsDigit(right[j])) j++;
                string a = left.Substring(startI, i - startI).TrimStart('0');
                string b = right.Substring(startJ, j - startJ).TrimStart('0');
                if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
                int numberOrder = string.CompareOrdinal(a, b);
                if (numberOrder != 0) return numberOrder;
            }
            else
            {
                char a = char.ToUpperInvariant(left[i]);
                char b = char.ToUpperInvariant(right[j]);
                if (a != b) return a.CompareTo(b);
                i++;
                j++;
            }
        }
        return left.Length.CompareTo(right.Length);
    }

    public static string GetInitialPath()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Directory.Exists(home) ? home : AppContext.BaseDirectory;
    }

    public static (string Label, string Path)[] GetQuickPlaces()
    {
        var places = new List<(string, string)>();
        Add(places, "主页", Environment.SpecialFolder.UserProfile);
        Add(places, "桌面", Environment.SpecialFolder.DesktopDirectory);
        Add(places, "文档", Environment.SpecialFolder.MyDocuments);
        Add(places, "下载", Environment.SpecialFolder.UserProfile, "Downloads");

        if (OperatingSystem.IsWindows())
        {
            string? root = Path.GetPathRoot(GetInitialPath());
            if (!string.IsNullOrEmpty(root)) places.Add(("此电脑", root));
        }

        return places.ToArray();
    }

    private static void Add(List<(string, string)> places, string label, Environment.SpecialFolder folder)
    {
        string path = Environment.GetFolderPath(folder);
        if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) places.Add((label, path));
    }

    private static void Add(List<(string, string)> places, string label, Environment.SpecialFolder folder, string child)
    {
        string root = Environment.GetFolderPath(folder);
        if (string.IsNullOrEmpty(root)) return;
        string path = Path.Combine(root, child);
        if (Directory.Exists(path)) places.Add((label, path));
    }
}
