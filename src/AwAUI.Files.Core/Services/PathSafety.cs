using System;
using System.IO;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 文件操作的防御性规则（纯 BCL、UI 无关）。
/// 覆盖多类真实文件事故：
/// - Windows 保留设备名（CON/PRN/AUX/NUL/COM1-9/LPT1-9）导致创建/重命名失败；
/// - 把目录移动/复制到它自己或子目录造成递归套娃；
/// - 仅大小写变化的重命名在大小写不敏感文件系统上被误判为"同名"；
/// - 符号链接 / junction 造成目录遍历成环与重复计数；
/// - 删除盘符根 / UNC 共享根导致整盘清空；
/// - 长路径 8.3 短名与 \\?\ 前缀的归一化。
/// </summary>
public static class PathSafety
{
    static readonly string[] ReservedBase =
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>文件名是否命中 Windows 保留设备名（含 CON.txt 这种带扩展名形式）。</summary>
    public static bool IsReservedDeviceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string simple = name.Trim().Split('.')[0].TrimEnd(' ', '.');
        foreach (string reserved in ReservedBase)
            if (string.Equals(simple, reserved, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>新建/重命名名称是否合法：非空、非 . ..、无非法字符/分隔符、非保留名、无尾随点、长度合规。</summary>
    public static bool IsValidFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string trimmed = name.Trim();
        if (trimmed is "." or "..") return false;
        if (trimmed.EndsWith('.')) return false;
        if (trimmed.Length > 255) return false;
        if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        if (trimmed.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }) >= 0) return false;
        return !IsReservedDeviceName(trimmed);
    }

    /// <summary>规范化为可比较的 key：全路径、统一分隔符、去 \\?\ 前缀、去尾随分隔符、大小写不敏感。</summary>
    public static string NormalizeKey(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal)) full = full[4..];
        full = full.Replace('/', '\\').TrimEnd('\\');
        return full.ToLowerInvariant();
    }

    /// <summary>path 是否等于 parent 或位于 parent 之内（带路径边界，避免 C:\a2 误判为 C:\a 的子级）。</summary>
    public static bool IsWithin(string path, string parent)
    {
        string p = NormalizeKey(path);
        string q = NormalizeKey(parent);
        if (p.Length == 0 || q.Length == 0) return false;
        if (string.Equals(p, q, StringComparison.Ordinal)) return true;
        return p.StartsWith(q + "\\", StringComparison.Ordinal);
    }

    /// <summary>是否为文件系统根（盘符根 C:\ 或 UNC 共享根 \\server\share）——禁止整体删除/重命名。</summary>
    public static bool IsFileSystemRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string full = Path.GetFullPath(path);
            string? root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return false;
            return string.Equals(full.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>是否为符号链接 / junction / 挂载点（目录遍历必须跳过，否则成环）。</summary>
    public static bool IsReparsePoint(string path)
    {
        try
        {
            FileAttributes attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
