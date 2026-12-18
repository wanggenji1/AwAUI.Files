using System;
using System.Collections.Generic;
using System.Linq;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 文件标签服务：标签存 AppSettings.FileTags（路径 → 逗号分隔），随设置持久化。
/// 纯静态无状态，路径比较统一 OrdinalIgnoreCase（Windows/UNC 大小写不敏感）。
/// </summary>
public static class TagService
{
    public const char Separator = ',';

    public static string[] TagsOf(AppSettings settings, string path)
    {
        if (settings?.FileTags is null || string.IsNullOrWhiteSpace(path)) return Array.Empty<string>();
        if (!settings.FileTags.TryGetValue(path, out string? value) || string.IsNullOrWhiteSpace(value)) return Array.Empty<string>();
        return value.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public static void AddTag(AppSettings settings, string path, string tag)
    {
        tag = (tag ?? "").Trim().Trim(Separator);
        if (settings?.FileTags is null || string.IsNullOrWhiteSpace(path) || tag.Length == 0) return;
        var tags = new List<string>(TagsOf(settings, path));
        if (tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))) return;
        tags.Add(tag);
        settings.FileTags[path] = string.Join(Separator, tags);
    }

    public static void RemoveTag(AppSettings settings, string path, string tag)
    {
        if (settings?.FileTags is null || string.IsNullOrWhiteSpace(path)) return;
        var tags = new List<string>(TagsOf(settings, path));
        tags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
        if (tags.Count == 0) settings.FileTags.Remove(path);
        else settings.FileTags[path] = string.Join(Separator, tags);
    }

    /// <summary>返回所有已用过的标签（去重、大小写不敏感、按字母排序），供筛选下拉。</summary>
    public static string[] AllTags(AppSettings settings)
    {
        if (settings?.FileTags is null) return Array.Empty<string>();
        return settings.FileTags.Values
            .SelectMany(v => (v ?? "").Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>按标签筛选路径集合（tag 为空返回全部）。</summary>
    public static string[] FilterByTag(AppSettings settings, IEnumerable<string> paths, string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return paths.ToArray();
        return paths.Where(p => TagsOf(settings, p).Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))).ToArray();
    }
}
