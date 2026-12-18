using System;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class SearchFiltersTests
{
    static FileEntry File(string name, string ext, long length, DateTimeOffset modified) =>
        new(name, name, false, false, length, modified, ext, ext + " 文件", length + " B", "");

    static FileEntry Dir(string name, DateTimeOffset modified) =>
        new(name, name, true, false, 0, modified, "", "文件夹", "—", "");

    static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AnyConditions_ReturnsOriginalArray()
    {
        var entries = new[] { File("a.png", ".png", 10, Now), Dir("d", Now) };
        FileEntry[] result = SearchFilters.Apply(entries, "any", "any", "any", Now);
        Assert.Same(entries, result);
    }

    [Fact]
    public void TypeFilter_GroupsByExtension()
    {
        var entries = new[]
        {
            File("pic.png", ".png", 10, Now),
            File("song.mp3", ".mp3", 10, Now),
            File("code.cs", ".cs", 10, Now),
            File("doc.PDF", ".PDF", 10, Now),
            Dir("folder", Now),
        };
        Assert.Equal("pic.png", Assert.Single(SearchFilters.Apply(entries, "image", "any", "any", Now)).Name);
        Assert.Equal("song.mp3", Assert.Single(SearchFilters.Apply(entries, "audio", "any", "any", Now)).Name);
        Assert.Equal("code.cs", Assert.Single(SearchFilters.Apply(entries, "code", "any", "any", Now)).Name);
        Assert.Equal("doc.PDF", Assert.Single(SearchFilters.Apply(entries, "document", "any", "any", Now)).Name);
        Assert.Equal("folder", Assert.Single(SearchFilters.Apply(entries, "folder", "any", "any", Now)).Name);
    }

    [Fact]
    public void SizeFilter_UsesBytes_AndExcludesFolders()
    {
        long mb = 1024L * 1024L;
        var entries = new[]
        {
            File("tiny.txt", ".txt", 0, Now),
            File("mid.bin", ".bin", 2 * mb, Now),
            File("big.bin", ".bin", 200 * mb, Now),
            Dir("folder", Now),
        };
        Assert.Equal("tiny.txt", Assert.Single(SearchFilters.Apply(entries, "any", "empty", "any", Now)).Name);
        Assert.Equal(2, SearchFilters.Apply(entries, "any", "gt1mb", "any", Now).Length);
        Assert.Equal("big.bin", Assert.Single(SearchFilters.Apply(entries, "any", "gt100mb", "any", Now)).Name);
        Assert.Empty(SearchFilters.Apply(entries, "any", "gt1gb", "any", Now));
    }

    [Fact]
    public void DateFilter_UsesLastWriteTime()
    {
        var entries = new[]
        {
            File("today.txt", ".txt", 1, Now),
            File("recent.txt", ".txt", 1, Now.AddDays(-3)),
            File("old.txt", ".txt", 1, Now.AddDays(-30)),
            File("ancient.txt", ".txt", 1, Now.AddYears(-2)),
        };
        Assert.Equal(2, SearchFilters.Apply(entries, "any", "any", "week", Now).Length);
        Assert.Equal(3, SearchFilters.Apply(entries, "any", "any", "month", Now).Length);
        Assert.Single(SearchFilters.Apply(entries, "any", "any", "today", Now));
        Assert.Equal(3, SearchFilters.Apply(entries, "any", "any", "year", Now).Length);
    }

    [Fact]
    public void DateFilter_FutureTimestampsAreExcluded()
    {
        var entries = new[]
        {
            File("now.txt", ".txt", 1, Now),
            File("future.txt", ".txt", 1, Now.AddDays(5)),
        };
        // 未来时间戳不应算作"今天/本周/本月/本年"。
        Assert.Single(SearchFilters.Apply(entries, "any", "any", "today", Now));
        Assert.Single(SearchFilters.Apply(entries, "any", "any", "week", Now));
        Assert.Single(SearchFilters.Apply(entries, "any", "any", "month", Now));
        Assert.Single(SearchFilters.Apply(entries, "any", "any", "year", Now));
    }

    [Fact]
    public void CombinedFilters_AreAnded()
    {
        long mb = 1024L * 1024L;
        var entries = new[]
        {
            File("a.png", ".png", 2 * mb, Now),
            File("b.png", ".png", 10, Now),
            File("c.mp3", ".mp3", 2 * mb, Now),
        };
        FileEntry[] result = SearchFilters.Apply(entries, "image", "gt1mb", "any", Now);
        Assert.Single(result);
        Assert.Equal("a.png", result[0].Name);
    }
}
