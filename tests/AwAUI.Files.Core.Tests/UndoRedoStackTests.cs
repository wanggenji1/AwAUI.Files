using System;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class UndoRedoStackTests
{
    static UndoAction Make(UndoKind kind, string path) =>
        new(kind, new[] { path }, new[] { path + ".out" });

    [Fact]
    public void NewStack_IsEmpty()
    {
        var stack = new UndoRedoStack();
        Assert.False(stack.CanUndo);
        Assert.False(stack.CanRedo);
        Assert.Null(stack.PeekUndo);
        Assert.Null(stack.PopUndo());
        Assert.Null(stack.PopRedo());
    }

    [Fact]
    public void Push_ThenUndo_MovesToRedo()
    {
        var stack = new UndoRedoStack();
        UndoAction action = Make(UndoKind.Copy, @"C:\src\a.txt");
        stack.Push(action);

        Assert.True(stack.CanUndo);
        Assert.Same(action, stack.PeekUndo);
        Assert.Same(action, stack.PopUndo());
        Assert.False(stack.CanUndo);
        Assert.True(stack.CanRedo);
        Assert.Same(action, stack.PeekRedo);
        Assert.Same(action, stack.PopRedo());
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void Push_AfterUndo_ClearsRedo()
    {
        var stack = new UndoRedoStack();
        UndoAction first = Make(UndoKind.Copy, "a");
        UndoAction second = Make(UndoKind.Move, "b");
        stack.Push(first);
        stack.Push(second);
        Assert.Same(second, stack.PopUndo()); // LIFO：后入栈的先撤销
        Assert.Same(first, stack.PopUndo());
        Assert.True(stack.CanRedo);

        stack.Push(Make(UndoKind.Rename, "c"));
        Assert.False(stack.CanRedo, "新操作必须清空重做栈");
        Assert.Null(stack.PopRedo());
        Assert.True(stack.CanUndo);
    }

    [Fact]
    public void Capacity_KeepsNewest()
    {
        var stack = new UndoRedoStack(capacity: 2);
        UndoAction a = Make(UndoKind.Create, "a");
        UndoAction b = Make(UndoKind.Create, "b");
        UndoAction c = Make(UndoKind.Create, "c");
        stack.Push(a);
        stack.Push(b);
        stack.Push(c);

        Assert.Equal(2, stack.UndoCount);
        Assert.Same(c, stack.PopUndo()); // a 已被容量淘汰，栈顶是 c
        Assert.Same(b, stack.PopUndo());
    }

    [Fact]
    public void ReplaceTopUndo_UpdatesWithoutChangingDepth()
    {
        var stack = new UndoRedoStack();
        stack.Push(Make(UndoKind.Delete, "a"));
        UndoAction replacement = new(UndoKind.Delete, new[] { @"C:\a.txt" }, new[] { "$R123" }, "recycle");
        stack.ReplaceTopUndo(replacement);

        Assert.Equal(1, stack.UndoCount);
        Assert.Same(replacement, stack.PeekUndo);
    }

    [Fact]
    public void ReplaceTopUndo_OnEmpty_Pushes()
    {
        var stack = new UndoRedoStack();
        UndoAction action = Make(UndoKind.Delete, "a");
        stack.ReplaceTopUndo(action);
        Assert.Same(action, stack.PeekUndo);
    }

    [Fact]
    public void Clear_EmptiesBothStacks()
    {
        var stack = new UndoRedoStack();
        stack.Push(Make(UndoKind.Copy, "a"));
        stack.PopUndo();
        Assert.True(stack.CanRedo);
        stack.Clear();
        Assert.False(stack.CanUndo);
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void Snapshot_And_TakeUndo_ReturnNewestFirst()
    {
        var stack = new UndoRedoStack();
        UndoAction a = Make(UndoKind.Copy, "a");
        UndoAction b = Make(UndoKind.Move, "b");
        UndoAction c = Make(UndoKind.Rename, "c");
        stack.Push(a); stack.Push(b); stack.Push(c);

        UndoAction[] undoView = stack.UndoSnapshot();
        Assert.Equal(new[] { c, b, a }, undoView); // 历史面板：最近在前
        Assert.Empty(stack.RedoSnapshot());

        Assert.Equal(2, stack.TakeUndo(2));
        Assert.Same(a, stack.PeekUndo);
        Assert.Equal(2, stack.RedoSnapshot().Length);
        Assert.Equal(1, stack.UndoSnapshot().Length);
    }

    [Fact]
    public void TakeUndo_ClampsToAvailable()
    {
        var stack = new UndoRedoStack();
        stack.Push(Make(UndoKind.Copy, "a"));
        Assert.Equal(1, stack.TakeUndo(99));
        Assert.Equal(0, stack.TakeUndo(5));
        Assert.Equal(1, stack.TakeRedo(99));
    }

    [Fact]
    public void Push_Null_Throws()
    {
        var stack = new UndoRedoStack();
        Assert.Throws<ArgumentNullException>(() => stack.Push(null!));
    }
}
