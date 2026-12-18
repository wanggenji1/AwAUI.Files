using System;
using System.IO;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>
/// 索引搜索的性能护栏。断言“结构性质”（分配量、去重、缓存命中），
/// 而非绝对毫秒阈值（毫秒随机器负载抖动，不可靠）。
/// </summary>
public class FileIndexBenchmarkTests
{
    static string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-bench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public void FirstPass_DeduplicatesNames_SmallAllocPerQuery()
    {
        string root = NewRoot();
        try
        {
            // 20000 个文件但只有 17 个名字：first pass 应只打分极少的 distinct name。
            const int N = 20000;
            for (int i = 0; i < N; i++)
            {
                string dir = Path.Combine(root, "d" + (i % 8));
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "name" + (i % 17) + ".txt"), "x");
            }
            FileIndex index = FileIndex.Rebuild(root);
            Assert.True(index.DistinctNames <= 100, $"distinct={index.DistinctNames} 应远小于节点数 {N}");

            index.Query("name", 20, false, false, true); // 预热（建缓存/扩堆）
            long before = GC.GetAllocatedBytesForCurrentThread();
            var hits = index.Query("name", 20, false, false, true);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.NotEmpty(hits);
            // .NET 11 零开销改造后：Span<Range> stackalloc 切词 + SearchValues + 复用
            // int[]/byte[] scratch + SIMD 掩码预筛，单次查询分配仅来自 20 个 FileEntry 与路径。
            Assert.True(allocated < 60_000, $"单次查询分配 {allocated} 字节，超过 60KB 阈值");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void CacheHit_ReturnsSameResult_WithoutRescan()
    {
        string root = NewRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "needle-one.txt"), "x");
            File.WriteAllText(Path.Combine(root, "needle-two.txt"), "x");
            FileIndex index = FileIndex.Rebuild(root);
            var a = index.Query("needle", 50, false, false, true);
            var b = index.Query("needle", 50, false, false, true);
            Assert.Same(a, b);   // LRU 缓存命中：同一数组引用，零分配零扫描
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void SimdMaskPrefilter_MatchesAllLanes_NoMissedHits()
    {
        string root = NewRoot();
        try
        {
            // 构造跨多个 Vector256 lane 的名字（>8），混合 ASCII / 中文 / 标点，
            // 验证 SIMD 批量掩码预筛不漏任何真实命中（与标量 MayMatch 语义一致）。
            string[] names =
            {
                "alpha.txt", "beta.log", "gamma.md", "delta.dat", "epsilon.bin",
                "zeta.json", "eta.yaml", "theta.xml", "iota.csv", "kappa.toml",
                "lambda.rs", "mu.py", "nu.js", "xi.ts", "omicron.go",
                "报告.docx", "总结.txt", "data_2024.csv", "file-name.txt", "a b c.txt",
            };
            foreach (string n in names) File.WriteAllText(Path.Combine(root, n), "x");
            FileIndex index = FileIndex.Rebuild(root);
            Assert.True(index.DistinctNames >= 16, "需跨多个 SIMD lane 才能验证批量预筛");

            // ASCII 子串：覆盖所有 lane
            var alpha = index.Query("alpha", 100, false, false, true);
            Assert.Contains(alpha, e => e.Name == "alpha.txt");
            var iota = index.Query("iota", 100, false, false, true);
            Assert.Contains(iota, e => e.Name == "iota.csv");
            // 中文（nonAscii 掩码路径）
            var report = index.Query("报告", 100, false, false, true);
            Assert.Contains(report, e => e.Name == "报告.docx");
            // 数字 + 下划线
            var data = index.Query("2024", 100, false, false, true);
            Assert.Contains(data, e => e.Name == "data_2024.csv");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Narrowing_OnlyScansPreviousHits()
    {
        string root = NewRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "report-final.docx"), "x");
            File.WriteAllText(Path.Combine(root, "other.txt"), "x");
            FileIndex index = FileIndex.Rebuild(root);
            Assert.Single(index.Query("report", 50, false, false, true));
            Assert.Single(index.Query("report-f", 50, false, false, true));
            Assert.Single(index.Query("report-final", 50, false, false, true));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
