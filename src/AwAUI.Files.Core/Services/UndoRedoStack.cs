using System;
using System.Collections.Generic;
using System.Linq;

namespace AwAUI.Files.Core.Services;

/// <summary>可撤销的文件操作类型（与 UI 逆操作派发一一对应）。</summary>
public enum UndoKind
{
    Create,
    Copy,
    Move,
    Rename,
    Delete
}

/// <summary>
/// 一次可撤销操作的前后快照。Before/After 均为“完整路径列表”，顺序一一对应：
/// - Create：Before 空、After = 新建路径（Detail 记 folder/file，供 Redo 重建）
/// - Copy/Move：Before = 实际参与操作的源、After = 实际落点（含 (2) 后缀）
/// - Rename：Before = [旧路径]、After = [新路径]
/// - Delete：Before = 原路径、After = 回收站 Shell 项名（ParseName 用），Detail = recycle/permanent
/// </summary>
public sealed record UndoAction(
    UndoKind Kind,
    IReadOnlyList<string> Before,
    IReadOnlyList<string> After,
    string? Detail = null);

/// <summary>
/// 文件操作撤销/重做双栈（进程内会话级，不持久化——重启后磁盘可能已被外部改变，
/// 持久化旧快照会让“撤销”指向不存在或已易主的路径）。新操作入栈时清空重做栈。
/// </summary>
public sealed class UndoRedoStack
{
    public const int DefaultCapacity = 32;
    readonly int _capacity;
    readonly List<UndoAction> _undo = new();
    readonly List<UndoAction> _redo = new();

    public UndoRedoStack(int capacity = DefaultCapacity)
    {
        _capacity = Math.Max(1, capacity);
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    public void Push(UndoAction action)
    {
        if (action is null) throw new ArgumentNullException(nameof(action));
        _undo.Add(action);
        while (_undo.Count > _capacity) _undo.RemoveAt(0);
        _redo.Clear();
    }

    public UndoAction? PeekUndo => _undo.Count > 0 ? _undo[^1] : null;
    public UndoAction? PeekRedo => _redo.Count > 0 ? _redo[^1] : null;

    /// <summary>只读快照：撤销栈按“最近在前”、重做栈按“下一个在前”。供操作历史面板展示。</summary>
    public UndoAction[] UndoSnapshot() => _undo.AsEnumerable().Reverse().ToArray();
    public UndoAction[] RedoSnapshot() => _redo.AsEnumerable().Reverse().ToArray();

    /// <summary>批量撤销/重做最多 count 步，返回实际执行步数（由调用方逐条执行逆操作）。</summary>
    public int TakeUndo(int count)
    {
        int n = Math.Clamp(count, 0, _undo.Count);
        for (int i = 0; i < n; i++) PopUndo();
        return n;
    }
    public int TakeRedo(int count)
    {
        int n = Math.Clamp(count, 0, _redo.Count);
        for (int i = 0; i < n; i++) PopRedo();
        return n;
    }

    /// <summary>替换栈顶撤销项（删除 Redo 后 shell 名会变，需要更新映射）。</summary>
    public void ReplaceTopUndo(UndoAction action)
    {
        if (_undo.Count == 0) { Push(action); return; }
        _undo[^1] = action;
    }

    public UndoAction? PopUndo()
    {
        if (_undo.Count == 0) return null;
        UndoAction action = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(action);
        while (_redo.Count > _capacity) _redo.RemoveAt(0);
        return action;
    }

    public UndoAction? PopRedo()
    {
        if (_redo.Count == 0) return null;
        UndoAction action = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(action);
        while (_undo.Count > _capacity) _undo.RemoveAt(0);
        return action;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
