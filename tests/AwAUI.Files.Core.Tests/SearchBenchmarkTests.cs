using System;
using System.IO;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>
/// 程序内搜索基准的自检：验证计时通道真实工作、报告可生成。
/// 不在测试里跑整台电脑（会建 GB 级索引且依赖具体机器盘符），
/// 用一个小临时目录验证同一套 RunWholeComputer 之外的计时 API。
/// </summary>
public class SearchBenchmarkTests
{
    [Fact]
    public void FormatReport_ContainsTimings_AndNoNaN()
    {
        var r = new SearchBenchmark.Result(
            Query: "notepad", TotalIndexMs: 100, TotalQueryMs: 5,
            TotalNodes: 1000, TotalHits: 12, TotalQueryAllocBytes: 40960,
            PerDrive: new[]
            {
                new SearchBenchmark.DriveTiming("C:\\", 1000, 800, 100, 5, 12, 40960),
            });
        string report = SearchBenchmark.FormatReport(r);
        Assert.Contains("notepad", report);
        Assert.Contains("索引阶段合计", report);
        Assert.Contains("纯查询阶段合计", report);
        Assert.Contains("查询瞬时分配合计", report);
        Assert.Contains("40.0 KB", report);
        Assert.DoesNotContain("NaN", report);
    }

    [Fact]
    public void TimeQuery_ReturnsElapsedAndHits()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-benchtime-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "alpha-target.txt"), "x");
            File.WriteAllText(Path.Combine(root, "beta.txt"), "x");
            FileIndex index = FileIndex.Rebuild(root);
            var (ms, hits) = SearchBenchmark.TimeQuery(index, "alpha", false, false, true);
            Assert.True(ms >= 0, "耗时应为非负");
            Assert.Equal(1, hits);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
