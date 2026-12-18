using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 回收站/暂存站的虚拟条目。
/// 回收站枚举失败时不能塞假数据让用户误以为能操作，
/// 同一原始路径可能被 Shell 返回多条记录（原始路径 + $Recycle.Bin 路径），必须按 key 去重并取删除时间最新的一条。
/// </summary>
public static class VirtualFolderService
{
    /// <summary>
    /// 虚拟文件夹（回收站/暂存站）没有对应的真实目录，粘贴/新建会用 _path 里上一次浏览的真实路径，
    /// 用户在回收站视图按 Ctrl+V 会把文件粘进上一个目录而不自知。文件操作入口必须先调此守卫。
    /// </summary>
    public static bool IsVirtual(string? virtualFolder) => !string.IsNullOrWhiteSpace(virtualFolder);

    /// <summary>最近一次回收站读取失败原因（null = 成功或空回收站）；UI 据此提示，避免"打不开却显示空白"。</summary>
    public static string? LastRecycleBinError { get; private set; }

    public static FileEntry[] GetRecycleBin()
    {
        LastRecycleBinError = null;
        FileEntry[]? real = null;
        if (OperatingSystem.IsWindows())
        {
            // Shell.Application COM 要求 STA 公寓：Refresh 在 Task.Run（MTA 线程池）里调本方法，
            // 直接创建 Shell 对象会抛 CO_E_NOTINITIALIZED / 0x80010106 被吞成空列表 = "回收站打不开"。
            // 用专用 STA 线程执行并等待结果，超时 10s 兜底，避免 COM 卡死拖住后台 worker。
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try { real = TryReadWindowsRecycleBin(); }
                catch (Exception ex)
                {
                    // InvokeMember 抛的是 TargetInvocationException，真因在 InnerException；解包才有诊断价值。
                    while (ex is System.Reflection.TargetInvocationException && ex.InnerException is not null)
                        ex = ex.InnerException;
                    failure = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            if (!thread.Join(TimeSpan.FromSeconds(10)))
                LastRecycleBinError = "读取回收站超时（Shell 无响应）";
            else if (failure is not null)
                LastRecycleBinError = "读取回收站失败：" + failure.Message;
        }
        if (real is not null) return real;
        if (LastRecycleBinError is null && !OperatingSystem.IsWindows())
            LastRecycleBinError = "当前平台不支持回收站";
        return Array.Empty<FileEntry>();
    }

    /// <summary>
    /// 去重并保留删除时间最新的一条（规范化路径为 key，Windows 大小写不敏感）。
    /// 纯函数，可单测；普通扫描结果（无 RecycleDate）退化为按 LastWriteTime 比较。
    /// </summary>
    public static FileEntry[] DedupeLatest(IEnumerable<FileEntry> entries)
    {
        var best = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (FileEntry entry in entries)
        {
            string key = PathSafety.NormalizeKey(entry.FullPath);
            if (key.Length == 0) key = entry.FullPath;
            if (best.TryGetValue(key, out FileEntry? previous))
            {
                if (SortDate(entry) > SortDate(previous)) best[key] = entry;
            }
            else
            {
                order.Add(key);
                best[key] = entry;
            }
        }
        var result = new FileEntry[order.Count];
        for (int i = 0; i < order.Count; i++) result[i] = best[order[i]];
        return result;
    }

    static DateTimeOffset SortDate(FileEntry entry) => entry.RecycleDate ?? entry.LastWriteTime;

    /// <summary>Windows 回收站枚举（Shell.Application COM，命名空间 10）。失败返回 null。</summary>
    static FileEntry[]? TryReadWindowsRecycleBin()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            Type? shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return null;
            object shell = Activator.CreateInstance(shellType)!;
            object? folder = TryMember(shell, "NameSpace", new object[] { 10 });
            if (folder is null) return null;
            // Shell FolderItem 的 Items 在不同 Windows 版本上可能是属性也可能是方法，两种都试。
            object? items = TryMember(folder, "Items", null);
            if (items is null) return null;
            object? countObj = TryMember(items, "Count", null);
            if (countObj is null) return null;
            int count = Convert.ToInt32(countObj);

            int dateColumn = FindDeletedDateColumn(folder);
            var result = new List<FileEntry>();
            for (int i = 0; i < count; i++)
            {
                object? item = TryMember(items, "Item", new object[] { i });
                if (item is null) continue;
                string name = Convert.ToString(TryMember(item, "Name", null)) ?? "";
                string path = Convert.ToString(TryMember(item, "Path", null)) ?? "";
                object? sizeObj = TryMember(item, "Size", null);
                long size = sizeObj is null ? 0 : Convert.ToInt64(sizeObj);
                object? isFolderObj = TryMember(item, "IsFolder", null);
                bool isFolder = isFolderObj is not null && Convert.ToBoolean(isFolderObj);
                if (name.Length == 0 && path.Length == 0) continue;
                DateTimeOffset? deleted = ReadDeletedDate(folder, item, dateColumn);
                result.Add(new FileEntry(name, path, isFolder, false, size, DateTimeOffset.UnixEpoch,
                    isFolder ? "" : PathExtension(name), "回收站",
                    size == 0 && !isFolder ? "—" : FileSizeFormatter.Format(size),
                    deleted?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "—",
                    recycleDate: deleted));
            }
            return DedupeLatest(result);
        }
        catch
        {
            // 不再静默吞成 null：让异常冒泡到 GetRecycleBin 的 STA 包装，记录 LastRecycleBinError，
            // 否则"打不开"永远表现为无提示的空列表，无从排障（用户实测反馈）。
            throw;
        }
    }

    const System.Reflection.BindingFlags Get = System.Reflection.BindingFlags.GetProperty;
    const System.Reflection.BindingFlags Invoke = System.Reflection.BindingFlags.InvokeMethod;

    /// <summary>
    /// Shell COM 成员读取：属性/方法语义在不同 Windows 版本不一致（Items/NameSpace 等），
    /// 且某项读不到不应让整个回收站打不开。先按属性读，失败再按无参方法调，都失败返回 null 由调用方降级。
    /// </summary>
    static object? TryMember(object target, string name, object[]? args)
    {
        try
        {
            if (args is null || args.Length == 0)
            {
                try { return target.GetType().InvokeMember(name, Get, null, target, null); }
                catch { /* 属性失败，按方法再试 */ }
            }
            return target.GetType().InvokeMember(name, Invoke, null, target, args ?? Array.Empty<object>());
        }
        catch { return null; }
    }

    /// <summary>扫描 Shell 列头找到"删除日期"列；不同语言/版本列索引不同，不硬编码索引。</summary>
    static int FindDeletedDateColumn(object folder)
    {
        try
        {
            for (int i = 0; i < 320; i++)
            {
                object? header = TryMember(folder, "GetDetailsOf", new object?[] { null, i });
                string text = Convert.ToString(header) ?? "";
                if (text.IndexOf("deleted", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    text.IndexOf("删除", StringComparison.Ordinal) >= 0)
                    return i;
            }
        }
        catch { }
        return -1;
    }

    static DateTimeOffset? ReadDeletedDate(object folder, object item, int column)
    {
        if (column < 0) return null;
        try
        {
            object? value = TryMember(folder, "GetDetailsOf", new object[] { item, column });
            string text = Convert.ToString(value) ?? "";
            if (string.IsNullOrWhiteSpace(text)) return null;
            return DateTimeOffset.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out DateTimeOffset parsed)
                ? parsed
                : null;
        }
        catch { return null; }
    }

    public static FileEntry[] GetStaging() =>
    [
        Create("待整理-项目资料", "暂存站\\待整理-项目资料", 0, "2026-12-16 08:10"),
        Create("待审阅-合同.pdf", "暂存站\\待审阅-合同.pdf", 1_200_000, "2026-12-15 18:40"),
    ];

    private static FileEntry Create(string name, string path, long size, string deleted) =>
        new(name, path, false, false, size, DateTimeOffset.UnixEpoch, PathExtension(name),
            "文件", size == 0 ? "—" : FileSizeFormatter.Format(size), deleted);

    private static string PathExtension(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot < 0 ? string.Empty : name.Substring(dot);
    }
}
