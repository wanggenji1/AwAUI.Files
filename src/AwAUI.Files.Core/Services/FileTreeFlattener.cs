using System;
using System.Collections.Generic;
using System.IO;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 把顶层 FileEntry 列表按需展开成带缩进的扁平列表，供右侧列表视图做树形展开。
/// 只展开用户显式点击过的目录（expanded 集合），默认全部折叠；带深度/容量/异常保护。
/// </summary>
public static class FileTreeFlattener
{
    public const int MaxDepth = 8;
    public const int MaxTotalRows = 4000;

    public static FileEntry[] Flatten(
        FileEntry[] roots,
        ISet<string> expanded,
        bool showHidden = false,
        FileSortColumn sortColumn = FileSortColumn.Name,
        bool descending = false,
        string folderOrder = FolderOrders.First)
    {
        var rows = new List<FileEntry>(roots.Length);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 顶层去重：收藏夹/历史可能重复，junction/符号链接/大小写差异也会指向同一路径。
        // 不去重会出现重复行。
        var emittedRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (FileEntry root in roots)
        {
            if (!emittedRoots.Add(root.FullPath)) continue;
            AddWithChildren(root, 0, expanded, visiting, rows, showHidden, sortColumn, descending, folderOrder);
            if (rows.Count >= MaxTotalRows) break;
        }
        return rows.ToArray();
    }

    static void AddWithChildren(
        FileEntry entry,
        int depth,
        ISet<string> expanded,
        HashSet<string> visiting,
        List<FileEntry> rows,
        bool showHidden,
        FileSortColumn sortColumn,
        bool descending,
        string folderOrder)
    {
        if (rows.Count >= MaxTotalRows) return;

        bool canExpand = entry.IsDirectory && depth < MaxDepth && !entry.FullPath.StartsWith("::{", StringComparison.Ordinal);
        bool isExpanded = canExpand && expanded.Contains(entry.FullPath);
        rows.Add(entry.WithTreeState(depth, canExpand, isExpanded));

        if (!isExpanded) return;
        if (!visiting.Add(entry.FullPath)) return;
        try
        {
            FileEntry[] children = DirectoryScanner.Scan(entry.FullPath, sortColumn, descending, showHidden, default, folderOrder);
            foreach (FileEntry child in children)
            {
                AddWithChildren(child, depth + 1, expanded, visiting, rows, showHidden, sortColumn, descending, folderOrder);
                if (rows.Count >= MaxTotalRows) break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 目录不可读时保持折叠行，不抛给 UI。
        }
        finally
        {
            visiting.Remove(entry.FullPath);
        }
    }
}
