using System;
using System.IO;
using System.Security.Cryptography;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 复制后校验：逐字节内容比对（SHA-256），用于设置项「复制后校验」。
/// 纯 BCL、UI 无关；目录递归按相对路径逐文件比对，跳过符号链接/junction。
/// </summary>
public static class FileIntegrity
{
    /// <summary>计算文件 SHA-256 十六进制串；读取失败返回 null（不抛，交给调用方判失败）。</summary>
    public static string? ComputeSha256(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(stream));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// 校验复制结果是否与源一致。文件比 SHA-256；目录递归逐文件（按相对路径）比对；
    /// 任一文件缺失/哈希不符/读取失败返回 false。源目标类型不一致也返回 false。
    /// </summary>
    public static bool CopyMatches(string source, string target)
    {
        bool srcFile = File.Exists(source);
        bool dstFile = File.Exists(target);
        bool srcDir = Directory.Exists(source);
        bool dstDir = Directory.Exists(target);

        if (srcFile && dstFile) return string.Equals(ComputeSha256(source), ComputeSha256(target), StringComparison.Ordinal);
        if (srcDir && dstDir) return DirectoriesEqual(source, target);
        return false;
    }

    static bool DirectoriesEqual(string source, string target)
    {
        try
        {
            var visited = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return Walk(source, target, visited);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    static bool Walk(string source, string target, System.Collections.Generic.HashSet<string> visited)
    {
        string key = PathSafety.NormalizeKey(source);
        if (!visited.Add(key)) return true;

        string[] sourceFiles;
        string[] sourceDirs;
        try
        {
            sourceFiles = Directory.GetFiles(source);
            sourceDirs = Directory.GetDirectories(source);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }

        foreach (string file in sourceFiles)
        {
            if (PathSafety.IsReparsePoint(file)) continue;
            string relative = Path.GetRelativePath(source, file);
            string targetFile = Path.Combine(target, relative);
            if (!File.Exists(targetFile)) return false;
            if (!string.Equals(ComputeSha256(file), ComputeSha256(targetFile), StringComparison.Ordinal)) return false;
        }

        // 目标多出的文件也视为不一致（例如旧目标未被 GenerateUnique 改名的残留）。
        string[] targetFiles;
        try { targetFiles = Directory.GetFiles(target); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        if (targetFiles.Length != sourceFiles.Length) return false;

        foreach (string dir in sourceDirs)
        {
            if (PathSafety.IsReparsePoint(dir)) continue;
            string relative = Path.GetRelativePath(source, dir);
            string targetDir = Path.Combine(target, relative);
            if (!Directory.Exists(targetDir)) return false;
            if (!Walk(dir, targetDir, visited)) return false;
        }
        return true;
    }
}
