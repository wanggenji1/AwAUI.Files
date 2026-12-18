using System;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>右键「分组依据」纯逻辑：分组键、标题行插入、幂等与边界。</summary>
public class FileGroupingTests
{
    static FileEntry File(string name, long length, DateTimeOffset time, string ext = ".txt") =>
        new(name, @"C:\dir\" + name, false, false, length, time, ext,
            ext.TrimStart('.').ToUpperInvariant() + " 文件", length + " B", time.ToString("yyyy-MM-dd"));

    static FileEntry Dir(string name) =>
        new(name, @"C:\dir\" + name, true, false, 0, default, "", "文件夹", "—", "—");

    [Fact]
    public void KeyOf_DirectoryAlwaysFolderGroup()
    {
        Assert.Equal("文件夹", FileGrouping.KeyOf(Dir("sub"), FileGrouping.Type));
        Assert.Equal("文件夹", FileGrouping.KeyOf(Dir("sub"), FileGrouping.Size));
        Assert.Equal("文件夹", FileGrouping.KeyOf(Dir("sub"), FileGrouping.ModifiedDate));
    }

    [Fact]
    public void KeyOf_TypeByExtension()
    {
        Assert.Equal("TXT 文件", FileGrouping.KeyOf(File("a.txt", 1, DateTimeOffset.Now), FileGrouping.Type));
        Assert.Equal("PNG 文件", FileGrouping.KeyOf(File("b.png", 1, DateTimeOffset.Now, ".png"), FileGrouping.Type));
    }

    [Fact]
    public void KeyOf_SizeBuckets()
    {
        Assert.Equal("小于 1 KB", FileGrouping.KeyOf(File("a", 100, DateTimeOffset.Now), FileGrouping.Size));
        Assert.Equal("1 KB - 1 MB", FileGrouping.KeyOf(File("b", 2048, DateTimeOffset.Now), FileGrouping.Size));
        Assert.Equal("1 MB - 1 GB", FileGrouping.KeyOf(File("c", 2L * 1024 * 1024, DateTimeOffset.Now), FileGrouping.Size));
        Assert.Equal("大于 1 GB", FileGrouping.KeyOf(File("d", 2L * 1024 * 1024 * 1024, DateTimeOffset.Now), FileGrouping.Size));
    }

    [Fact]
    public void DateGroup_TodayYesterdayAndOlder()
    {
        Assert.Equal("今天", FileGrouping.DateGroup(DateTimeOffset.Now));
        Assert.Equal("昨天", FileGrouping.DateGroup(DateTimeOffset.Now.AddDays(-1)));
        Assert.Equal("最近 7 天", FileGrouping.DateGroup(DateTimeOffset.Now.AddDays(-3)));
    }

    [Fact]
    public void WithHeaders_NoneMode_ReturnsSameArray()
    {
        var entries = new[] { File("a.txt", 1, DateTimeOffset.Now), File("b.png", 2, DateTimeOffset.Now, ".png") };
        Assert.Same(entries, FileGrouping.WithHeaders(entries, FileGrouping.None));
    }

    [Fact]
    public void WithHeaders_InsertsHeaderBeforeEachGroup_WithCount()
    {
        var entries = new[]
        {
            Dir("sub"),
            File("a.txt", 1, DateTimeOffset.Now),
            File("b.txt", 2, DateTimeOffset.Now),
            File("c.png", 3, DateTimeOffset.Now, ".png"),
        };
        var result = FileGrouping.WithHeaders(entries, FileGrouping.Type);
        Assert.Equal(7, result.Length); // 4 原始 + 3 标题（文件夹/TXT/PNG）
        Assert.True(FileGrouping.IsHeader(result[0]));
        Assert.Equal("文件夹（1 项）", result[0].Name);
        Assert.Equal("sub", result[1].Name);
        Assert.True(FileGrouping.IsHeader(result[2]));
        Assert.Equal("TXT 文件（2 项）", result[2].Name);
        Assert.True(FileGrouping.IsHeader(result[5]));
        Assert.Equal("PNG 文件（1 项）", result[5].Name);
    }

    [Fact]
    public void WithHeaders_IsIdempotent()
    {
        var entries = new[] { File("a.txt", 1, DateTimeOffset.Now), File("b.png", 2, DateTimeOffset.Now, ".png") };
        var once = FileGrouping.WithHeaders(entries, FileGrouping.Type);
        var twice = FileGrouping.WithHeaders(once, FileGrouping.Type);
        Assert.Equal(once.Length, twice.Length);
    }

    [Fact]
    public void IsHeader_DetectsPrefixOnly()
    {
        Assert.True(FileGrouping.IsHeader(FileGrouping.WithHeaders(new[] { File("a", 1, DateTimeOffset.Now) }, FileGrouping.Type)[0]));
        Assert.False(FileGrouping.IsHeader(File("a", 1, DateTimeOffset.Now)));
    }

    [Fact]
    public void KeyOf_NewModes_ExtensionNameAndCreatedDate()
    {
        var now = DateTimeOffset.Now;
        var txt = new FileEntry("alpha.txt", @"C:\dir\alpha.txt", false, false, 1, now, ".txt", "TXT 文件", "1 B", "today");
        var png = new FileEntry("beta.png", @"C:\dir\beta.png", false, false, 1, now, ".png", "PNG 文件", "1 B", "today",
            creationTime: now.AddDays(-3));
        Assert.Equal("TXT", FileGrouping.KeyOf(txt, FileGrouping.Extension));
        Assert.Equal("PNG", FileGrouping.KeyOf(png, FileGrouping.Extension));
        Assert.Equal("A", FileGrouping.KeyOf(txt, FileGrouping.Name));
        Assert.Equal("B", FileGrouping.KeyOf(png, FileGrouping.Name));
        Assert.Equal("今天", FileGrouping.KeyOf(txt, FileGrouping.CreatedDate)); // 未设创建时间→回退修改时间
        Assert.Equal("最近 7 天", FileGrouping.KeyOf(png, FileGrouping.CreatedDate));
        Assert.Contains(FileGrouping.CreatedDate, FileGrouping.Modes);
        Assert.Contains(FileGrouping.Extension, FileGrouping.Modes);
    }
}
