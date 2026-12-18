using System;
using System.Collections.Generic;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>重复文件查找：按长度分桶 + 哈希分桶、注入哈希、跳过失败/小文件、删除路径生成。</summary>
public class DuplicateFinderTests
{
    static FileEntry F(string name, long length) =>
        new(name, @"C:\dir\" + name, false, false, length, default, ".bin", "文件", "", "");

    [Fact]
    public void Find_GroupsByIdenticalHash_OnlyWhenLengthMatches()
    {
        var entries = new[]
        {
            F("a.bin", 100), F("b.bin", 100), F("c.bin", 200), F("d.bin", 200), F("e.bin", 300),
        };
        var groups = DuplicateFinder.Find(entries, path => path.EndsWith("e.bin") ? "h" :
            path.EndsWith("a.bin") || path.EndsWith("b.bin") ? "same" :
            path.EndsWith("c.bin") || path.EndsWith("d.bin") ? "dup" : "other");
        Assert.Equal(2, groups.Length);
        Assert.All(groups, g => Assert.Equal(2, g.Files.Length));
        Assert.True(groups[0].WastedBytes >= groups[1].WastedBytes); // 浪费大的排前
    }

    [Fact]
    public void Find_SkipsFailedHash_AndDoesNotFormGroupFromOne()
    {
        var entries = new[] { F("a.bin", 100), F("b.bin", 100) };
        var groups = DuplicateFinder.Find(entries, path => path.EndsWith("a.bin") ? "h" : null);
        Assert.Empty(groups); // b 读取失败跳过，只剩 1 个 h 不成组
    }

    [Fact]
    public void Find_SkipsDirectoriesAndEmptyFiles()
    {
        var dir = new FileEntry("sub", @"C:\dir\sub", true, false, 0, default, "", "文件夹", "", "");
        var entries = new[] { dir, F("empty.bin", 0), F("empty2.bin", 0) };
        var groups = DuplicateFinder.Find(entries, _ => "h");
        Assert.Empty(groups);
    }

    [Fact]
    public void Find_RespectsMaxFilesCap()
    {
        var entries = new List<FileEntry>();
        for (int i = 0; i < 50; i++) entries.Add(F("f" + i + ".bin", 100));
        var groups = DuplicateFinder.Find(entries, _ => "same", maxFiles: 4);
        Assert.Single(groups);
        Assert.Equal(4, groups[0].Files.Length); // 只扫描前 4 个
    }

    [Fact]
    public void Find_GroupsBySameLength_WithDifferentHashes_NotDuplicate()
    {
        var entries = new[] { F("a.bin", 100), F("b.bin", 100) };
        var groups = DuplicateFinder.Find(entries, path => path.EndsWith("a.bin") ? "h1" : "h2");
        Assert.Empty(groups);
    }

    [Fact]
    public void PathsToDelete_KeepsFirstOfEachGroup()
    {
        var group = new DuplicateGroup("h", 100, new[] { F("a.bin", 100), F("b.bin", 100), F("c.bin", 100) });
        string[] paths = DuplicateFinder.PathsToDelete(new[] { group });
        Assert.Equal(2, paths.Length);
        Assert.DoesNotContain(@"C:\dir\a.bin", paths);
        Assert.Contains(@"C:\dir\b.bin", paths);
        Assert.Contains(@"C:\dir\c.bin", paths);
    }

    [Fact]
    public void HashException_DoesNotCrashBatch()
    {
        var entries = new[] { F("a.bin", 100), F("b.bin", 100) };
        var groups = DuplicateFinder.Find(entries, path => throw new IOException("坏盘"));
        Assert.Empty(groups);
    }
}
