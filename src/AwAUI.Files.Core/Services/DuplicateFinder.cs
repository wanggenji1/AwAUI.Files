using System;
using System.Collections.Generic;
using System.IO;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>一组内容相同的文件（SHA-256 一致）。Files[0] 视为保留项，其余为可删除副本。</summary>
public sealed class DuplicateGroup
{
    public string Hash { get; }
    public long Length { get; }
    public FileEntry[] Files { get; }
    public long WastedBytes => Length * Math.Max(0, Files.Length - 1);

    public DuplicateGroup(string hash, long length, FileEntry[] files)
    {
        Hash = hash;
        Length = length;
        Files = files;
    }
}

/// <summary>
/// 重复文件查找：先用长度分桶（O(n) 廉价过滤），同长度才算 SHA-256（昂贵），避免对全盘每个文件做哈希。
/// 哈希函数可注入便于单测；异常/读取失败的文件被跳过而不是让整批失败。
/// </summary>
public static class DuplicateFinder
{
    public const long MinBytes = 1; // 空文件无意义，跳过

    /// <summary>
    /// 在给定文件中查找重复组。hashOf 默认走 FileIntegrity.ComputeSha256；返回 null 表示该读取失败，跳过该文件。
    /// </summary>
    public static DuplicateGroup[] Find(
        IEnumerable<FileEntry> entries,
        Func<string, string?>? hashOf = null,
        int maxFiles = 20000)
    {
        if (entries is null) return Array.Empty<DuplicateGroup>();
        hashOf ??= FileIntegrity.ComputeSha256;

        // 1) 按长度分桶，只有 ≥2 个文件的桶才可能有重复。
        var byLength = new Dictionary<long, List<FileEntry>>();
        int count = 0;
        foreach (FileEntry entry in entries)
        {
            if (count++ >= maxFiles) break;
            if (entry.IsDirectory || entry.Length < MinBytes || entry.FullPath.StartsWith("::", StringComparison.Ordinal)) continue;
            if (!byLength.TryGetValue(entry.Length, out List<FileEntry>? bucket))
                byLength[entry.Length] = bucket = new List<FileEntry>();
            bucket.Add(entry);
        }

        var result = new List<DuplicateGroup>();
        foreach (var kv in byLength)
        {
            if (kv.Value.Count < 2) continue;
            // 2) 同长度才算哈希，按哈希再分桶。
            var byHash = new Dictionary<string, List<FileEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (FileEntry entry in kv.Value)
            {
                string? hash;
                try { hash = hashOf(entry.FullPath); }
                catch { hash = null; }
                if (string.IsNullOrEmpty(hash)) continue;
                if (!byHash.TryGetValue(hash, out List<FileEntry>? group))
                    byHash[hash] = group = new List<FileEntry>();
                group.Add(entry);
            }
            foreach (var hkv in byHash)
                if (hkv.Value.Count >= 2)
                    result.Add(new DuplicateGroup(hkv.Key, kv.Key, hkv.Value.ToArray()));
        }
        result.Sort((a, b) => b.WastedBytes.CompareTo(a.WastedBytes)); // 浪费空间大的排前
        return result.ToArray();
    }

    /// <summary>从重复组生成待删除路径（保留每组第一个，删除其余），供 FileOperations.Delete 批量删除。</summary>
    public static string[] PathsToDelete(DuplicateGroup[] groups)
    {
        var list = new List<string>();
        foreach (DuplicateGroup group in groups)
            for (int i = 1; i < group.Files.Length; i++)
                list.Add(group.Files[i].FullPath);
        return list.ToArray();
    }
}
