using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 文件批量操作的预写日志（write-ahead journal）。
/// 操作开始前先落盘计划（源清单 + 目标 + 策略 + 项数），逐项完成更新计数，正常结束删除；
/// 进程崩溃后重启可发现"未正常结束"的批次，让用户核对源与目标，避免"动了哪些文件"无从追溯。
///
/// 设计铁律：日志是安全网而非前置条件——任何 IO 失败都吞掉，绝不能反过来阻断或破坏真实文件操作。
/// 落盘用「写 .tmp → 原子 Move 覆盖」，确保读到的一定是完整 JSON，不会因崩溃留下半截文件。
/// </summary>
public static class OperationJournal
{
    const string JournalFolder = "journal";
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    static readonly UTF8Encoding Utf8NoBom = new(false);
    // 所有日志读写串行化：UI 线程 Begin/Complete 与后台 Task.Run 的 UpdateProgress 可能并发，
    // 读-改-写（UpdateProgress）若不互斥会互相覆盖 DoneCount，甚至两个写者抢同一个 .tmp 文件。
    static readonly object _gate = new();

    /// <summary>一次批量操作的日志条目。DoneCount/TotalCount 让崩溃后可精确知道"计划 N 项、完成 M 项"。</summary>
    public sealed record Entry(
        string Id,
        string Kind,
        string[] Sources,
        string Destination,
        string Collision,
        long StartedAtUtc,
        int DoneCount,
        int TotalCount);

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AwAUI.Files", JournalFolder);

    static string FilePath(string dir, string id) => Path.Combine(dir, id + ".json");

    /// <summary>操作开始前调用：原子落盘计划并返回日志 Id。失败时返回 Id 但不落盘（真实操作照常进行）。</summary>
    public static string Begin(string kind, IEnumerable<string> sources, string destination,
        string collision, string? directory = null)
    {
        string dir = directory ?? DefaultDirectory;
        string id = DateTimeOffset.UtcNow.Ticks.ToString("x") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        string[] sourceArray = sources.ToArray();
        var entry = new Entry(id, kind, sourceArray, destination, collision,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 0, sourceArray.Length);
        lock (_gate) WriteAtomic(dir, id, entry);
        return id;
    }

    /// <summary>逐项完成回调：仅在计数变化时原子回写，避免每帧写盘。</summary>
    public static void UpdateProgress(string id, int doneCount, string? directory = null)
    {
        if (string.IsNullOrEmpty(id)) return;
        string dir = directory ?? DefaultDirectory;
        lock (_gate)
        {
            try
            {
                string path = FilePath(dir, id);
                if (!File.Exists(path)) return;
                Entry? entry = JsonSerializer.Deserialize<Entry>(File.ReadAllText(path, Utf8NoBom), JsonOptions);
                // 后台并发写可能乱序：只接受更大的计数，避免旧进度覆盖新进度。
                if (entry is null || entry.DoneCount >= doneCount) return;
                WriteAtomic(dir, id, entry with { DoneCount = doneCount });
            }
            catch { /* 日志更新失败不影响进行中的操作 */ }
        }
    }

    /// <summary>操作正常结束后调用：删除日志。取消/异常时故意不删，留待重启核对。</summary>
    public static void Complete(string id, string? directory = null)
    {
        if (string.IsNullOrEmpty(id)) return;
        lock (_gate)
        {
            try { File.Delete(FilePath(directory ?? DefaultDirectory, id)); }
            catch { }
        }
    }

    /// <summary>重启时扫描未完成批次（按开始时间倒序）。坏 JSON 与半截 .tmp 一律跳过。</summary>
    public static Entry[] FindUnfinished(string? directory = null)
    {
        string dir = directory ?? DefaultDirectory;
        var list = new List<Entry>();
        try
        {
            if (!Directory.Exists(dir)) return Array.Empty<Entry>();
            foreach (string path in Directory.EnumerateFiles(dir, "*.json"))
            {
                try
                {
                    Entry? entry = JsonSerializer.Deserialize<Entry>(File.ReadAllText(path, Utf8NoBom), JsonOptions);
                    if (entry is not null) list.Add(entry);
                }
                catch { /* 单条坏日志不影响其它条目 */ }
            }
        }
        catch { return Array.Empty<Entry>(); }
        return list.OrderByDescending(e => e.StartedAtUtc).ToArray();
    }

    /// <summary>用户核对后手动清除某条未完成日志。</summary>
    public static void Remove(string id, string? directory = null) => Complete(id, directory);

    /// <summary>给 UI 的中文摘要：类型 + 完成进度 + 目标目录。</summary>
    public static string Describe(Entry e)
    {
        string verb = e.Kind == "move" ? "移动" : e.Kind == "copy" ? "复制" : e.Kind == "delete" ? "删除" : e.Kind;
        return verb + " " + e.DoneCount + "/" + e.TotalCount + " 项 → " + e.Destination;
    }

    static void WriteAtomic(string dir, string id, Entry entry)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string final = FilePath(dir, id);
            string tmp = final + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(entry, JsonOptions), Utf8NoBom);
            File.Move(tmp, final, overwrite: true);
        }
        catch { /* 落盘失败绝不影响真实文件操作 */ }
    }
}
