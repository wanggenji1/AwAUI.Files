using System;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 搜索面板的高级过滤（Type / Size / Date 条件）。
/// 纯函数、UI 无关：输入已按文件名搜索出来的条目，按条件收窄结果。
/// 任何条件为 "any" 或未知值都不过滤，保证旧调用零行为变化。
/// </summary>
public static class SearchFilters
{
    public const string Any = "any";

    public static readonly string[] TypeOptions = ["any", "folder", "document", "image", "audio", "video", "archive", "code", "app"];
    public static readonly string[] SizeOptions = ["any", "gt1mb", "gt100mb", "gt1gb", "empty"];
    public static readonly string[] DateOptions = ["any", "today", "week", "month", "year"];

    public static FileEntry[] Apply(
        FileEntry[] entries,
        string? type,
        string? size,
        string? date,
        DateTimeOffset now)
    {
        if (entries is null || entries.Length == 0) return entries ?? Array.Empty<FileEntry>();
        bool typeOn = !string.IsNullOrEmpty(type) && type != Any;
        bool sizeOn = !string.IsNullOrEmpty(size) && size != Any;
        bool dateOn = !string.IsNullOrEmpty(date) && date != Any;
        if (!typeOn && !sizeOn && !dateOn) return entries;

        var kept = new System.Collections.Generic.List<FileEntry>(entries.Length);
        foreach (FileEntry entry in entries)
        {
            if (typeOn && !MatchesType(entry, type!)) continue;
            if (sizeOn && !MatchesSize(entry, size!)) continue;
            if (dateOn && !MatchesDate(entry, date!, now)) continue;
            kept.Add(entry);
        }
        return kept.ToArray();
    }

    private static bool MatchesType(FileEntry entry, string type)
    {
        switch (type)
        {
            case "folder": return entry.IsDirectory;
            case "document":
                return !entry.IsDirectory && IsAny(entry.Extension, ".txt", ".md", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".pdf", ".rtf", ".csv");
            case "image":
                return !entry.IsDirectory && IsAny(entry.Extension, ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".svg", ".webp", ".ico", ".tif", ".tiff");
            case "audio":
                return !entry.IsDirectory && IsAny(entry.Extension, ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma");
            case "video":
                return !entry.IsDirectory && IsAny(entry.Extension, ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v");
            case "archive":
                return !entry.IsDirectory && IsAny(entry.Extension, ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso");
            case "code":
                return !entry.IsDirectory && IsAny(entry.Extension, ".cs", ".cpp", ".c", ".h", ".hpp", ".java", ".js", ".ts", ".py", ".rs", ".go", ".html", ".css", ".json", ".xml", ".yml", ".yaml", ".sh", ".ps1", ".sql");
            case "app":
                return !entry.IsDirectory && IsAny(entry.Extension, ".exe", ".msi", ".app", ".dmg", ".apk", ".msix");
            default: return true;
        }
    }

    private static bool IsAny(string extension, params string[] candidates)
    {
        if (string.IsNullOrEmpty(extension)) return false;
        foreach (string candidate in candidates)
            if (string.Equals(extension, candidate, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool MatchesSize(FileEntry entry, string size)
    {
        if (entry.IsDirectory) return false;
        const long mb = 1024L * 1024L;
        switch (size)
        {
            case "gt1mb": return entry.Length > 1 * mb;
            case "gt100mb": return entry.Length > 100 * mb;
            case "gt1gb": return entry.Length > 1024 * mb;
            case "empty": return entry.Length == 0;
            default: return true;
        }
    }

    private static bool MatchesDate(FileEntry entry, string date, DateTimeOffset now)
    {
        DateTimeOffset modified = entry.LastWriteTime;
        if (modified == default) return false;
        switch (date)
        {
            // 未来时间戳（系统时钟错误/跨时区文件）不应算作"今天/本周"，否则筛选结果失真。
            case "today": return modified.Date >= now.Date && modified <= now;
            case "week": return modified >= now.AddDays(-7) && modified <= now;
            case "month": return modified >= now.AddMonths(-1) && modified <= now;
            case "year": return modified >= now.AddYears(-1) && modified <= now;
            default: return true;
        }
    }
}
