using System;
using System.Collections.Generic;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 右键「分组依据」的纯逻辑：在已排序的展示列表里插入分组标题行。
/// 分组不改变文件系统、不改变原数组，只投影出带标题的展示序列。
/// </summary>
public static class FileGrouping
{
    public const string HeaderPathPrefix = "::group::";
    public const string None = "无";
    public const string Type = "类型";
    public const string ModifiedDate = "修改日期";
    public const string CreatedDate = "创建日期";
    public const string Extension = "扩展名";
    public const string Name = "名称";
    public const string Size = "大小";

    public static readonly string[] Modes = { None, Type, ModifiedDate, CreatedDate, Extension, Name, Size };

    public static bool IsHeader(FileEntry entry) =>
        entry.FullPath.StartsWith(HeaderPathPrefix, StringComparison.Ordinal);

    /// <summary>取某条目在当前分组模式下的键；目录恒为「文件夹」组。空模式返回空串。</summary>
    public static string KeyOf(FileEntry entry, string mode)
    {
        if (entry.IsDirectory) return "文件夹";
        return mode switch
        {
            Type => string.IsNullOrEmpty(entry.Extension)
                ? "文件"
                : entry.Extension.TrimStart('.').ToUpperInvariant() + " 文件",
            ModifiedDate => DateGroup(entry.LastWriteTime),
            CreatedDate => DateGroup(entry.CreationTime == default ? entry.LastWriteTime : entry.CreationTime),
            Extension => string.IsNullOrEmpty(entry.Extension) ? "无扩展名" : entry.Extension.TrimStart('.').ToUpperInvariant(),
            Name => string.IsNullOrEmpty(entry.Name) ? "#" : char.ToUpperInvariant(entry.Name[0]).ToString(),
            Size => SizeGroup(entry.Length),
            _ => "",
        };
    }

    /// <summary>按本地化的相对日期分桶（今天/昨天/近 7 天/更早），与 FileSystemExpressions 风格一致。</summary>
    public static string DateGroup(DateTimeOffset time)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        if (time.Year == now.Year && time.DayOfYear == now.DayOfYear) return "今天";
        DateTimeOffset yesterday = now.AddDays(-1);
        if (time.Year == yesterday.Year && time.DayOfYear == yesterday.DayOfYear) return "昨天";
        if (time >= now.AddDays(-7)) return "最近 7 天";
        if (time >= now.AddMonths(-1)) return "最近 30 天";
        if (time.Year == now.Year) return now.ToString("yyyy 年 M 月");
        return time.Year.ToString();
    }

    /// <summary>按大小分桶；文件夹不参与（由 KeyOf 固定到「文件夹」组）。</summary>
    public static string SizeGroup(long bytes)
    {
        if (bytes < 1024L) return "小于 1 KB";
        if (bytes < 1024L * 1024) return "1 KB - 1 MB";
        if (bytes < 1024L * 1024 * 1024) return "1 MB - 1 GB";
        return "大于 1 GB";
    }

    /// <summary>
    /// 在已按某列排序的条目序列上插入分组标题行。相同 key 必须相邻（调用方已排序）；
    /// 不相邻的同 key 会各自成组（如实反映当前排序，不做二次重排）。
    /// </summary>
    public static FileEntry[] WithHeaders(FileEntry[] entries, string mode)
    {
        if (entries is null || entries.Length == 0 || mode == None) return entries ?? Array.Empty<FileEntry>();
        var result = new List<FileEntry>(entries.Length * 11 / 10 + 2);
        string? currentKey = null;
        foreach (FileEntry entry in entries)
        {
            if (IsHeader(entry)) continue; // 幂等：重复调用不叠加标题
            string key = KeyOf(entry, mode);
            if (!string.Equals(key, currentKey, StringComparison.Ordinal))
            {
                result.Add(Header(key, CountOf(entries, mode, key)));
                currentKey = key;
            }
            result.Add(entry);
        }
        return result.ToArray();
    }

    static int CountOf(FileEntry[] entries, string mode, string key)
    {
        int count = 0;
        foreach (FileEntry e in entries)
            if (!IsHeader(e) && string.Equals(KeyOf(e, mode), key, StringComparison.Ordinal)) count++;
        return count;
    }

    /// <summary>分组标题行用 Name 承载「组名（N 项）」，UI 检测 HeaderPathPrefix 后整行渲染为标题。</summary>
    static FileEntry Header(string key, int count) => new(
        key + "（" + count + " 项）", HeaderPathPrefix + key, false, false, 0, default,
        "", "", "", "", 0, false, false, false, null);
}
