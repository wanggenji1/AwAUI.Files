using System;
using System.IO;
using System.Linq;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class ContentAndHomeTests
{
    [Fact]
    public void ContentSearch_FindsTextInsideFile_NotFileName()
    {
        string root = Path.Combine(Path.GetTempPath(), "awcontent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "notes.txt"), "the secret keyword is here");
            File.WriteAllText(Path.Combine(root, "other.txt"), "nothing relevant");
            File.WriteAllText(Path.Combine(root, "keyword.png"), "fake text with keyword");

            FileEntry[] byName = DirectoryScanner.Search(root, "keyword", false);
            FileEntry[] byContent = DirectoryScanner.Search(root, "keyword", false, searchContent: true);

            // 仅文件名搜索：只有 keyword.png 命中
            Assert.Single(byName);
            Assert.Contains(byName, e => e.Name == "keyword.png");
            // 内容搜索：keyword.png 仍因文件名命中；notes.txt 因内容含关键词新增命中；
            // other.txt 无命中。二进制扩展名不参与内容匹配。
            Assert.Equal(2, byContent.Length);
            Assert.Contains(byContent, e => e.Name == "keyword.png");
            Assert.Contains(byContent, e => e.Name == "notes.txt");
            Assert.DoesNotContain(byContent, e => e.Name == "other.txt");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ContentSearch_Disabled_DoesNotMatchContent()
    {
        string root = Path.Combine(Path.GetTempPath(), "awcontent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "notes.txt"), "unique-needle-12345");
            Assert.Empty(DirectoryScanner.Search(root, "unique-needle-12345", false));
            Assert.Single(DirectoryScanner.Search(root, "unique-needle-12345", false, searchContent: true));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void FolderSize_ComputesRecursiveTotal()
    {
        string root = Path.Combine(Path.GetTempPath(), "awsize-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        try
        {
            File.WriteAllBytes(Path.Combine(root, "a.bin"), new byte[100]);
            File.WriteAllBytes(Path.Combine(root, "sub", "b.bin"), new byte[250]);
            Assert.Equal(350, FolderSizeCalculator.Compute(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RecentFiles_OnlyReturnsExistingFiles_SortedNewestFirst()
    {
        string root = Path.Combine(Path.GetTempPath(), "awrecent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string older = Path.Combine(root, "older.txt");
            string newer = Path.Combine(root, "newer.txt");
            File.WriteAllText(older, "x");
            File.WriteAllText(newer, "y");
            File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddDays(-2));
            File.SetLastWriteTimeUtc(newer, DateTime.UtcNow.AddMinutes(-1));

            var candidates = new[] { older, newer, Path.Combine(root, "deleted.txt") };
            RecentFile[] recent = HomeData.GetRecentFiles(candidates);

            Assert.Equal(2, recent.Length);
            Assert.Equal("newer.txt", recent[0].Name);
            Assert.Equal(newer, recent[0].FullPath);
            Assert.All(recent, r => Assert.NotEqual("", r.When));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ComputeUsedPercent_UsesFloatingPointDivision_NotIntegerDivision()
    {
        // 修复前 available / total 是 long 整除恒为 0，所有磁盘都被算成已用 100%。
        Assert.InRange(HomeData.ComputeUsedPercent(117_900_000_000, 474_800_000_000), 75.0, 75.3);
        Assert.InRange(HomeData.ComputeUsedPercent(828_800_000_000, 908_000_000_000), 8.5, 8.9);
        Assert.Equal(50.0, HomeData.ComputeUsedPercent(50, 100), 3);
    }

    [Fact]
    public void ComputeUsedPercent_ClampsAndHandlesEdgeCases()
    {
        Assert.Equal(0.0, HomeData.ComputeUsedPercent(100, 0));
        Assert.Equal(0.0, HomeData.ComputeUsedPercent(200, 100));
        Assert.Equal(100.0, HomeData.ComputeUsedPercent(0, 100));
    }

    [Fact]
    public void GetDrives_UsedPercent_MatchesAvailableAndTotal()
    {
        DriveInfoModel[] drives = HomeData.GetDrives();
        Assert.NotEmpty(drives);
        foreach (DriveInfoModel drive in drives)
        {
            double expected = HomeData.ComputeUsedPercent(drive.AvailableBytes, drive.TotalBytes);
            Assert.Equal(expected, drive.UsedPercent, 3);
            if (drive.AvailableBytes > 0)
                Assert.True(drive.UsedPercent < 100.0, drive.Name + " 有可用空间却被算成 100%");
        }
    }
}
