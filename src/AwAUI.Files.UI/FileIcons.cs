using System;
using System.Collections.Generic;
using AwAUI.UI;
using AwAUI.Svg;
using AwAUI.Files.Core.Services;

namespace AwAUI.Files.UI;

/// <summary>
/// 文件类型图标：自绘轻量分层 SVG，
/// 一次解析、进程级缓存，不依赖 Windows Shell 或图标字体。
/// </summary>
public static class FileIcons
{
    static readonly SvgParseOptions Options = new()
    {
        MaxInputLength = 64 * 1024,
        MaxDepth = 32,
    };

    static SvgDocument Parse(string svg) => SvgDocument.Parse(svg, Options);

    static readonly SvgDocument Folder = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M2.5 6.2c0-1 .8-1.7 1.8-1.7h4.2c.6 0 1.2.3 1.6.8l.9 1h9c1 0 1.9.8 1.9 1.8v1.4H2.5z" fill="#3b6fc4"/><path d="M2.5 8.9h19v8.9c0 1.1-.9 1.9-1.9 1.9H4.4c-1.1 0-1.9-.8-1.9-1.9z" fill="#5a95ec"/></svg>
""");

    static readonly SvgDocument Drive = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><rect x="2.5" y="6" width="19" height="12" rx="2" fill="#5b6472"/><path d="M2.5 8a2 2 0 0 1 2-2h15a2 2 0 0 1 2 2v1.2H2.5z" fill="#7a8494"/><circle cx="18.4" cy="14.6" r="1.25" fill="#4ade80"/></svg>
""");

    static readonly SvgDocument Generic = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="#e8eaee" stroke="#9aa3b2" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="#9aa3b2" stroke-width="1"/></svg>
""");

    static readonly SvgDocument Text = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="#e8f0ff" stroke="#7ba7e8" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="#7ba7e8" stroke-width="1"/><path d="M9 11h6M9 14h6M9 17h4" stroke="#3b82f6" stroke-width="1.2" stroke-linecap="round"/></svg>
""");

    static readonly SvgDocument Image = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="#f3eaff" stroke="#b79ce8" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="#b79ce8" stroke-width="1"/><rect x="8.5" y="10" width="7" height="6.5" rx="1" fill="none" stroke="#8b5cf6" stroke-width="1"/><circle cx="10.4" cy="11.9" r="1" fill="#8b5cf6"/><path d="M9 16l2-2 1.4 1.4 1.3-1.3L16 16" fill="none" stroke="#8b5cf6" stroke-width="1"/></svg>
""");

    static readonly SvgDocument Video = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="#ffeaf0" stroke="#e89cb2" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="#e89cb2" stroke-width="1"/><path d="M10.4 10.3l4.8 2.9-4.8 2.9z" fill="#ec4899"/></svg>
""");

    static readonly SvgDocument Audio = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="#fff1e6" stroke="#e8b58c" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="#e8b58c" stroke-width="1"/><path d="M11 16.2V10.4l4-1V15" fill="none" stroke="#f97316" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/><circle cx="10" cy="16.2" r="1.4" fill="#f97316"/><circle cx="14" cy="15" r="1.4" fill="#f97316"/></svg>
""");

    static readonly SvgDocument Archive = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="#fffbe6" stroke="#d9c96c" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="#d9c96c" stroke-width="1"/><rect x="10.4" y="10" width="3.2" height="7" rx="1" fill="none" stroke="#d19a17" stroke-width="1.2"/><path d="M10.4 12h3.2M10.4 14h3.2" stroke="#d19a17" stroke-width="1"/></svg>
""");

    static readonly SvgDocument Code = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="#e8fff4" stroke="#8ad6b0" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="#8ad6b0" stroke-width="1"/><path d="M10.6 11L8 13.3l2.6 2.3M13.4 11l2.6 2.3-2.6 2.3" fill="none" stroke="#10b981" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/></svg>
""");

    static readonly SvgDocument Sheet = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="#e9f8ea" stroke="#8fd094" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="#8fd094" stroke-width="1"/><rect x="8" y="10" width="8" height="7" fill="none" stroke="#22a06b" stroke-width="1"/><path d="M8 12.3h8M8 14.7h8M10.7 10v7M13.3 10v7" stroke="#22a06b" stroke-width="0.8"/></svg>
""");

    static readonly SvgDocument Pdf = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="#ffecec" stroke="#e8a0a0" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="#e8a0a0" stroke-width="1"/><path d="M8.5 17.5v-6h2.2a1.8 1.8 0 0 1 0 3.6H8.5" fill="none" stroke="#e11d48" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/></svg>
