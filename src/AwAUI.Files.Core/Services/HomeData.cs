using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

public static class HomeData
{
    public static DriveInfoModel[] GetDrives()
    {
        var drives = new List<DriveInfoModel>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                long total = drive.TotalSize;
                long available = drive.AvailableFreeSpace;
                double used = ComputeUsedPercent(available, total);
                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? "本地磁盘"
                    : drive.VolumeLabel;
                drives.Add(new DriveInfoModel(
                    drive.Name,
                    label + " (" + drive.Name.TrimEnd('\\', '/') + ")",
                    available,
                    total,
                    used,
                    FileSizeFormatter.Format(available) + " 可用",
                    FileSizeFormatter.Format(total)));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return drives.ToArray();
    }

    /// <summary>
    /// 计算磁盘已用百分比（0-100）。必须先转 double 再相除，避免 long/long 整除恒为 0 导致所有盘都显示 100%。
    /// </summary>
    public static double ComputeUsedPercent(long availableBytes, long totalBytes)
    {
        if (totalBytes <= 0) return 0.0;
        double used = (1.0 - (double)availableBytes / totalBytes) * 100.0;
        return Math.Clamp(used, 0.0, 100.0);
    }

    /// <summary>单个候选文件夹最多检查的顶层文件数，避免大盘目录拖慢启动。</summary>
    const int MaxFilesPerFolder = 200;

    /// <summary>
    /// 真实"最近使用"：候选来自收藏夹/地址栏历史（都是文件夹路径），展开其下最近修改的顶层文件，
    /// 按修改时间倒序取前 max 条。旧版用 new FileInfo(目录).Exists 恒 false，导致最近文件几乎永远为空。
    /// 全程按解析后的 FullName 去重（短名/尾斜杠/大小写会指向同一文件），候选为空或全部失效返回空数组。
    /// </summary>
    public static RecentFile[] GetRecentFiles(IEnumerable<string>? candidatePaths = null, int max = 8)
    {
        max = Math.Max(0, max);
        if (max == 0) return Array.Empty<RecentFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<(string Path, DateTimeOffset Modified)>();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (candidatePaths is not null)
        {
            foreach (string candidate in candidatePaths)
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                // 尾随分隔符会让 FileInfo("file\\").FullName 仍带 '\\'、Name 为空（真实坑）；
                // Path 提供 root-safe 的裁剪，盘符根 "C:\\" 保持不变。
                string normalized = Path.TrimEndingDirectorySeparator(candidate);
                try
                {
                    if (Directory.Exists(normalized))
                    {
                        foreach (FileInfo info in new DirectoryInfo(normalized)
                                     .EnumerateFiles("*", SearchOption.TopDirectoryOnly).Take(MaxFilesPerFolder))
                        {
                            if (!seen.Add(info.FullName)) continue;
                            files.Add((info.FullName, info.LastWriteTimeUtc));
                        }
                        continue;
                    }
                    var fileInfo = new FileInfo(normalized);
                    if (!fileInfo.Exists || !seen.Add(fileInfo.FullName)) continue;
                    files.Add((fileInfo.FullName, fileInfo.LastWriteTimeUtc));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            }
        }
        files.Sort((a, b) => b.Modified.CompareTo(a.Modified));
        var result = new List<RecentFile>();
        foreach (var item in files)
        {
            if (result.Count >= max) break;
            string name = Path.GetFileName(item.Path);
            string dir = Path.GetDirectoryName(item.Path) ?? item.Path;
            // 复用展示层的相对时间口径，避免主页与详情列对同一文件显示不同的"几天前"。
            string when = DisplayFormatService.FormatDate(item.Modified, DisplayFormatService.RelativeDate, now);
            result.Add(new RecentFile(name, dir, when, KindOf(item.Path), item.Path));
        }
        return result.ToArray();
    }

    static string KindOf(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".ico") return "image";
        if (ext is ".zip" or ".7z" or ".rar" or ".tar" or ".gz") return "archive";
        if (ext is ".mp3" or ".wav" or ".mp4" or ".avi" or ".mkv") return "media";
        if (ext is ".txt" or ".md" or ".csv" or ".json" or ".xml" or ".cs" or ".log" or ".ini") return "text";
        return "file";
    }
}
