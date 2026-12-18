using System;
using System.Collections.Generic;
using System.IO;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 设置项背后的纯行为函数（UI 无关，可单测）。集中放置避免散落在组件脚本里无法回归。
/// </summary>
public static class SettingBehaviors
{
    static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico", ".svg",
    };

    /// <summary>Quick Look 预览类型分类：图片 / 文本 / 无。统一预览窗格与空格浮层的扩展名口径。</summary>
    public static string QuickLookKind(string? extension)
    {
        if (string.IsNullOrEmpty(extension)) return "none";
        return ImageExtensions.Contains(extension) ? "image"
            : FileContentSearcher.IsTextFile("x" + extension) ? "text"
            : "none";
    }

    /// <summary>
    /// 树上定位到 path 需要展开的祖先目录（含盘符根，按由浅到深）。
    /// 用于「树跟随当前文件夹」：导航后展开这些节点即可让当前文件夹可见。
    /// </summary>
    public static string[] TreeAncestorsOf(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return Array.Empty<string>();
        string full;
        try { full = Path.GetFullPath(path.Trim()); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return Array.Empty<string>(); }

        var found = new List<string>();
        string? parent = Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        while (!string.IsNullOrEmpty(parent))
        {
            found.Add(parent);
            string? next = Path.GetDirectoryName(parent);
            if (string.Equals(next, parent, StringComparison.OrdinalIgnoreCase)) break;
            parent = next;
        }
        found.Reverse();
        return found.ToArray();
    }

    /// <summary>
    /// 重命名是否改变了扩展名（用于「扩展名更改时警告」）。
    /// 原扩展名为空（目录/无扩展名）时不告警。
    /// </summary>
    public static bool ExtensionWouldChange(string finalName, string? originalExtension)
    {
        if (string.IsNullOrEmpty(originalExtension)) return false;
        string newExtension = Path.GetExtension(finalName);
        return !string.Equals(newExtension, originalExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 标签位置规范化：仅接受「顶部/标题栏/侧栏」，其它值回落「顶部」（设置项「标签位置」）。
    /// </summary>
    public static string NormalizeTabPosition(string? value) => value switch
    {
        "标题栏" or "侧栏" or "顶部" => value,
        _ => "顶部",
    };

    /// <summary>标签位置对应的 CSS key（供根 class 使用，保证三处渲染一致）。</summary>
    public static string TabPositionCssKey(string? value) => NormalizeTabPosition(value) switch
    {
        "标题栏" => "titlebar",
        "侧栏" => "side",
        _ => "top",
    };

    /// <summary>
    /// 可见的搜索范围选项。关闭「整台电脑搜索」时不暴露该范围（避免给出无能力的假选项）。
    /// </summary>
    public static string[] VisibleSearchScopes(bool allowWholeComputer) =>
        allowWholeComputer
            ? new[] { "当前文件夹", "包含文件夹", "整台电脑" }
            : new[] { "当前文件夹", "包含文件夹" };
}
