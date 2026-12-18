namespace AwAUI.Files.Core.Services;

/// <summary>
/// 纯 BCL 的文件扩展名→图标分类映射。UI 层只负责把分类翻译成 SvgDocument，
/// 分类规则放在 Core 是为了可单测、可跨宿主复用，且不含任何 UI 依赖。
/// </summary>
public static class FileIconCategorizer
{
    public const string Generic = "generic";
    public const string Image = "image";
    public const string Raw = "raw";
    public const string Video = "video";
    public const string Audio = "audio";
    public const string Archive = "archive";
    public const string Sheet = "sheet";
    public const string Pdf = "pdf";
    public const string Slides = "slides";
    public const string Markdown = "markdown";
    public const string Document = "document";
    public const string Text = "text";
    public const string Log = "log";
    public const string Config = "config";
    public const string Script = "script";
    public const string Code = "code";
    public const string Data = "data";
    public const string Database = "database";
    public const string Installer = "installer";
    public const string App = "app";
    public const string Library = "library";
    public const string Font = "font";
    public const string Subtitle = "subtitle";
    public const string Playlist = "playlist";
    public const string Contact = "contact";
    public const string Mail = "mail";
    public const string Link = "link";
    public const string Torrent = "torrent";
    public const string Ebook = "ebook";

    /// <summary>接受带点或不带点的扩展名，大小写不敏感；未知回落 generic。</summary>
    public static string ForExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension)) return Generic;
        string ext = extension.Trim().TrimStart('.').ToLowerInvariant();
        if (ext.Length == 0) return Generic;

        return ext switch
        {
            "png" or "jpg" or "jpeg" or "gif" or "bmp" or "webp" or "ico" or "tif" or "tiff" => Image,
            "heic" or "raw" or "cr2" or "nef" or "dng" or "arw" => Raw,
            "mp4" or "mkv" or "avi" or "mov" or "wmv" or "flv" or "webm" or "m4v" => Video,
            "mp3" or "wav" or "flac" or "aac" or "ogg" or "m4a" or "wma" => Audio,
            "zip" or "rar" or "7z" or "tar" or "gz" or "bz2" or "xz" or "iso" => Archive,
            "xls" or "xlsx" or "csv" or "tsv" or "ods" => Sheet,
            "pdf" => Pdf,
            "ppt" or "pptx" or "odp" => Slides,
            "md" or "markdown" => Markdown,
            "doc" or "docx" or "rtf" or "odt" => Document,
            "txt" => Text,
            "log" => Log,
            "ini" or "cfg" or "conf" or "toml" or "properties" or "env" => Config,
            "bat" or "cmd" or "ps1" or "sh" => Script,
            "cs" or "js" or "ts" or "tsx" or "jsx" or "py" or "java" or "c" or "cpp" or "h" or "hpp"
                or "go" or "rs" or "rb" or "php" or "html" or "htm" or "css" or "vue" or "razor" => Code,
            "json" or "xml" or "yaml" or "yml" => Data,
            "db" or "sqlite" or "mdb" or "accdb" or "sql" => Database,
            "msi" or "apk" or "appx" => Installer,
            "exe" or "app" or "com" => App,
            "dll" or "so" or "dylib" or "lib" => Library,
            "ttf" or "otf" or "woff" or "woff2" or "eot" => Font,
            "srt" or "ass" or "vtt" or "sub" => Subtitle,
            "m3u" or "m3u8" or "pls" => Playlist,
            "vcf" => Contact,
            "eml" or "msg" => Mail,
            "lnk" or "url" => Link,
            "torrent" => Torrent,
            "epub" or "mobi" or "azw3" => Ebook,
            _ => Generic,
        };
    }
}
