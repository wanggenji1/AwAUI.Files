using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 启动时后台预建索引：让首次搜索也不必等建索引。
///
/// 采用启动后台加载缓存 / 重建的策略，使搜索时索引已就绪；
/// 纯懒加载（首次搜索才 Build）会让第一次搜索必然卡顿。
/// 本服务在应用挂载后延迟几秒、低优先级、**串行**为常用根（用户主目录 + 固定盘）预热：
/// 有磁盘缓存→直接跳过（EnsureIndex 委托内部用 FileIndex.HasCache 判断，零内存开销）；
/// 无缓存→后台构建并落盘。下次用户搜索时 TryGet 才 Load，查询纯内存毫秒级。
/// 关键：预热绝不能 Load/重建已有缓存——那会为每盘读入数十万字符串并沉到 Gen2/LOH 不回收
/// （真机实测托管堆 34MB→184MB、工作集 158MB→308MB），而搜索时本就要 Load 一次（并按签名
/// 判断是否需要重建），纯属浪费。缓存陈旧与否由 TryGet 在用户主动搜索时按需处理。
///
/// 串行 + 启动延迟是为了不在用户刚打开窗口时抢满 CPU/磁盘；取消随时生效（Dispose/Stop）。
/// 平台 IO 通过 EnsureIndex 委托注入，Core 不直接依赖 UI，可单测。
/// </summary>
public sealed class IndexWarmupService : IDisposable
{
    readonly Action<string, CancellationToken> _ensureIndex;
    readonly Func<bool> _enabled;
    CancellationTokenSource? _cts;
    Task? _task;
    int _done, _total;
    string _current = "";

    public IndexWarmupService(Action<string, CancellationToken> ensureIndex, Func<bool> enabled)
    {
        _ensureIndex = ensureIndex;
        _enabled = enabled;
    }

    public bool IsRunning => _task is not null && !_task.IsCompleted;
    public int Done => _done;
    public int Total => _total;
    public string Current => _current;
    public string? LastError { get; private set; }
    /// <summary>全部预热结束（成功/部分失败）后触发一次，供 UI 给一句反馈。</summary>
    public event Action? Completed;

    /// <summary>预热的根：用户主目录 + 所有就绪固定盘（去重、只保留真实存在的目录）。纯函数可单测。</summary>
    public static string[] WarmupRoots()
    {
        var roots = new List<string>();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home) && Directory.Exists(home)) roots.Add(home);
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                string root = drive.RootDirectory.FullName;
                if (!roots.Any(r => string.Equals(r, root, StringComparison.OrdinalIgnoreCase)))
                    roots.Add(root);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return roots.ToArray();
    }

    /// <summary>启动后台预热；重复调用先取消上一轮。delayMs 让 UI 先出，再占用磁盘。</summary>
    public void Start(int delayMs = 4000)
    {
        Stop();
        if (!_enabled()) return;
        string[] roots = WarmupRoots();
        if (roots.Length == 0) return;
        var cts = new CancellationTokenSource();
        _cts = cts;
        _done = 0;
        _total = roots.Length;
        LastError = null;
        _task = Task.Run(() => RunAsync(roots, delayMs, cts.Token), cts.Token);
    }

    async Task RunAsync(string[] roots, int delayMs, CancellationToken token)
    {
        try
        {
            if (delayMs > 0)
                await Task.Delay(delayMs, token).ConfigureAwait(false);
            foreach (string root in roots)
            {
                if (token.IsCancellationRequested) return;
                _current = root;
                try
                {
                    // 真索引构建是同步阻塞 IO（遍历 + 写盘），放线程池并传 token，取消即时生效。
                    await Task.Run(() => _ensureIndex(root, token), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    LastError = ex.Message; // 单个根失败不影响其它根
                }
                finally
                {
                    _done++;
                    _current = "";
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LastError = ex.Message; }
        finally
        {
            if (!token.IsCancellationRequested) Completed?.Invoke();
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _task = null;
    }

    public void Dispose() => Stop();
}