""");

    static readonly SvgDocument App = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="#eef0ff" stroke="#a0a8e8" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="#a0a8e8" stroke-width="1"/><rect x="8.4" y="10" width="7.2" height="6.2" rx="1" fill="none" stroke="#6366f1" stroke-width="1.2"/><path d="M10 13h4" stroke="#6366f1" stroke-width="1"/></svg>
""");

    static SvgDocument Paper(string paper, string border, string accent, string glyph) => Parse($"""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M6 2.5h8l4.5 4.5v14.5H6z" fill="{paper}" stroke="{border}" stroke-width="1"/><path d="M14 2.5V7h4.5" fill="none" stroke="{border}" stroke-width="1"/><path d="{glyph}" fill="none" stroke="{accent}" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"/></svg>
""");

    static readonly SvgDocument Markdown = Paper("#eef2ff", "#9aa8e8", "#4f46e5", "M8 16.5V10l2.2 2.6L12.5 10v6.5M16 10v6.5M14.3 14.8 16 16.5l1.7-1.7");
    static readonly SvgDocument Slides = Paper("#fff0e8", "#e8b595", "#ea580c", "M8 10.5h8v5.5H8zM12 16v1.6M9.6 17.6h4.8");
    static readonly SvgDocument Config = Paper("#f1f5f9", "#a9b5c4", "#64748b", "M8.5 11h7M8.5 14h7M10.5 9.6v2.8M13.5 12.6v2.8");
    static readonly SvgDocument Script = Paper("#ecfdf5", "#93d9bf", "#059669", "M8.5 11l2.2 2-2.2 2M12.5 15.5h3");
    static readonly SvgDocument Data = Paper("#eff6ff", "#9ebfee", "#2563eb", "M8.5 11c0-.8 1.6-1.4 3.5-1.4s3.5.6 3.5 1.4-1.6 1.4-3.5 1.4-3.5-.6-3.5-1.4zM8.5 11v4c0 .8 1.6 1.4 3.5 1.4s3.5-.6 3.5-1.4v-4");
    static readonly SvgDocument Database = Paper("#e0f2fe", "#8dc7e8", "#0284c7", "M8.5 10.5c0-.7 1.6-1.2 3.5-1.2s3.5.5 3.5 1.2-1.6 1.2-3.5 1.2-3.5-.5-3.5-1.2zM8.5 10.5v5c0 .7 1.6 1.2 3.5 1.2s3.5-.5 3.5-1.2v-5M8.5 13c0 .7 1.6 1.2 3.5 1.2s3.5-.5 3.5-1.2");
    static readonly SvgDocument Installer = Paper("#fef2f2", "#eaa8a8", "#dc2626", "M8.5 11.5h7v5h-7zM12 9.5v3.3M10.8 11.6 12 12.8l1.2-1.2");
    static readonly SvgDocument Library = Paper("#f5f3ff", "#b2a8e8", "#7c3aed", "M8.5 11.5h7v5h-7zM10.2 13.5h3.6M10.2 15h3.6");
    static readonly SvgDocument Font = Paper("#fdf4ff", "#dfa8e8", "#a21caf", "M9.8 15.5 12 10l2.2 5.5M10.7 14h2.6");
    static readonly SvgDocument Subtitle = Paper("#f0fdfa", "#95d8cf", "#0d9488", "M7.5 10.5h9v6h-9zM9.2 13h2.3M12.5 13h2.3M9.2 15h5.6");
    static readonly SvgDocument Playlist = Paper("#f7fee7", "#b8d98a", "#65a30d", "M8 11h5M8 14h5M8 17h3M15.5 12.5l3 1.8-3 1.8z");
    static readonly SvgDocument Contact = Paper("#ecfeff", "#9ad8e0", "#0891b2", "M12 11.2a1.6 1.6 0 1 0 0 3.2 1.6 1.6 0 0 0 0-3.2zM9.2 16.8c.5-1.2 1.6-1.8 2.8-1.8s2.3.6 2.8 1.8");
    static readonly SvgDocument Mail = Paper("#fff7ed", "#e8c79a", "#c2410c", "M8 11h8v6H8zM8 11l4 3 4-3");
    static readonly SvgDocument Link = Paper("#f8fafc", "#b1bdca", "#475569", "M10.5 13.5l3-3M9.8 11.2l1.2-1.2a2 2 0 0 1 2.8 2.8l-1.2 1.2M14.2 14.8l-1.2 1.2a2 2 0 0 1-2.8-2.8l1.2-1.2");
    static readonly SvgDocument Torrent = Paper("#fefce8", "#ddd07a", "#a16207", "M12 10v5M9.5 12.5 12 15l2.5-2.5M8.5 16.5h7");
    static readonly SvgDocument Ebook = Paper("#fff1f2", "#eaa8b8", "#e11d48", "M8 11.5c1.2-.8 2.6-.8 4 0 1.4-.8 2.8-.8 4 0v5c-1.2-.8-2.6-.8-4 0-1.4-.8-2.8-.8-4 0zM12 11.5v5");
    static readonly SvgDocument Raw = Paper("#f1f5f9", "#9fb4c8", "#0369a1", "M8.5 16.5 11 10l2.2 4 1.3-2 1 4.5");
    static readonly SvgDocument Log = Paper("#f8fafc", "#a9b8c9", "#64748b", "M8.5 10.5h7M8.5 13h7M8.5 15.5h4.5");
    static readonly SvgDocument Document = Paper("#f8fafc", "#a9b8c9", "#2563eb", "M8.5 10.5h7M8.5 13h7M8.5 15.5h5");

    /// <summary>按 HomeData 的 kind 分类返回图标。</summary>
    public static SvgDocument ForKind(string kind) => kind switch
    {
        "image" => Image,
        "video" or "media" => Video,
        "audio" => Audio,
        "archive" or "package" => Archive,
        "code" => Code,
        "document" or "text" => Text,
        _ => Generic,
    };

    // ---- 收藏夹语义图标（彩色描边，与参考实现一致的视觉层次） ----
    static readonly SvgDocument FavDesktop = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="#3b82f6" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/></svg>
