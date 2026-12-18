using System;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class VirtualFolderTests
{
    [Fact]
    public void IsVirtual_AnyNonEmptyValue_BlocksPasteDefensively()
    {
        // 防御语义：_virtualFolder 只应取 ""/回收站/暂存站，任何非空值都视为虚拟视图以阻止粘贴/新建。
        // 即使将来新增虚拟视图而忘记扩展此判断，也不会把文件误写进 _path 里的上一次真实目录。
        Assert.True(VirtualFolderService.IsVirtual("回收站"));
        Assert.True(VirtualFolderService.IsVirtual("暂存站"));
        Assert.True(VirtualFolderService.IsVirtual(@"C:\real\dir"));
        Assert.False(VirtualFolderService.IsVirtual(""));
        Assert.False(VirtualFolderService.IsVirtual(null));
        Assert.False(VirtualFolderService.IsVirtual("   "));
    }

    [Fact]
    public void RecycleAndStaging_ReturnNonNullEntries()
    {
        // 回收站枚举失败时返回空数组（不再塞假数据冒充可操作项）；暂存站始终有契约数据。
        Assert.NotNull(VirtualFolderService.GetRecycleBin());
        Assert.NotEmpty(VirtualFolderService.GetStaging());
        Assert.All(VirtualFolderService.GetRecycleBin(), e => Assert.NotNull(e.FullPath));
    }

    [Fact]
    public void DedupeLatest_同路径只保留删除时间最新一条()
    {
        var older = new FileEntry("doc.txt", @"C:\Users\me\doc.txt", false, false, 10,
            DateTimeOffset.UnixEpoch, ".txt", "文本", "10 B", "旧", recycleDate: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var newer = new FileEntry("doc.txt", @"c:\users\me\doc.txt", false, false, 20,
            DateTimeOffset.UnixEpoch, ".txt", "文本", "20 B", "新", recycleDate: new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
        var other = new FileEntry("pic.png", @"C:\Users\me\pic.png", false, false, 30,
            DateTimeOffset.UnixEpoch, ".png", "图片", "30 B", "图");

        FileEntry[] result = VirtualFolderService.DedupeLatest(new[] { older, other, newer });

        Assert.Single(result, e => string.Equals(e.Name, "doc.txt", StringComparison.Ordinal));
        Assert.Contains(result, e => e.Length == 20 && e.RecycleDate?.Month == 2);
        Assert.Equal(2, result.Length);
    }

    [Fact]
    public void DedupeLatest_无删除日期时退化按最后写入时间()
    {
        var a = new FileEntry("x", @"C:\x", false, false, 1, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "", "", "", "");
        var b = new FileEntry("x", @"C:\X", false, false, 2, new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), "", "", "", "");

        FileEntry[] result = VirtualFolderService.DedupeLatest(new[] { a, b });

        Assert.Single(result);
        Assert.Equal(2, result[0].Length);
    }

    [Fact]
    public void FileEntry_RecycleDate_派生方法保留字段()
    {
        var date = new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
        var entry = new FileEntry("a.txt", @"C:\a.txt", false, false, 1, date, ".txt", "文本", "1 B", "x", recycleDate: date);

        Assert.Equal(date, entry.WithTreeState(1, true, false).RecycleDate);
        Assert.Equal(date, entry.WithDisplayText("1 B", "y").RecycleDate);
        Assert.Null(new FileEntry("b", @"C:\b", false, false, 1, date, "", "", "", "").RecycleDate);
    }
}
