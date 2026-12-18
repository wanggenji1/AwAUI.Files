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
    void TogglePinTab(string id)
    {
        FileTab? tab = _tabs.Peek().FirstOrDefault(t => t.Id == id);
        if (tab is null) return;
        tab.IsPinned = !tab.IsPinned;
        CommitTabs();
        _status.Value = tab.IsPinned ? "已固定标签页：" + tab.Title : "已取消固定";
    }


    void RenameTab(string id)
    {
        FileTab? tab = _tabs.Peek().FirstOrDefault(t => t.Id == id);
        if (tab is null) return;
        _renameTabTargetId = id;
        _renameTabInput.Value = tab.CustomTitle;
        _renameTabModalOpen.Value = true;
    }


    void CommitRenameTab()
    {
        FileTab? tab = _tabs.Peek().FirstOrDefault(t => t.Id == _renameTabTargetId);
        if (tab is not null)
        {
            tab.CustomTitle = (_renameTabInput.Value ?? "").Trim();
            CommitTabs();
            _status.Value = "标签页已重命名";
        }
        _renameTabModalOpen.Value = false;
    }

    // ---- 收藏夹别名 ----

    void RenameFavorite(string path)
    {
        _favRenameTarget = path;
        _favRenameInput.Value = FavoriteDisplayName(path);
        _favRenameModalOpen.Value = true;
    }


    string FavoriteDisplayName(string path)
    {
        if (_settings.FavoriteAliases is not null && _settings.FavoriteAliases.TryGetValue(path, out string? alias) && !string.IsNullOrWhiteSpace(alias))
            return alias;
        return Path.GetFileName(path.TrimEnd('\\', '/')) is string name && !string.IsNullOrEmpty(name) ? name : path;
    }


    void CommitRenameFavorite()
    {
        if (!string.IsNullOrWhiteSpace(_favRenameTarget))
        {
            string alias = (_favRenameInput.Value ?? "").Trim();
            if (alias.Length == 0) _settings.FavoriteAliases.Remove(_favRenameTarget!);
            else _settings.FavoriteAliases[_favRenameTarget!] = alias;
            PersistSettings();
            _status.Value = "收藏夹名称已更新";
        }
        _favRenameModalOpen.Value = false;
    }


    void DeleteSelected()
    {
        HashSet<string> paths = _selectedPaths.Peek();
        if (paths.Count == 0) return;
        string[] list = new List<string>(paths).ToArray();
        if (GetBool("DeleteConfirmation") && !GetBool("QuickRecycle"))
        {
            OpenConfirm("delete", "确认删除", "确定要删除这 " + list.Length + " 项吗？此操作会将项目移到回收站。", "删除", list);
            return;
        }
        FireAndForget(DeleteSelectedCore(list), "删除");
    }


    void DeleteSelectedPermanent()
    {
        string[] list = new List<string>(_selectedPaths.Peek()).ToArray();
        if (list.Length == 0) { _status.Value = "请先选择要永久删除的项目"; return; }
        OpenConfirm("deletePermanent", "确认永久删除",
            "确定要永久删除这 " + list.Length + " 项吗？此操作无法撤销。", "永久删除", list);
    }


    void RequestClearRecycleBin()
    {
        OpenConfirm("clearBin", "清空回收站",
            "确定要清空回收站吗？其中的项目将被永久删除且无法恢复。", "清空回收站", Array.Empty<string>());
    }


    void OpenConfirm(string kind, string title, string message, string actionLabel, string[] names)
    {
        _confirmKind = kind;
        _confirmTitle.Value = title;
        _confirmMessage.Value = message;
        _confirmActionLabel.Value = actionLabel;
        _pendingDelete.Update(_ => names);
        _confirmDeleteOpen.Value = true;
    }


    void CancelDelete()
    {
        _confirmDeleteOpen.Value = false;
        _pendingDelete.Update(_ => Array.Empty<string>());
        _confirmKind = "delete";
        _pendingRenameTarget = null;
        _pendingRenameFinal = "";
    }


    void ConfirmDelete()
    {
        string[] list = _pendingDelete.Peek();
        string kind = _confirmKind;
        string? renameTarget = _pendingRenameTarget;
        string renameFinal = _pendingRenameFinal;
        _confirmDeleteOpen.Value = false;
        _pendingDelete.Update(_ => Array.Empty<string>());
        _confirmKind = "delete";
        _pendingRenameTarget = null;
        _pendingRenameFinal = "";
        if (kind == "renameExt")
        {
            if (renameTarget is not null) ApplyRename(renameTarget, renameFinal);
            return;
        }
        if (kind == "clearBin") { ExecuteClearRecycleBin(); return; }
        if (kind == "replaceWinE") { ExecuteReplaceWinE(_pendingWinEEnable); return; }
        if (list.Length > 0) FireAndForget(DeleteSelectedCore(list, permanent: kind == "deletePermanent"), "删除");
    }


    async Task DeleteSelectedCore(string[] list, bool permanent = false)
    {
        string verbLabel = permanent ? "永久删除" : "删除";
        OperationScope scope = BeginOperation(verbLabel, list.Length + " 项", list.Length);
        CancellationTokenSource cts = scope.Cts;
        int taskId = scope.TaskId;
        var progress = scope.Progress;
        _selected.Value = null;
        ClearSelection();
        try
        {
            // 回收站放不下时 Windows 会静默永久删除全部。
            // 因此"非永久删除"路径一旦移入回收站失败，立即中止并告知用户，绝不回退成永久删除。
            bool recycleAttempted = !permanent && RecycleBin.IsSupported;
            bool recycled = recycleAttempted && RecycleBin.MoveToRecycleBin(list);
            FileOperations.Result result;
            string summary;
            if (recycleAttempted && !recycled)
            {
                result = new FileOperations.Result(0, new List<string>(list));
                summary = "无法移入回收站，已取消删除（未删除任何项目）";
            }
            else
            {
                result = recycled
                    ? new FileOperations.Result(list.Length, new List<string>())
                    : await FileOperations.DeleteAsync(list, progress, cts.Token);
                bool innerFailed = result.Failures.Count > 0;
                string verb = recycled ? "已移到回收站 " : "已删除 ";
                summary = verb + result.Succeeded + " 项"
                    + (innerFailed ? "，失败 " + result.Failures.Count + " 项" : "");
            }
            bool failed = result.Failures.Count > 0;
            if (UiAlive)
            {
                if (recycled && result.Succeeded > 0)
                    RecordDeletionForUndo(list);
                FinishTask(taskId, failed, summary);
                _status.Value = summary;
                ShowToast(summary, failed);
                if (!failed) InvalidateTreeCache(list);
                Refresh();
            }
        }
        catch (OperationCanceledException)
        {
            FinishTask(taskId, true, "已取消");
            if (UiAlive) ShowToast("删除已取消", isError: true);
        }
        catch (Exception ex)
        {
            // 任何异常都必须收尾任务，否则永久停在"Stopping…"。
            FinishTask(taskId, true, "删除失败：" + ex.Message);
            if (UiAlive) ShowToast("删除失败：" + ex.Message, isError: true);
        }
        finally
        {
            EndOperation(cts);
        }
    }


    string[] SelectionPaths(FileEntry? clicked)
    {
        HashSet<string> selected = _selectedPaths.Peek();
        if (selected.Count > 0 && (clicked is null || selected.Contains(clicked.FullPath)))
            return new List<string>(selected).ToArray();
        return clicked is null ? Array.Empty<string>() : new[] { clicked.FullPath };
    }


    static bool SameVolume(string source, string destination)
    {
        try
        {
            string? a = Path.GetPathRoot(Path.GetFullPath(source));
            string? b = Path.GetPathRoot(Path.GetFullPath(destination));
            return !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }


    void CopySelection(FileEntry? clicked)
    {
        string[] paths = SelectionPaths(clicked);
        if (paths.Length == 0) return;
        _clipboard.Update(_ => paths);
        _clipboardCut.Value = false;
        // 同步系统剪贴板（文本路径）：AwAUI 抽象层只支持 SetTextAsync，外部程序可粘贴路径文本；
        // 完整 CF_HDROP 文件剪贴板需平台后端，本项目内部复制/剪切仍以 _clipboard 状态为准。
        FireAndForget(Root?.Input.Clipboard?.SetTextAsync(string.Join(Environment.NewLine, paths)), "写入剪贴板");
        _status.Value = "已复制 " + paths.Length + " 项";
    }


    void CutSelection(FileEntry? clicked)
    {
        string[] paths = SelectionPaths(clicked);
        if (paths.Length == 0) return;
        _clipboard.Update(_ => paths);
        _clipboardCut.Value = true;
        FireAndForget(Root?.Input.Clipboard?.SetTextAsync(string.Join(Environment.NewLine, paths)), "写入剪贴板");
        _status.Value = "已剪切 " + paths.Length + " 项";
    }


    void PasteIntoCurrent()
    {
        // 回收站/暂存站视图没有真实目录：_path 还是上次浏览的路径，直接粘贴会落到那里而不自知。
        if (VirtualFolderService.IsVirtual(_virtualFolder.Peek()))
        {
            _status.Value = "虚拟文件夹视图不支持粘贴，请先打开一个真实目录";
            ShowToast("虚拟文件夹视图不支持粘贴", isError: true);
            return;
        }
        string[] paths = _clipboard.Peek();
        if (paths.Length == 0) return;
        // 源被外部删除后剪贴板仍持失效路径，每次 Ctrl+V 都重复失败；提前过滤并自清。
        paths = Array.FindAll(paths, p => File.Exists(p) || Directory.Exists(p));
        if (paths.Length == 0)
        {
            _clipboard.Update(_ => Array.Empty<string>());
            _clipboardCut.Value = false;
            _status.Value = "剪贴板中的项目已不存在，已清空";
            return;
        }
        string destination = _path.Peek();
        bool cut = _clipboardCut.Peek();
        string sameDiskMode = GetSettingText("SameDiskCopyMode", "资源管理器风格");
        if (sameDiskMode != "资源管理器风格" && paths.Length > 0 && SameVolume(paths[0], destination))
            cut = sameDiskMode == "总是移动";

        // 冲突一次性列出、引擎不二次弹窗。
        // 先扫描全部源项的目标名，命中任一冲突就弹出一次"一次选择全部应用"对话框。
        var names = new List<string>();
        foreach (string source in paths)
        {
            string name = Path.GetFileName(source.TrimEnd('\\', '/'));
            if (name.Length == 0) continue;
            string target = Path.Combine(destination, name);
            if (File.Exists(target) || Directory.Exists(target)) names.Add(name);
        }
        if (names.Count > 0)
        {
            _pendingPaste = paths;
            _pendingPasteDestination = destination;
            _pendingPasteCut = cut;
            _collisionNames.Update(_ => names.ToArray());
            _collisionCount.Value = names.Count;
            _collisionOpen.Value = true;
            return;
        }
        FireAndForget(PasteIntoCurrentCore(paths, destination, cut, NameCollision.GenerateUnique), cut ? "移动" : "复制");
    }


    void CancelCollision()
    {
        _collisionOpen.Value = false;
        _pendingPaste = Array.Empty<string>();
        _pendingPasteDestination = "";
        _collisionNames.Update(_ => Array.Empty<string>());
        _collisionCount.Value = 0;
    }


    void ResolveCollision(NameCollision strategy)
    {
        string[] paths = _pendingPaste;
        string destination = _pendingPasteDestination;
        bool cut = _pendingPasteCut;
        _collisionOpen.Value = false;
        _pendingPaste = Array.Empty<string>();
        _collisionNames.Update(_ => Array.Empty<string>());
        if (paths.Length > 0) FireAndForget(PasteIntoCurrentCore(paths, destination, cut, strategy), cut ? "移动" : "复制");
    }


    readonly SemaphoreSlim _sameDiskGate = new(1, 1);


    async Task PasteIntoCurrentCore(string[] paths, string destination, bool cut, NameCollision strategy)
    {
        string verb = cut ? "移动" : "复制";
        bool queue = GetBool("QueueSameDisk") && paths.Length > 0 && SameVolume(paths[0], destination);
        OperationScope scope = BeginOperation(verb, paths.Length + " 项 → " + destination, paths.Length);
        CancellationTokenSource cts = scope.Cts;
        int taskId = scope.TaskId;
        // 预写日志：操作开始前原子落盘"源清单/目标/策略/项数"，进度随每项推进，
        // 崩溃后重启可在「操作历史」看到未结束批次并核对。IO 失败由 Core 吞掉，不影响真实操作。
        string journalId = OperationJournal.Begin(cut ? "move" : "copy", paths, destination, strategy.ToString());
        if (queue) await _sameDiskGate.WaitAsync();
        try
        {
            // 「快速复制」开启时不逐项上报进度（任务中心只显示开始/结束），减少 UI 抖动。
            IProgress<FileOperations.Progress>? progress = GetBool("QuickCopy")
                ? null
                : new System.Progress<FileOperations.Progress>(p =>
                {
                    UpdateTask(taskId, p.Done, p.Total, p.Current);
                    // journal 落盘是同步文件 IO：在 UI 线程的进度回调里逐项写会卡界面（大量小文件时尤其明显），
                    // 丢到线程池异步写，崩溃安全语义不变（重启仍能看到未结束批次），只是进度快照略有延迟。
                    _ = Task.Run(() => OperationJournal.UpdateProgress(journalId, p.Done));
                });
            // 「复制后校验」开启时逐项比对源与目标内容，哈希不符计入失败清单（Core 真实现，非假开关）。
            FileOperations.Result result = cut
                ? await FileOperations.MoveAsync(paths, destination, strategy, progress, cts.Token)
                : await FileOperations.CopyAsync(paths, destination, strategy, GetBool("VerifyCopy"), progress, cts.Token);
            // 操作真正结束（成功或部分失败）后落最终计数再清日志；异常/取消路径故意不清，留待重启核对。
            OperationJournal.UpdateProgress(journalId, result.Succeeded);
            OperationJournal.Complete(journalId);
            bool failed = result.Failures.Count > 0;
            string summary = "已" + verb + " " + result.Succeeded + " 项到 " + destination
                + (failed ? "，失败 " + result.Failures.Count + " 项" : "");
            if (UiAlive)
            {
                // 只记实际成功的源→落点配对（no-op/skip 已由 Result 过滤，不会错位）。
                if (result.Succeeded > 0 && result.TargetList.Count > 0)
                    _undoRedo.Push(new UndoAction(cut ? UndoKind.Move : UndoKind.Copy,
                        result.SourceList, result.TargetList));
                FinishTask(taskId, failed, summary);
                _status.Value = summary;
                ShowToast(summary, failed);
                // 只在移动且全部成功时清空剪贴板（部分失败时保留源，避免数据丢失）。
                if (cut && !failed)
                {
                    _clipboard.Update(_ => Array.Empty<string>());
                    _clipboardCut.Value = false;
                }
                ClearSelection();
                InvalidateTreeCache(paths);
                // 按实际粘贴目标刷新，而不是无条件刷当前栏：右栏粘贴/冲突期间切换过目录时，
                // 当前 _path 可能已不是 destination，导致"文件已复制但列表不更新、重进才看到"。
                bool targetIsLeft = string.Equals(destination, _path.Peek(), StringComparison.OrdinalIgnoreCase);
                bool targetIsRight = string.Equals(destination, _rightPath.Peek(), StringComparison.OrdinalIgnoreCase);
                if (targetIsLeft) Refresh();
                if (targetIsRight && !targetIsLeft) RefreshRight();
                if (!targetIsLeft && !targetIsRight) Refresh(); // 目标已不在任何一栏：兜底刷当前栏
            }
        }
        catch (OperationCanceledException)
        {
            FinishTask(taskId, true, "已取消");
            if (UiAlive) ShowToast(verb + "已取消", isError: true);
        }
        catch (Exception ex)
        {
            FinishTask(taskId, true, verb + "失败：" + ex.Message);
            if (UiAlive) ShowToast(verb + "失败：" + ex.Message, isError: true);
        }
        finally
        {
            EndOperation(cts);
            if (queue) _sameDiskGate.Release();
        }
    }


    void BeginRename(FileEntry? entry)
    {
        if (entry is null) return;
        if (_renameOpen.Value) CancelRename(); // 已经开着时重新指定目标，先清掉旧状态
        _renameTarget = entry.FullPath;
        _renameOriginalExtension = entry.IsDirectory ? "" : entry.Extension;
        _renameText.Value = GetBool("ShowExtensions") ? entry.Name :
            (entry.IsDirectory ? entry.Name : Path.GetFileNameWithoutExtension(entry.Name));
        _renameOpen.Value = true;
    }


    void CancelRename()
    {
        _renameOpen.Value = false;
        _renameTarget = null;
    }


    void CommitRename()
    {
        string? target = _renameTarget;
        if (target is null) { CancelRename(); return; }
        string entered = _renameText.Value.Trim();
        string finalName = GetBool("ShowExtensions")
            ? entered
            : FileOperations.PreserveExtension(entered, _renameOriginalExtension);
        // 「扩展名更改时警告」：改变文件类型（扩展名）先确认，避免误把 .txt 改成 .exe。
        if (GetBool("WarnExtensionChange") &&
            SettingBehaviors.ExtensionWouldChange(finalName, _renameOriginalExtension))
        {
            _pendingRenameTarget = target;
            _pendingRenameFinal = finalName;
            _renameOpen.Value = false;
            OpenConfirm("renameExt", "更改文件类型？",
                "重命名将改变文件扩展名（“" + _renameOriginalExtension + "” → “" + Path.GetExtension(finalName) +
                "”），可能导致文件无法打开。确定继续吗？", "仍然重命名", new[] { target });
            return;
        }
        ApplyRename(target, finalName);
    }


    void ApplyRename(string target, string finalName)
    {
        if (FileOperations.Rename(target, finalName))
        {
            string? parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent))
                _undoRedo.Push(new UndoAction(UndoKind.Rename, new[] { target },
                    new[] { Path.Combine(parent, finalName) }));
            _status.Value = "已重命名：" + Path.GetFileName(target) + " → " + finalName;
            InvalidateTreeCache(target);
        }
        else
        {
            _status.Value = "重命名失败：名称无效或已存在";
        }
        CancelRename();
        Refresh();
    }


    void OnRenameKeyDown(KeyEvent e)
    {
        e.StopPropagation();
        if (e.Key == "Enter") { CommitRename(); return; }
        if (e.Key == "Escape") { CancelRename(); return; }
    }


    FileEntry? SelectedEntryFromState()
    {
        string? selected = _selected.Peek();
        if (string.IsNullOrEmpty(selected)) return null;
        foreach (FileEntry entry in _entries.Peek())
        {
            if (string.Equals(entry.FullPath, selected, StringComparison.OrdinalIgnoreCase)) return entry;
        }
        return null;
    }


    void MoveSelection(int delta, bool extend)
    {
        FileEntry[] entries = _entries.Peek();
        if (entries.Length == 0) return;
        string? selected = _selected.Peek();
        int index = -1;
        for (int i = 0; i < entries.Length; i++)
        {
            if (string.Equals(entries[i].FullPath, selected, StringComparison.OrdinalIgnoreCase)) { index = i; break; }
        }
        index = Math.Clamp(index + delta, 0, entries.Length - 1);
        string target = entries[index].FullPath;
        _selected.Value = target;
        if (extend)
        {
            if (_anchorPath is null) _anchorPath = selected ?? target;
            SelectRange(_anchorPath, target);
        }
        else
        {
            _selectedPaths.Update(_ => new HashSet<string>(new[] { target }, StringComparer.OrdinalIgnoreCase));
            _anchorPath = target;
        }
    }

    // 统一的"单击选中 / 双击打开（或按配置单击打开）"判定。
    // key 必须能区分不同条目（用路径前缀），避免列表/树/收藏夹之间误判为双击。
    // SingleClickOpen 保留为竞品同款配置项：开启时单击即打开，关闭（默认）时双击才打开。

    bool ShouldActivate(string key)
    {
        if (GetBool("SingleClickOpen"))
        {
            _lastClickMs = 0;
            _lastClickPath = null;
            return true;
        }
        long now = Environment.TickCount64;
        bool isDouble = now - _lastClickMs < 400 &&
            string.Equals(_lastClickPath, key, StringComparison.OrdinalIgnoreCase);
        _lastClickMs = isDouble ? 0 : now;
        _lastClickPath = isDouble ? null : key;
        return isDouble;
    }


    void FavoriteClick(string label)
    {
        if (ShouldActivate("fav:" + label)) OpenFavorite(label);
    }


    void DriveClick(string name)
    {
        if (ShouldActivate("drive:" + name)) OpenDrive(name);
    }


    void RecentClick(RecentFile file)
    {
        if (ShouldActivate("recent:" + file.FullPath)) OpenRecent(file);
    }


    void SelectEntry(FileEntry entry, PointerEvent e)
    {
        bool command = PointerCommandDown(e);
        bool shift = PointerShiftDown(e);

        if (command)
        {
            _selected.Value = entry.FullPath;
            _anchorPath = entry.FullPath;
            _selectedPaths.Update(current =>
            {
                var set = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
                if (!set.Add(entry.FullPath)) set.Remove(entry.FullPath);
                return set;
            });
            _lastClickMs = 0;
            _lastClickPath = null;
            _status.Value = "已选择 " + _selectedPaths.Peek().Count + " 项";
            return;
        }

        if (shift && _anchorPath is not null)
        {
            SelectRange(_anchorPath, entry.FullPath);
            _selected.Value = entry.FullPath;
            _lastClickMs = 0;
            _lastClickPath = null;
            _status.Value = "已选择 " + _selectedPaths.Peek().Count + " 项";
            return;
        }

        _selected.Value = entry.FullPath;
        _selectedPaths.Update(_ => new HashSet<string>(new[] { entry.FullPath }, StringComparer.OrdinalIgnoreCase));
        _anchorPath = entry.FullPath;
        if (ShouldActivate("entry:" + entry.FullPath))
        {
            if (entry.IsDirectory) Navigate(entry.FullPath);
            else OpenEntry(entry);
        }
    }


    void ToggleSort(FileSortColumn column)
    {
        if (_sortColumn.Value == column)
        {
            _descending.Value = !_descending.Value;
        }
        else
        {
            _sortColumn.Value = column;
            _descending.Value = false;
        }
        PersistSort();
        Refresh();
    }


    string SortLabel() => _sortColumn.Value switch

    {
        FileSortColumn.Modified => "修改日期",
        FileSortColumn.Type => "类型",
        FileSortColumn.Size => "大小",
        _ => "名称",
    };


    FileEntry? FindSelected()
    {
        string? name = _selected.Value;
        if (string.IsNullOrEmpty(name)) return null;
        foreach (FileEntry entry in _entries.Value)
        {
            if (string.Equals(entry.FullPath, name, StringComparison.OrdinalIgnoreCase)) return entry;
        }
        return null;
    }


    protected override void OnUnmount()
    {
        _disposed = true;
        _scanGeneration++;
        // 卸载后旧后台任务不得继续写 UI；取消并释放运行中的操作。
        _operationCts?.Cancel();
        _operationCts?.Dispose();
        _operationCts = null;
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = null;
        _indexWarmup?.Dispose(); // 关闭时取消后台索引预热，避免残留 IO/任务
        _indexWarmup = null;
    }

    // 侧栏懒加载缓存：建/删/改名/移动后受影响目录的子项会失效，按父目录精确清理。
    // 不能在 Refresh 里全清——搜索每次按键都 Refresh，会把已展开节点清成空且不再重扫。

    void InvalidateTreeCache(params string[] affectedPaths)
    {
        foreach (string affected in affectedPaths)
        {
            if (string.IsNullOrEmpty(affected)) continue;
            string? parent = Path.GetDirectoryName(affected.TrimEnd('\\', '/'));
            if (!string.IsNullOrEmpty(parent))
            {
                foreach (string key in new List<string>(_treeChildren.Keys))
                    if (string.Equals(key, parent, StringComparison.OrdinalIgnoreCase)) _treeChildren.Remove(key);
            }
            // affected 自身若是目录（新建/删目录），也要清它的子项缓存。
            _treeChildren.Remove(affected);
            // 文件夹大小同理会陈旧：清 affected 及其所有祖先的大小缓存（父目录的大小包含子项）。
            string? cursor = affected.TrimEnd('\\', '/');
            while (!string.IsNullOrEmpty(cursor))
            {
                foreach (string key in new List<string>(_folderSizes.Keys))
                    if (string.Equals(key, cursor, StringComparison.OrdinalIgnoreCase)) _folderSizes.Remove(key);
                cursor = Path.GetDirectoryName(cursor);
            }
            _folderSizesVersion.Value++;
        }
    }


}