using System;
using System.Collections.Generic;
using System.IO;

namespace AwAUI.Files.Core.Services;

public sealed record NetworkLocation(string path, string Name, string Kind);

/// <summary>枚举网络位置：映射的网络驱动器 + UNC 路径。</summary>
public static class NetworkLocations
{
    public static NetworkLocation[] List()
    {
        var result = new List<NetworkLocation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Network) continue;
                string path = drive.Name;
                if (!seen.Add(path)) continue;
                string name = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? path.TrimEnd(Path.DirectorySeparatorChar)
                    : drive.VolumeLabel + " (" + path.TrimEnd(Path.DirectorySeparatorChar) + ")";
                result.Add(new NetworkLocation(path, name, "mapped"));
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        // 常见 UNC 根（若主机可达才列出），作为网络发现的轻量兜底。
        string[] known = { "NETLOGON", "SYSVOL" };
        foreach (string share in known)
        {
            // UNC 格式 \\host\share：前导双反斜杠 + 单个分隔符。
            // 原实现中间多写了一个反斜杠（\\host\\share），Replace 又匹配不到，导致兜底永远失效。
            string unc = @"\\" + Environment.MachineName + @"\" + share;
            if (Directory.Exists(unc) && seen.Add(unc))
                result.Add(new NetworkLocation(unc, share + " (" + Environment.MachineName + ")", "unc"));
        }

        return result.ToArray();
    }

    /// <summary>
    /// 把用户手动添加的网络位置（UNC 或本地路径）并入发现结果。
    /// 路径归一化去重（NormalizeKey），重复添加幂等；Name 取 UNC 共享名/末段。
    /// 不检查可达性——离线添加的位置联网后自然可用（Directory.Exists 对网络盘会阻塞 UI）。
    /// </summary>
    public static NetworkLocation[] Merge(NetworkLocation[] discovered, string[] customPaths)
    {
        var result = new List<NetworkLocation>(discovered);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (NetworkLocation loc in discovered) seen.Add(PathSafety.NormalizeKey(loc.path));

        if (customPaths is null) return result.ToArray();
        foreach (string raw in customPaths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string path = raw.Trim();
            if (!path.StartsWith(@"\\", StringComparison.Ordinal) && path.EndsWith(Path.DirectorySeparatorChar))
                path = path.TrimEnd(Path.DirectorySeparatorChar);
            if (path.Length == 0 || !seen.Add(PathSafety.NormalizeKey(path))) continue;
            result.Add(new NetworkLocation(path, NameOf(path), "custom"));
        }
        return result.ToArray();
    }

    static string NameOf(string path)
    {
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar);
        // \\server\share → "share (server)"；普通路径 → 末段。
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            string[] parts = trimmed.TrimStart('\\').Split('\\');
            if (parts.Length >= 2 && parts[1].Length > 0) return parts[1] + " (" + parts[0] + ")";
            if (parts.Length == 1 && parts[0].Length > 0) return @"\\" + parts[0];
        }
        string leaf = Path.GetFileName(trimmed);
        return leaf.Length > 0 ? leaf : trimmed;
    }
}
