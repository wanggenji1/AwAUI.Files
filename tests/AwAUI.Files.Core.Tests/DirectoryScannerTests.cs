using System;
using System.IO;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class DirectoryScannerTests
{
    [Fact]
    public void CompareNatural_NumbersAreOrderedNumerically()
    {
        Assert.True(DirectoryScanner.CompareNatural("file2.txt", "file10.txt") < 0);
        Assert.True(DirectoryScanner.CompareNatural("图10.jpg", "图2.jpg") > 0);
        Assert.Equal(0, DirectoryScanner.CompareNatural("ABC.txt", "abc.txt"));
    }

    [Fact]
    public void Scan_DirectoriesFirst_ThenNaturalNameOrder()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "folder2"));
            Directory.CreateDirectory(Path.Combine(root, "folder10"));
            File.WriteAllText(Path.Combine(root, "file2.txt"), "x");
            File.WriteAllText(Path.Combine(root, "file10.txt"), "x");

            FileEntry[] entries = DirectoryScanner.Scan(root);

            Assert.Equal(new[] { "folder2", "folder10", "file2.txt", "file10.txt" },
                Array.ConvertAll(entries, e => e.Name));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Search_Recursive_MatchesFileName()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-search-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        try
        {
            File.WriteAllText(Path.Combine(root, "sub", "unique-match.txt"), "x");
            File.WriteAllText(Path.Combine(root, "other.txt"), "x");

            Assert.Single(DirectoryScanner.Search(root, "unique", recursive: true));
            Assert.Empty(DirectoryScanner.Search(root, "unique", recursive: false));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Search_MaxResults_CapsCollectedEntries()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-cap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            for (int i = 0; i < 12; i++) File.WriteAllText(Path.Combine(root, "cap" + i.ToString("D2") + ".txt"), "x");

            FileEntry[] all = DirectoryScanner.Search(root, "cap", recursive: false);
            FileEntry[] capped = DirectoryScanner.Search(root, "cap", recursive: false, maxResults: 5);

            Assert.Equal(12, all.Length);
            Assert.Equal(5, capped.Length);
            // 枚举顺序不保证，但收集到的必须是匹配项且已被排序。
            Assert.All(capped, e => Assert.StartsWith("cap", e.Name));
            Assert.Equal(
                Array.ConvertAll(capped, e => e.Name),
                capped.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Select(e => e.Name).ToArray());
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Scan_SameKeyDifferentNames_HaveStableTotalOrder()
    {
        // 同名同大小同时间但不同名：CompareNatural 可能因大小写归一返回 0，
        // 必须靠 Ordinal 兜底保证 List.Sort 结果确定。
        string root = Path.Combine(Path.GetTempPath(), "awfiles-case-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "alpha.txt"), "1");
            File.WriteAllText(Path.Combine(root, "beta.txt"), "1");
            File.WriteAllText(Path.Combine(root, "gamma.txt"), "1");

            FileEntry[] first = DirectoryScanner.Scan(root);
            FileEntry[] second = DirectoryScanner.Scan(root);
            Assert.Equal(Array.ConvertAll(first, e => e.FullPath), Array.ConvertAll(second, e => e.FullPath));
            Assert.Equal(3, first.Length);
            Assert.Equal(new[] { "alpha.txt", "beta.txt", "gamma.txt" }, Array.ConvertAll(first, e => e.Name));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Scan_Descending_KeepsFoldersGroupedFirst()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-desc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "zdir"));
            File.WriteAllText(Path.Combine(root, "afile.txt"), "x");

            FileEntry[] entries = DirectoryScanner.Scan(root, FileSortColumn.Name, descending: true);
            Assert.True(entries[0].IsDirectory);
            Assert.False(entries[1].IsDirectory);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ShouldInclude_SystemFile_RequiresBothSwitches()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-sys-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "sys.ini");
            File.WriteAllText(file, "x");
            if (OperatingSystem.IsWindows()) File.SetAttributes(file, FileAttributes.Hidden | FileAttributes.System);
            var info = new FileInfo(file);

            bool included = DirectoryScanner.ShouldInclude(info, showHidden: true, showProtectedSystemFiles: false);
            if (OperatingSystem.IsWindows()) Assert.False(included);
            Assert.True(DirectoryScanner.ShouldInclude(info, showHidden: true, showProtectedSystemFiles: true));
        }
        finally
        {
            string file = Path.Combine(root, "sys.ini");
            if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FileColumns_ExposeConsistentValues()
    {
        var entry = new FileEntry("a.txt", "C:\\a.txt", false, false, 12,
            DateTimeOffset.UnixEpoch, ".txt", "TXT 文件", "12 B", "2026-01-01 00:00");

        Assert.Equal("a.txt", FileColumns.All[0].ValueOf(entry));
        Assert.Equal("TXT 文件", FileColumns.All[2].ValueOf(entry));
        Assert.Equal("12 B", FileColumns.All[3].ValueOf(entry));
    }

    [Fact]
    public void SearchAll_AcrossRoots_MergesAndCaps()
    {
        string rootA = Path.Combine(Path.GetTempPath(), "awfiles-all-a-" + Guid.NewGuid().ToString("N"));
        string rootB = Path.Combine(Path.GetTempPath(), "awfiles-all-b-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootA);
        Directory.CreateDirectory(rootB);
        try
        {
            File.WriteAllText(Path.Combine(rootA, "needle-a.txt"), "x");
            File.WriteAllText(Path.Combine(rootB, "needle-b.txt"), "x");
            File.WriteAllText(Path.Combine(rootB, "haystack.txt"), "x");

            FileEntry[] all = DirectoryScanner.SearchAll(new[] { rootA, rootB }, "needle");
            Assert.Equal(2, all.Length);
            Assert.Contains(all, e => e.Name == "needle-a.txt");
            Assert.Contains(all, e => e.Name == "needle-b.txt");

            FileEntry[] capped = DirectoryScanner.SearchAll(new[] { rootA, rootB }, "needle", maxResults: 1);
            Assert.Single(capped);

            // 不存在的根不能拖垮其它根。
            FileEntry[] withMissing = DirectoryScanner.SearchAll(
                new[] { Path.Combine(rootA, "no-such"), rootB }, "needle");
            Assert.Contains(withMissing, e => e.Name == "needle-b.txt");
        }
        finally
        {
            Directory.Delete(rootA, recursive: true);
            Directory.Delete(rootB, recursive: true);
        }
    }

    [Fact]
    public void Search_Recursive_FindsDeepMatchWithoutLoop()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-rec-" + Guid.NewGuid().ToString("N"));
        string deep = Path.Combine(root, "a", "b", "c", "d");
        Directory.CreateDirectory(deep);
        try
        {
            File.WriteAllText(Path.Combine(deep, "needle-deep.txt"), "x");
            File.WriteAllText(Path.Combine(root, "haystack.txt"), "x");

            // 递归搜索必须找到深层匹配；非递归不应找到。
            FileEntry[] recursive = DirectoryScanner.Search(root, "needle", recursive: true);
            Assert.Contains(recursive, e => e.Name == "needle-deep.txt");

            FileEntry[] shallow = DirectoryScanner.Search(root, "needle", recursive: false);
            Assert.DoesNotContain(shallow, e => e.Name == "needle-deep.txt");

            // 超过最大递归深度的目录不应让搜索卡死或抛异常。
            FileEntry[] capped = DirectoryScanner.Search(root, "needle", recursive: true, maxResults: 1);
            Assert.Single(capped);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
