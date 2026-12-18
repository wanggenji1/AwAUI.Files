using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.UI;
using AwAUI.Controls;
using AwAUI.Controls.Primitives;
using AwAUI.Platform;
using AwAUI.Icons.Lucide;
using AwAUI.Svg;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using AwAUI.Themes.Fluent;

namespace AwAUI.Files.UI;

public partial class App
{
    void ShowToast(string message, bool isError = false)
    {
        int id = ++_toastSeq;
        _toasts.Update(current =>
        {
            var list = new List<ToastItem>(current) { new ToastItem(id, message, isError) };
            while (list.Count > 4) list.RemoveAt(0);
            return list.ToArray();
        });
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(3500);
                if (UiAlive) DismissToast(id);
            }
            catch { /* 卸载/定时器异常不得逃逸到 TaskScheduler.UnobservedTaskException */ }
        });
    }


    void DismissToast(int id) =>

        _toasts.Update(current => Array.FindAll(current, t => t.Id != id));

    // ---- 崩溃恢复：启动时扫描未结束的批量操作 ----

    /// <summary>启动时调用：把预写日志里未正常结束的批次读进任务面板，提示用户核对源与目标。</summary>
    void LoadUnfinishedOperations()
    {
        try
        {
            OperationJournal.Entry[] entries = OperationJournal.FindUnfinished();
            _unfinished.Value = entries;
            if (entries.Length > 0)
                ShowToast("检测到 " + entries.Length + " 次上次未完成的操作，请在操作历史中核对", isError: true);
        }
        catch { /* 日志损坏不影响启动 */ }
    }

    /// <summary>用户核对后手动清除某条未完成记录（不触碰任何真实文件）。</summary>
    void AcknowledgeUnfinished(string id)
    {
        OperationJournal.Remove(id);
        _unfinished.Update(current => Array.FindAll(current, e => e.Id != id));
    }

    void AcknowledgeAllUnfinished()
    {
        foreach (OperationJournal.Entry e in _unfinished.Peek()) OperationJournal.Remove(e.Id);
        _unfinished.Value = Array.Empty<OperationJournal.Entry>();
    }

    // ---- 任务进度中心 ----

    const int MaxTaskRows = 50;


    /// <summary>右下角进度卡只显示最近一个未完成任务；全部完成后由 FinishTask 自动隐藏。</summary>
    TaskItem? ActiveProgressTask()
    {
        for (int i = _tasks.Value.Length - 1; i >= 0; i--)
            if (!_tasks.Value[i].Finished) return _tasks.Value[i];
        return null;
    }

    int BeginTask(string kind, string detail, int total)
    {
        int id = ++_taskSeq;
        _toastProgressVisible.Value = true;
        var item = new TaskItem(id, kind, detail, 0, Math.Max(total, 1), "", false, false);
        // 长会话任务列表只增不减会无界增长：新建任务时按上限丢弃最旧项（保留近期完成历史）。
        _tasks.Update(current =>
        {
            var list = new List<TaskItem>(current) { item };
            if (list.Count > MaxTaskRows) list.RemoveRange(0, list.Count - MaxTaskRows);
            return list.ToArray();
        });
        return id;
    }


    void UpdateTask(int id, int done, int total, string current)
    {
        _tasks.Update(list =>
        {
            var next = new TaskItem[list.Length];
            for (int i = 0; i < list.Length; i++)
            {
                TaskItem t = list[i];
                next[i] = t.Id == id
                    ? t with { Done = done, Total = Math.Max(total, 1), Current = current }
                    : t;
            }
            return next;
        });
    }


    void FinishTask(int id, bool failed, string result)
    {
        _tasks.Update(list =>
        {
            var next = new TaskItem[list.Length];
            for (int i = 0; i < list.Length; i++)
            {
                TaskItem t = list[i];
                next[i] = t.Id == id ? t with { Finished = true, Failed = failed, Done = t.Total, Current = result } : t;
            }
            // 没有其它进行中的任务时收起右下角进度卡（操作历史里仍保留完成记录）。
            if (!next.Any(t => !t.Finished)) _toastProgressVisible.Value = false;
            return next;
        });
    }


    void ClearFinishedTasks() =>

        _tasks.Update(list => Array.FindAll(list, t => !t.Finished));


    void ToggleTaskCenter() => _taskCenterOpen.Value = !_taskCenterOpen.Value;


    string TaskProgressText(TaskItem t) =>

        t.Finished ? t.Current : (t.Total > 0 ? (t.Done * 100 / t.Total) + "%　" : "") + t.Current;


    string TaskRowClass(TaskItem t) =>

        !t.Finished ? "task-row" : (t.Failed ? "task-row task-row-failed" : "task-row task-row-done");

    double TaskPercent(TaskItem t) => t.Total > 0 ? (double)t.Done * 100 / t.Total : 0;

    string TaskTabClass(string tab) => _taskTab.Value == tab ? "task-tab task-tab-active" : "task-tab";

    UndoAction[] UndoHistoryEntries() => _undoRedo.UndoSnapshot();
    UndoAction[] RedoHistoryEntries() => _undoRedo.RedoSnapshot();

    /// <summary>批量撤销到底：任一步失败即停在该步（保留剩余记录供重试），刷新一次。</summary>
    void UndoAll()
    {
        int done = 0;
        while (_undoRedo.PeekUndo is UndoAction a)
        {
            if (!ApplyUndoAction(a, redo: false)) break;
            _undoRedo.PopUndo();
            done++;
        }
        if (done == 0) { ShowToast("没有可撤销的操作"); return; }
        _status.Value = "已撤销 " + done + " 步操作";
        ShowToast(_status.Value);
        InvalidateTreeCache(Array.Empty<string>());
        ClearSelection();
        Refresh();
    }

    void RedoAll()
    {
        int done = 0;
        while (_undoRedo.PeekRedo is UndoAction a)
        {
            if (!ApplyUndoAction(a, redo: true)) break;
            _undoRedo.PopRedo();
            done++;
        }
        if (done == 0) { ShowToast("没有可重做的操作"); return; }
        _status.Value = "已重做 " + done + " 步操作";
        ShowToast(_status.Value);
        InvalidateTreeCache(Array.Empty<string>());
        ClearSelection();
        Refresh();
    }


    void CancelOperations()
    {
        // 原实现无论有没有在跑的任务都弹"已请求取消"，且不 FinishTask——操作若卡在不响应 token 的
        // 同步段（如回收站），任务永远停在"停止中"。只在确有未完成任务时取消并立即落终态。
        TaskItem[] active = _tasks.Peek();
        int activeId = -1;
        for (int i = active.Length - 1; i >= 0; i--)
            if (!active[i].Finished) { activeId = active[i].Id; break; }
        if (_operationCts is null && activeId < 0)
        {
            ShowToast("当前没有可取消的操作");
            return;
        }
        _operationCts?.Cancel();
        if (activeId >= 0) FinishTask(activeId, true, "已取消");
        ShowToast("已请求取消当前操作");
    }

    // 两个同类操作并发会崩，必须先取消前一个（CTS 只保留一个）。
    // 取消必须在所有异常分支 FinishTask，否则任务永久停在"Stopping…"。

    readonly record struct OperationScope(CancellationTokenSource Cts, int TaskId,

        Progress<FileOperations.Progress> Progress);


    OperationScope BeginOperation(string kind, string detail, int total)
    {
        _operationCts?.Cancel();
        _operationCts?.Dispose();
        var cts = new CancellationTokenSource();
        _operationCts = cts;
        int id = BeginTask(kind, detail, total);
        return new OperationScope(cts, id,
            new Progress<FileOperations.Progress>(p => UpdateTask(id, p.Done, p.Total, p.Current)));
    }


    void EndOperation(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_operationCts, cts)) _operationCts = null;
        cts.Dispose();
    }


    bool UiAlive => !_disposed;

    bool _settingsSaveWarned;

    // 设置写盘统一入口：失败时只提示一次（避免每次开关都弹 Toast），成功后清除标志以便下次失败再提示。

    void PersistSettings()
    {
        if (SettingsStore.Save(_settings)) { _settingsSaveWarned = false; return; }
        if (_settingsSaveWarned || !UiAlive) return;
        _settingsSaveWarned = true;
        ShowToast("设置保存失败，本次更改仅对当前会话有效", isError: true);
    }

    // 事件分发层统一兜底：onclick/onkeydown 里的异常一旦逃逸到原生消息循环会导致窗口崩溃
    // （原生回调边界的统一兜底）。

    void Safe(Action action, string context)
    {
        try { action(); }
        catch (Exception ex)
        {
            try { ShowToast(context + "失败：" + ex.Message, isError: true); }
            catch { /* 兜底本身失败也要吞掉，绝不向原生边界抛 */ }
        }
    }

    // 丢弃的异步任务必须观察异常，否则 Task 静默故障（剪贴板/启动器在卸载后调用也会抛）。

    void FireAndForget(Task? task, string context)
    {
        if (task is null) return;
        _ = task.ContinueWith(t =>
        {
            if (!t.IsFaulted || !UiAlive) return;
            try { ShowToast(context + "失败：" + (t.Exception?.InnerException?.Message ?? "未知错误"), isError: true); }
            catch { }
        }, TaskScheduler.Default);
    }

    // 缩略图同步加载 + 无缓存 + 坏图崩溃必须避免：
    // try/catch 回退到文件类型图标；超限/损坏文件不缓存，下次刷新可重试；缓存按 Key 有限增长。

    ImageSource? ThumbnailSource(FileEntry entry)
    {
        string key = entry.FullPath + "|" + entry.LastWriteTime.UtcTicks + "|" + entry.Length;
        if (_thumbCache.TryGetValue(key, out ImageSource? cached)) return cached;
        ImageSource? source = null;
        try
        {
            var info = new FileInfo(entry.FullPath);
            if (info.Exists && info.Length <= MaxThumbBytes)
                source = ImageSource.FromFile(entry.FullPath);
        }
        catch { source = null; }
        if (_thumbCache.Count >= MaxThumbCache) _thumbCache.Clear();
        _thumbCache[key] = source;
        return source;
    }

    // ---- 地址栏历史 / Ctrl+G 前往文件夹 ----

}