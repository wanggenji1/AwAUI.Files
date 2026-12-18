using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 程序内搜索基准：在进程内部用 Stopwatch 计时，走与 UI 完全相同的 FileIndex 路径，
/// 不做任何“演出”。结果写成结构化文本，供命令行/测试调用读取。
///
/// 两个口径分开记：
///   - 索引阶段：FileIndex.TryGet（首次建索引或加载磁盘缓存）——一次性成本。
///   - 查询阶段：index.Query（纯内存）——逐字搜索的真实耗时。
/// </summary>
public static class SearchBenchmark
{
    public sealed record DriveTiming(string Drive, int Nodes, int DistinctNames,
        long IndexMs, long QueryMs, int Hits, long QueryAllocBytes,
        double MaskMs = 0, double ScoreMs = 0, double ScanMs = 0, double BuildMs = 0);

    public sealed record Result(string Query, long TotalIndexMs, long TotalQueryMs,
        int TotalNodes, int TotalHits, long TotalQueryAllocBytes, DriveTiming[] PerDrive);

    /// <summary>
    /// 整台电脑搜索基准。randomWord=true 时从索引名字池随机挑一个词（保证真实存在命中）；
    /// 否则用 query。cachePath 非空时把人类可读报告写入该文件。
    /// </summary>
    public static Result RunWholeComputer(string? query = null, bool randomWord = true,
        string? cachePath = null, int seed = 20261217, int limit = 5000)
    {
        string[] drives = DriveInfo.GetDrives()
            .Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
            .Select(d => d.Name)
            .ToArray();

        var indexes = new List<(string Drive, FileIndex Index, long IndexMs)>();
        long totalIndexMs = 0;

        // 阶段一：建/加载索引（一次性成本）
        foreach (string drive in drives)
        {
            var sw = Stopwatch.StartNew();
            FileIndex? index;
            try { index = FileIndex.TryGet(drive); }
            catch (Exception) { index = null; }
            sw.Stop();
            if (index is null) continue;
            long ms = sw.ElapsedMilliseconds;
            totalIndexMs += ms;
            indexes.Add((drive, index, ms));
        }

        // 随机挑一个真实存在的名字作为搜索词（去掉扩展名，提升匹配面）
        string word = query ?? "";
        if (randomWord && indexes.Count > 0)
        {
            var rng = new Random(seed);
            FileIndex any = indexes[rng.Next(indexes.Count)].Index;
            for (int attempt = 0; attempt < 64; attempt++)
            {
                string candidate = Path.GetFileNameWithoutExtension(any.NameAt(rng.Next(any.DistinctNames)));
                if (candidate.Length >= 4) { word = candidate; break; }
            }
        }
        if (word.Length == 0) word = "txt";

        // 阶段二：逐盘纯内存查询（程序内掐表 + 记录瞬时分配 + 分阶段诊断）
        var timings = new List<DriveTiming>();
        FileIndex.BenchmarkProbe = true;
        try
        {
            foreach ((string drive, FileIndex index, long indexMs) in indexes)
            {
                long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
                var sw = Stopwatch.StartNew();
                FileEntry[] hits;
                try { hits = index.Query(word, limit, false, false, recursive: true); }
                catch (Exception) { hits = Array.Empty<FileEntry>(); }
                sw.Stop();
                long alloc = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
                timings.Add(new DriveTiming(drive, index.Count, index.DistinctNames,
                    indexMs, sw.ElapsedMilliseconds, hits.Length, alloc,
                    index.ProbeMaskMs, index.ProbeScoreMs, index.ProbeScanMs, index.ProbeBuildMs));
            }
        }
        finally { FileIndex.BenchmarkProbe = false; }

        var result = new Result(
            word, totalIndexMs, timings.Sum(t => t.QueryMs),
            indexes.Sum(x => x.Index.Count), timings.Sum(t => t.Hits),
            timings.Sum(t => t.QueryAllocBytes), timings.ToArray());
        if (!string.IsNullOrWhiteSpace(cachePath)) WriteReport(result, cachePath);
        return result;
    }

    /// <summary>搜索词固定时逐盘计时（供 UI 复用：把本次查询耗时显示到状态栏）。</summary>
    public static (long QueryMs, int Hits) TimeQuery(FileIndex index, string query,
        bool showHidden, bool showProtected, bool recursive, int limit = 5000)
    {
        var sw = Stopwatch.StartNew();
        FileEntry[] hits = index.Query(query, limit, showHidden, showProtected, recursive);
        sw.Stop();
        return (sw.ElapsedMilliseconds, hits.Length);
    }

    public static string FormatReport(Result r)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 整台电脑搜索基准（程序内 Stopwatch 计时）===");
        sb.AppendLine("搜索词：" + r.Query);
        sb.AppendLine($"索引阶段合计（一次性）：{r.TotalIndexMs} ms");
        sb.AppendLine($"纯查询阶段合计：{r.TotalQueryMs} ms");
        sb.AppendLine($"索引总节点：{r.TotalNodes:N0}；查询总命中：{r.TotalHits:N0}");
        sb.AppendLine($"查询瞬时分配合计：{r.TotalQueryAllocBytes / 1024.0:N1} KB");
        sb.AppendLine("--- 逐盘 ---");
        foreach (DriveTiming t in r.PerDrive)
        {
            sb.AppendLine($"{t.Drive}  节点 {t.Nodes:N0} / 去重名 {t.DistinctNames:N0}  " +
                          $"索引 {t.IndexMs} ms  查询 {t.QueryMs} ms  命中 {t.Hits:N0}  " +
                          $"分配 {t.QueryAllocBytes / 1024.0:N1} KB");
            sb.AppendLine($"      阶段：掩码 {t.MaskMs:F1} + 打分 {t.ScoreMs:F1} + 节点扫描 {t.ScanMs:F1} + 路径重建 {t.BuildMs:F1} ms");
        }
        return sb.ToString();
    }

    static void WriteReport(Result r, string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, FormatReport(r));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
