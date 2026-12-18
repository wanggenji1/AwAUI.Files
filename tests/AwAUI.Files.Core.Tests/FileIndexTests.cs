using System;
using System.IO;
using System.Linq;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class FileIndexTests
{
    static string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-index-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "deep", "nested"));
        return root;
    }

    [Fact]
    public void Query_FindsDeepMatch_WithoutWalkingDiskPerKeystroke()
    {
        string root = NewRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "deep", "nested", "unique-needle.txt"), "x");
            File.WriteAllText(Path.Combine(root, "haystack.txt"), "x");

            FileIndex index = FileIndex.Rebuild(root);
            var first = index.Query("unique", 100, false, false, recursive: true);
            var narrowed = index.Query("unique-nee", 100, false, false, recursive: true);

            Assert.Contains(first, e => e.Name == "unique-needle.txt");
            Assert.Contains(narrowed, e => e.Name == "unique-needle.txt");
            Assert.DoesNotContain(first, e => e.Name == "haystack.txt");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Query_CharMask_RejectsImpossibleNames()
    {
        string root = NewRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "alpha.txt"), "x");
            File.WriteAllText(Path.Combine(root, "omega.txt"), "x");
            FileIndex index = FileIndex.Rebuild(root);

            // 字母 z 完全不出现在任何名字里，必须零结果（不是靠逐个子串比较碰运气）。
            Assert.Empty(index.Query("zzz", 100, false, false, recursive: true));
            Assert.Single(index.Query("alpha", 100, false, false, recursive: true));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Query_StaleScore_DoesNotLeakAcrossQueries()
    {
        string root = NewRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "notepad.exe"), "x");
            FileIndex index = FileIndex.Rebuild(root);

            // 第一次查询给 notepad.exe 留下正分（复用 scratch.NameScore）。
            Assert.Single(index.Query("notepad", 100, false, false, recursive: true));

            // 第二次查询的字母 z 不在任何名字的掩码里，必须零结果。
            // 若未通过掩码的名字不清零旧分，节点扫描会读到上一轮残留的正分而误命中。
            Assert.Empty(index.Query("zzz", 100, false, false, recursive: true));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Query_FuzzySubsequence_MatchesNonContiguousLetters()
    {
        string root = NewRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "report-final.docx"), "x");
            FileIndex index = FileIndex.Rebuild(root);

            var hits = index.Query("rpt", 100, false, false, recursive: true);
            Assert.Contains(hits, e => e.Name == "report-final.docx");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Query_NonRecursive_ExcludesNestedItems()
    {
        string root = NewRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "deep", "nested", "needle.txt"), "x");
            File.WriteAllText(Path.Combine(root, "needle-top.txt"), "x");
            FileIndex index = FileIndex.Rebuild(root);

            Assert.Single(index.Query("needle", 100, false, false, recursive: false));
            Assert.Equal(2, index.Query("needle", 100, false, false, recursive: true).Length);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Query_RespectsLimit()
    {
        string root = NewRoot();
        try
        {
            for (int i = 0; i < 40; i++) File.WriteAllText(Path.Combine(root, "item" + i.ToString("D2") + ".txt"), "x");
            FileIndex index = FileIndex.Rebuild(root);
            Assert.Equal(5, index.Query("item", 5, false, false, recursive: true).Length);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void HasCache_FalseWithoutCache_TrueAfterRebuild()
    {
        string root = NewRoot();
        try
        {
            // 唯一 GUID 入口：缓存文件必然不存在，预热据此跳过而非反复重建大索引。
            Assert.False(FileIndex.HasCache(root));
            FileIndex.Rebuild(root); // 后台构建并落盘缓存
            Assert.True(FileIndex.HasCache(root));
        }
        finally
        {
            FileIndex.Invalidate(root); // 同时删磁盘缓存
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Rebuild_SkipsReparsePoints_AndBuildDirs()
    {
        string root = NewRoot();
        Directory.CreateDirectory(Path.Combine(root, "node_modules"));
        File.WriteAllText(Path.Combine(root, "node_modules", "inside.js"), "x");
        try
        {
            File.WriteAllText(Path.Combine(root, "keep.txt"), "x");
            FileIndex index = FileIndex.Rebuild(root);
            Assert.DoesNotContain(index.Query("inside", 100, false, false, recursive: true), e => e.Name == "inside.js");
            Assert.Contains(index.Query("keep", 100, false, false, recursive: true), e => e.Name == "keep.txt");
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
