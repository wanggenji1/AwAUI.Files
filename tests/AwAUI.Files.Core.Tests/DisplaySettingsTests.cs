using System;
using System.IO;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class DisplaySettingsTests
{
    static FileEntry Entry(long bytes, DateTimeOffset? when = null, string name = "a.bin") =>
        new(name, name, false, false, bytes, when ?? DateTimeOffset.UtcNow, ".bin", "BIN 文件", "", "");

    [Fact]
    public void BinaryUnits_UseIecSuffixes()
    {
        Assert.Equal("1 KiB", FileSizeFormatter.Format(1024, binary: true));
        Assert.Equal("1.5 MiB", FileSizeFormatter.Format(1024L * 1024 + 512 * 1024, binary: true));
    }

    [Fact]
    public void DecimalUnits_UseSiSuffixes()
    {
        Assert.Equal("1 KB", FileSizeFormatter.Format(1000, binary: false));
        Assert.Equal("1 MB", FileSizeFormatter.Format(1000L * 1000, binary: false));
    }

    [Fact]
    public void LegacyFormat_RemainsBackwardCompatible()
    {
        Assert.Equal(FileSizeFormatter.Format(2048), FileSizeFormatter.Format(2048, binary: true).Replace("KiB", "KB"));
    }

    [Fact]
    public void DateFormat_ShortLongRelative()
    {
        DateTimeOffset now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset fiveMinAgo = now.AddMinutes(-5);
        Assert.Equal("刚刚", DisplayFormatService.FormatDate(now.AddSeconds(-5), DisplayFormatService.RelativeDate, now));
        Assert.Equal("5 分钟前", DisplayFormatService.FormatDate(fiveMinAgo, DisplayFormatService.RelativeDate, now));
        Assert.Equal("昨天", DisplayFormatService.FormatDate(now.AddDays(-1), DisplayFormatService.RelativeDate, now));
        Assert.Contains("年", DisplayFormatService.FormatDate(fiveMinAgo, DisplayFormatService.LongDate, now));
        Assert.Contains("-12-16", DisplayFormatService.FormatDate(fiveMinAgo, DisplayFormatService.ShortDate, now));
    }

    [Fact]
    public void Apply_ReprojectsEveryEntry_WithoutMutatingSource()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        FileEntry[] source = [Entry(2048, now), Entry(4096, now)];
        FileEntry[] result = DisplayFormatService.Apply(source, true, DisplayFormatService.ShortDate, now);
        Assert.Equal("2 KiB", result[0].SizeText);
        Assert.NotSame(source[0], result[0]);
        // 原条目文本未被改写（预格式化字段不可变）
        Assert.Equal("", source[0].SizeText);
    }

    [Fact]
    public void DateFormat_DefaultSentinelAndFutureTime()
    {
        // default(DateTimeOffset) 是"无有效日期"哨兵（与 DirectoryScanner.IsEmpty 一致）。
        Assert.Equal("—", DisplayFormatService.FormatDate(default, DisplayFormatService.ShortDate, DateTimeOffset.UtcNow));
        // 未来时间统一显示"刚刚"（时钟回拨/跨时区时的既定策略，不出现负分钟）。
        DateTimeOffset now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal("刚刚", DisplayFormatService.FormatDate(now.AddDays(3), DisplayFormatService.RelativeDate, now));
        Assert.Equal("刚刚", DisplayFormatService.FormatDate(now.AddYears(1), DisplayFormatService.RelativeDate, now));
    }

    [Fact]
    public void DateFormat_ExtremePast_DoesNotOverflow()
    {
        DateTimeOffset now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset ancient = new(2, 1, 1, 0, 0, 0, TimeSpan.Zero); // 约 2000 年前，仍在 DateTime 范围内
        string text = DisplayFormatService.FormatDate(ancient, DisplayFormatService.RelativeDate, now);
        // 约 2000 年 → TotalDays/365 年数 int 不溢出，显示合理的"N 年前"。
        Assert.Contains("年前", text);
    }

    [Fact]
    public void AttributesEditor_RoundTripsReadOnlyAndHidden()
    {
        string root = Path.Combine(Path.GetTempPath(), "awattr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "x.txt");
        try
        {
            File.WriteAllText(file, "x");
            Assert.True(FileAttributesEditor.Set(file, readOnly: true, hidden: true));
            FileAttributesEditor.Flags? flags = FileAttributesEditor.Read(file);
            Assert.NotNull(flags);
            Assert.True(flags!.ReadOnly);
            Assert.True(flags.Hidden);
            Assert.True(FileAttributesEditor.Set(file, readOnly: false, hidden: false));
            flags = FileAttributesEditor.Read(file);
            Assert.False(flags!.ReadOnly);
            Assert.False(flags.Hidden);
            Assert.Null(FileAttributesEditor.Read(Path.Combine(root, "missing.txt")));
        }
        finally
        {
            if (File.Exists(file)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }
            Directory.Delete(root, recursive: true);
        }
    }
}