""");

    static readonly SvgDocument FavDownload = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="#22a06b" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 4v11"/><path d="M7.5 10.5 12 15l4.5-4.5"/><path d="M5 19.5h14"/></svg>
""");

    static readonly SvgDocument FavDocuments = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="#4f7df3" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M7 3h7l4 4v14H7z"/><path d="M14 3v4h4"/><path d="M10 12h5M10 16h5"/></svg>
""");

    static readonly SvgDocument FavPictures = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="#a855f7" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><rect x="3.5" y="5" width="17" height="14" rx="2.5"/><circle cx="8.5" cy="10" r="1.4"/><path d="M4.5 17l4.8-4.3 3.4 2.9 3-2.4 4 3.8"/></svg>
""");

    static readonly SvgDocument FavMusic = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="#14a3a3" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M9 17V6l10-2v11"/><circle cx="6.5" cy="17.5" r="2.5"/><circle cx="16.5" cy="15.5" r="2.5"/></svg>
""");

    static readonly SvgDocument FavVideos = Parse("""
<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="#ef4444" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="6" width="13" height="12" rx="2.5"/><path d="M16 10.5l5-3v9l-5-3z"/></svg>
""");

    /// <summary>收藏夹入口图标（桌面/下载/文档/图片/音乐/视频）。</summary>
    public static SvgDocument Favorite(string label) => label switch
    {
        "桌面" => FavDesktop,
        "下载" => FavDownload,
        "文档" => FavDocuments,
        "图片" => FavPictures,
        "音乐" => FavMusic,
        "视频" => FavVideos,
        _ => Folder,
    };

    /// <summary>按条目返回图标文档；目录用双层文件夹，文件按扩展名分类。</summary>
    public static SvgDocument For(bool isDirectory, string extension)
    {
        if (isDirectory) return Folder;
        return ForExtension(extension);
    }

    /// <summary>磁盘图标（侧栏 / 主页卡片）。</summary>
    public static SvgDocument DriveIcon => Drive;

    /// <summary>文件夹图标（收藏夹 / 主页卡片）。</summary>
    public static SvgDocument FolderIcon => Folder;

    static SvgDocument ForExtension(string extension) => AwAUI.Files.Core.Services.FileIconCategorizer.ForExtension(extension) switch
    {
        AwAUI.Files.Core.Services.FileIconCategorizer.Image => Image,
        AwAUI.Files.Core.Services.FileIconCategorizer.Raw => Raw,
        AwAUI.Files.Core.Services.FileIconCategorizer.Video => Video,
        AwAUI.Files.Core.Services.FileIconCategorizer.Audio => Audio,
        AwAUI.Files.Core.Services.FileIconCategorizer.Archive => Archive,
        AwAUI.Files.Core.Services.FileIconCategorizer.Sheet => Sheet,
        AwAUI.Files.Core.Services.FileIconCategorizer.Pdf => Pdf,
        AwAUI.Files.Core.Services.FileIconCategorizer.Slides => Slides,
        AwAUI.Files.Core.Services.FileIconCategorizer.Markdown => Markdown,
        AwAUI.Files.Core.Services.FileIconCategorizer.Document => Document,
        AwAUI.Files.Core.Services.FileIconCategorizer.Text => Text,
        AwAUI.Files.Core.Services.FileIconCategorizer.Log => Log,
        AwAUI.Files.Core.Services.FileIconCategorizer.Config => Config,
        AwAUI.Files.Core.Services.FileIconCategorizer.Script => Script,
        AwAUI.Files.Core.Services.FileIconCategorizer.Code => Code,
        AwAUI.Files.Core.Services.FileIconCategorizer.Data => Data,
        AwAUI.Files.Core.Services.FileIconCategorizer.Database => Database,
        AwAUI.Files.Core.Services.FileIconCategorizer.Installer => Installer,
        AwAUI.Files.Core.Services.FileIconCategorizer.App => App,
        AwAUI.Files.Core.Services.FileIconCategorizer.Library => Library,
        AwAUI.Files.Core.Services.FileIconCategorizer.Font => Font,
        AwAUI.Files.Core.Services.FileIconCategorizer.Subtitle => Subtitle,
        AwAUI.Files.Core.Services.FileIconCategorizer.Playlist => Playlist,
        AwAUI.Files.Core.Services.FileIconCategorizer.Contact => Contact,
        AwAUI.Files.Core.Services.FileIconCategorizer.Mail => Mail,
        AwAUI.Files.Core.Services.FileIconCategorizer.Link => Link,
        AwAUI.Files.Core.Services.FileIconCategorizer.Torrent => Torrent,
        AwAUI.Files.Core.Services.FileIconCategorizer.Ebook => Ebook,
        _ => Generic,
    };

    // ---- 原生 Shell 图标（Windows 资源管理器的图标 + SVN/Git overlay 角标） ----
    // ImageSource 按 (路径, 尺寸, 是否目录) 缓存：FromBytes 需要稳定 key，且列表每次刷新都会重建行，
    // 不缓存会对同一文件重复解码 PNG。文件不存在时用路径本身做 key，仍能拿到 UseFileAttributes 推断的系统图标。

    static readonly Dictionary<string, ImageSource?> _shellCache = new(StringComparer.OrdinalIgnoreCase);
    const int MaxShellCache = 512;

    static ImageSource? CachedIcon(string path, int size, bool isDirectory, bool overlay)
    {
        string key = (overlay ? "o|" : "i|") + size + "|" + (isDirectory ? "d|" : "f|") + path;
        if (_shellCache.TryGetValue(key, out ImageSource? cached)) return cached;
        byte[]? bytes = overlay
            ? ShellIconProvider.Overlay(path, size, isDirectory)
            : ShellIconProvider.Icon(path, size, isDirectory);
        ImageSource? source = bytes is null ? null : ImageSource.FromBytes(bytes, key);
        if (_shellCache.Count >= MaxShellCache) _shellCache.Clear();
        _shellCache[key] = source;
        return source;
    }

    /// <summary>
    /// 生成文件/文件夹图标节点：Windows 上有原生 Shell 图标则用 Image（带 overlay 角标叠加），
    /// 否则回退到自绘 SVG。className 为外层容器样式（如 "file-kind"）。
    /// </summary>
    public static Node ForEntry(string fullPath, string extension, bool isDirectory, float size, string className)
    {
        if (ShellIconProvider.IsAvailable)
        {
            ImageSource? main = CachedIcon(fullPath, (int)size, isDirectory, overlay: false);
            if (main is not null)
            {
                var children = new NodeList
                {
                    new Image { Source = main, Width = size, Height = size, Class = "shell-icon-main" },
                };
                ImageSource? overlay = CachedIcon(fullPath, (int)size, isDirectory, overlay: true);
                if (overlay is not null)
                    children.Add(new Image { Source = overlay, Width = size * 0.5f, Height = size * 0.5f, Class = "shell-icon-overlay" });
                return new Div { Class = "shell-icon " + className, Children = children };
            }
        }
        return new global::AwAUI.UI.Svg(For(isDirectory, extension)) { Width = size, Height = size, Class = className };
    }

    /// <summary>供网格/详情标记使用：有原生主图标时返回它，否则 null（标记走 Svg 分支）。</summary>
    public static ImageSource? TryShellIcon(string fullPath, bool isDirectory, int size) =>
        ShellIconProvider.IsAvailable ? CachedIcon(fullPath, size, isDirectory, overlay: false) : null;

    /// <summary>供标记叠加角标：无角标返回 null。</summary>
    public static ImageSource? TryShellOverlay(string fullPath, bool isDirectory, int size) =>
        ShellIconProvider.IsAvailable ? CachedIcon(fullPath, size, isDirectory, overlay: true) : null;
}
