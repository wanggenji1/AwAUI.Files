using System;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 展示格式纯函数：把 AppSettings 里的“二进制单位 / 日期格式”真正作用到 FileEntry 的
/// 预格式化文本上。UI 扫描完成后整体投影一次，Core 不依赖任何 UI 框架，便于单测。
/// </summary>
public static class DisplayFormatService
{
    public const string ShortDate = "短日期";
    public const string LongDate = "长日期";
    public const string RelativeDate = "相对时间";

    /// <summary>按设置重投影整批条目；目录大小文本保留“—”（文件夹大小由单独的计算路径负责）。</summary>
    public static FileEntry[] Apply(
        FileEntry[] source,
        bool binaryUnits,
        string dateFormat,
        DateTimeOffset now)
    {
        if (source is null || source.Length == 0) return source ?? Array.Empty<FileEntry>();
        var result = new FileEntry[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            FileEntry e = source[i];
            string size = e.IsDirectory ? e.SizeText : FileSizeFormatter.Format(e.Length, binaryUnits);
            string modified = FormatDate(e.LastWriteTime, dateFormat, now);
            result[i] = e.WithDisplayText(size, modified);
        }
        return result;
    }

    /// <summary>按“短日期 / 长日期 / 相对时间”格式化修改时间。</summary>
    public static string FormatDate(DateTimeOffset value, string dateFormat, DateTimeOffset now)
    {
        if (value == default) return "—";
        DateTimeOffset local = value.ToLocalTime();
        return dateFormat switch
        {
            LongDate => local.ToString("yyyy年M月d日 dddd HH:mm:ss"),
            RelativeDate => Relative(local, now.ToLocalTime()),
            _ => local.ToString("yyyy-MM-dd HH:mm"),
        };
    }

    static string Relative(DateTimeOffset value, DateTimeOffset now)
    {
        TimeSpan delta = now - value;
        if (delta.TotalSeconds < 0) return "刚刚";
        if (delta.TotalSeconds < 60) return "刚刚";
        if (delta.TotalMinutes < 60) return (int)delta.TotalMinutes + " 分钟前";
        if (delta.TotalHours < 24) return (int)delta.TotalHours + " 小时前";
        if (delta.TotalDays < 2) return "昨天";
        if (delta.TotalDays < 30) return (int)delta.TotalDays + " 天前";
        if (delta.TotalDays < 365) return (int)(delta.TotalDays / 30) + " 个月前";
        return (int)(delta.TotalDays / 365) + " 年前";
    }
}
