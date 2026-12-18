using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 压缩/解压（纯 BCL System.IO.Compression，net11 共享框架自带）。
/// 压缩：多选文件/目录 → 目标 zip；解压：zip → 目标目录。
/// 全部拒绝符号链接/junction（与 FileOperations/PathSafety 同防御，防套娃与越界写）。
/// 目标路径用唯一名生成，绝不覆盖既有文件。
/// </summary>
public static class ZipService
{
    public static bool IsZip(string path) =>
        ".zip".Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase);

    /// <summary>把多个源（文件或目录）压缩为一个 zip，返回实际 zip 路径；失败返回 null。</summary>
    public static string? Compress(IEnumerable<string> sources, string destinationDirectory, string? archiveName = null)
    {
        var list = sources.Where(s => !string.IsNullOrWhiteSpace(s) &&
            (File.Exists(s) || Directory.Exists(s)) &&
            !PathSafety.IsReparsePoint(s)).ToList();
        if (list.Count == 0 || !Directory.Exists(destinationDirectory)) return null;
        string name = string.IsNullOrWhiteSpace(archiveName) ? "压缩文件.zip" : archiveName!;
        if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) name += ".zip";
        string target = UniquePath(Path.Combine(destinationDirectory, name));
        try
        {
            using var stream = File.Create(target);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
            foreach (string source in list)
            {
                if (File.Exists(source))
                {
                    archive.CreateEntryFromFile(source, Path.GetFileName(source), CompressionLevel.Optimal);
                }
                else
                {
                    string root = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
                    AddDirectory(archive, source, root);
                }
            }
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            TryDelete(target);
            return null;
        }
    }

    /// <summary>解压 zip 到目标目录下的同名子目录（以 zip 文件名为目录名），返回该目录；失败返回 null。</summary>
    public static string? Extract(string zipPath, string destinationDirectory)
    {
        if (!File.Exists(zipPath) || !IsZip(zipPath) || string.IsNullOrWhiteSpace(destinationDirectory)) return null;
        try { Directory.CreateDirectory(destinationDirectory); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
        string baseName = Path.GetFileNameWithoutExtension(zipPath);
        string target = UniquePath(Path.Combine(destinationDirectory, baseName));
        try
        {
            Directory.CreateDirectory(target);
            string root = Path.GetFullPath(target);
            using var archive = ZipFile.OpenRead(zipPath);
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // 纯目录项
                string full = Path.GetFullPath(Path.Combine(root, entry.FullName));
                // Zip Slip 防御：条目不得越出目标目录（../ 或绝对路径）。
                if (!PathSafety.IsWithin(full, root)) continue;
                string? parent = Path.GetDirectoryName(full);
                if (parent is null) continue;
                Directory.CreateDirectory(parent);
                entry.ExtractToFile(full, overwrite: false);
            }
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    static void AddDirectory(ZipArchive archive, string dir, string entryRoot)
    {
        foreach (string file in Directory.EnumerateFiles(dir))
        {
            if (PathSafety.IsReparsePoint(file)) continue;
            string relative = Path.GetRelativePath(dir, file);
            archive.CreateEntryFromFile(file, Path.Combine(entryRoot, relative), CompressionLevel.Optimal);
        }
        foreach (string sub in Directory.EnumerateDirectories(dir))
        {
            if (PathSafety.IsReparsePoint(sub)) continue;
            AddDirectory(archive, sub, Path.Combine(entryRoot, Path.GetFileName(Path.TrimEndingDirectorySeparator(sub))));
        }
    }

    static string UniquePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path) ?? ".";
        string stem = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        for (int i = 2; i < 1024; i++)
        {
            string candidate = Path.Combine(dir, stem + " (" + i + ")" + ext);
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, stem + "-" + Guid.NewGuid().ToString("N") + ext);
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* 清理失败保留现场，不掩盖原始错误 */ }
    }
}
