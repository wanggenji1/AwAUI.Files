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
    void RecordDeletionForUndo(string[] paths)
    {
        // 反查必须在删除完成后进行（回收站 Shell 项此时已就位）；查不到就不入栈，
        // 绝不让"撤销"静默失败——用户仍可从回收站手动还原。
        string[] shellNames = RecycleBin.FindShellNamesByOriginal(paths);
        if (shellNames.Length == 0) return;
        _undoRedo.Push(new UndoAction(UndoKind.Delete, paths, shellNames, "recycle"));
    }


    void Undo()
    {
        UndoAction? action = _undoRedo.PeekUndo;
        if (action is null) { ShowToast("没有可撤销的操作"); return; }
        try
        {
            bool ok = ApplyUndoAction(action, redo: false);
            if (!ok) { ShowToast("撤销失败：目标已不存在或位置被占用", isError: true); return; }
            _undoRedo.PopUndo();
            _status.Value = "已撤销：" + UndoVerb(action.Kind) + " " + action.Before.Count + " 项";
            ShowToast(_status.Value);
            InvalidateTreeCache(action.Before.Concat(action.After).ToArray());
            ClearSelection();
            Refresh();
        }
        catch (Exception ex)
        {
            ShowToast("撤销失败：" + ex.Message, isError: true);
        }
    }


    void Redo()
    {
        UndoAction? action = _undoRedo.PeekRedo;
        if (action is null) { ShowToast("没有可重做的操作"); return; }
        try
        {
            bool ok = ApplyUndoAction(action, redo: true);
            if (!ok) { ShowToast("重做失败：目标已不存在或位置被占用", isError: true); return; }
            _undoRedo.PopRedo();
            _status.Value = "已重做：" + UndoVerb(action.Kind) + " " + action.Before.Count + " 项";
            ShowToast(_status.Value);
            InvalidateTreeCache(action.Before.Concat(action.After).ToArray());
            ClearSelection();
            Refresh();
        }
        catch (Exception ex)
        {
            ShowToast("重做失败：" + ex.Message, isError: true);
        }
    }


    static string UndoVerb(UndoKind kind) => kind switch

    {
        UndoKind.Create => "新建",
        UndoKind.Copy => "复制",
        UndoKind.Move => "移动",
        UndoKind.Rename => "重命名",
        UndoKind.Delete => "删除",
        _ => "操作"
    };

    /// <summary>
    /// 对一条操作记录执行逆操作（redo=false）或重放（redo=true）。返回是否全部成功；
    /// 部分失败不半途修改栈——调用方据此决定保留记录供下次重试。
    /// </summary>

    bool ApplyUndoAction(UndoAction action, bool redo)
    {
        switch (action.Kind)
        {
            case UndoKind.Create:
                return redo ? RedoCreate(action) : DeletePaths(action.After);

            case UndoKind.Copy:
                if (redo) return ReapplyTransfer(action, move: false);
                return DeletePaths(action.After);

            case UndoKind.Move:
                if (redo) return ReapplyTransfer(action, move: true);
                return ReapplyTransfer(new UndoAction(UndoKind.Move, action.After, action.Before), move: true);

            case UndoKind.Rename:
                if (action.Before.Count == 0 || action.After.Count == 0) return false;
                string from = redo ? action.Before[0] : action.After[0];
                string to = redo ? action.After[0] : action.Before[0];
                return FileOperations.Rename(from, Path.GetFileName(to));

            case UndoKind.Delete:
                if (redo) return RedoDelete(action);
                // After 存回收站 Shell 项名，按原路径还原；Shell 会放回原始位置。
                return RecycleBin.Restore(action.After);

            default:
                return false;
        }
    }


    bool DeletePaths(IReadOnlyList<string> paths)
    {
        bool all = true;
        foreach (string path in paths)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch { all = false; }
        }
        return all;
    }

    /// <summary>复制/移动的重放与逆操作：把 sources 传输到 targets 的父目录，保留冲突策略生成唯一名。</summary>

    bool ReapplyTransfer(UndoAction action, bool move)
    {
        if (action.Before.Count == 0 || action.After.Count == 0) return false;
        var destinations = new List<string>();
        foreach (string target in action.After)
        {
            string? parent = Path.GetDirectoryName(target);
            if (string.IsNullOrEmpty(parent)) return false;
            destinations.Add(parent);
        }
        // 按父目录分组批量传输（Core Copy/Move 自带 " (2)" 后缀冲突策略）。
        bool all = true;
        foreach (var group in destinations.Select((parent, i) => (parent, i)).GroupBy(g => g.parent, StringComparer.OrdinalIgnoreCase))
        {
            string[] sources = group.Select(g => action.Before[g.i]).ToArray();
            FileOperations.Result result = move
                ? FileOperations.Move(sources, group.Key)
                : FileOperations.Copy(sources, group.Key);
            if (!result.AllSucceeded || result.Succeeded != sources.Length) all = false;
        }
        return all;
    }


    bool RedoCreate(UndoAction action)
    {
        bool all = true;
        foreach (string path in action.After)
        {
            string? parent = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(parent)) { all = false; continue; }
            string? made = action.Detail == "folder"
                ? FileOperations.CreateFolder(parent, Path.GetFileName(path))
                : FileOperations.CreateFile(parent, Path.GetFileName(path));
            if (made is null) all = false;
        }
        return all;
    }


    bool RedoDelete(UndoAction action)
    {
        // 永久删除不可重做；回收站重删后重新反查 shell 名并更新映射。
        if (action.Detail != "recycle") return false;
        if (!RecycleBin.MoveToRecycleBin(action.Before)) return false;
        string[] shellNames = RecycleBin.FindShellNamesByOriginal(action.Before);
        if (shellNames.Length == 0) return false;
        _undoRedo.ReplaceTopUndo(new UndoAction(UndoKind.Delete, action.Before, shellNames, "recycle"));
        return true;
    }


    void ToggleViewMode() => SetViewMode(_viewMode.Value switch { "list" => "grid", "grid" => "card", "card" => "timeline", _ => "list" });


    string ViewModeLabel => _viewMode.Value switch { "grid" => "网格", "card" => "卡片", "timeline" => "时间线", _ => "列表" };


    string GridItemClass(FileEntry entry) =>

        _selectedPaths.Value.Contains(entry.FullPath) ? "grid-item grid-item-selected" : "grid-item";


    string CardItemClass(FileEntry entry) =>

        _selectedPaths.Value.Contains(entry.FullPath) ? "card-item card-item-selected" : "card-item";


    string CardName(FileEntry entry) =>

        GetBool("ShowExtensions") || entry.IsDirectory ? entry.Name : Path.GetFileNameWithoutExtension(entry.Name);


    string CardMeta(FileEntry entry) =>

        entry.IsDirectory

            ? "文件夹 · " + entry.ModifiedText

            : SizeTextOf(entry) + " · " + entry.ModifiedText;

    // 卡片缩略图路径：复用 ThumbnailSource 的全部防御（大小上限/坏图 try-catch/有限缓存），
    // 只有确认能出图才返回路径给 <img>，否则渲染矢量图标，绝不因单张坏图击穿整页。

    string? CardThumbPath(FileEntry entry)
    {
        bool isImage = GetBool("ShowThumbnails") && !entry.IsDirectory &&
            entry.Extension is not null &&
            (".png".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".jpg".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".jpeg".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".gif".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".bmp".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".webp".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".ico".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase));
        return isImage && ThumbnailSource(entry) is not null ? entry.FullPath : null;
    }


    IEnumerable<FileEntry> VisibleGridEntries() =>

        _gridShowAll.Value ? _entries.Value : _entries.Value.Take(300);

    void ToggleProps()
    {
        bool opening = !_propsOpen.Value;
        if (opening)
        {
            FileEntry? entry = FindSelected();
            string target = entry?.FullPath ?? _path.Peek();
            _propsTargetPath = string.IsNullOrEmpty(_virtualFolder.Peek()) ? target : null;
            FileAttributesEditor.Flags? flags = _propsTargetPath is null ? null : FileAttributesEditor.Read(_propsTargetPath);
            _propsReadOnly.Value = flags?.ReadOnly ?? false;
            _propsHidden.Value = flags?.Hidden ?? false;
            ComputePropsDetails();
        }
        _propsOpen.Value = opening;
    }


    void ApplyProps()
    {
        if (string.IsNullOrEmpty(_propsTargetPath)) return;
        bool ok = FileAttributesEditor.Set(_propsTargetPath, _propsReadOnly.Value, _propsHidden.Value,
            allowProtectedSystem: GetBool("ShowProtectedSystemFiles"));
        _status.Value = ok ? "属性已应用：" + Path.GetFileName(_propsTargetPath!) : "属性应用失败";
        if (ok) Refresh();
    }
    // ---- 属性页扩展：详细信息 tab（创建时间 / SHA-256）----


    void SwitchPropsTab(string tab)
    {
        _propsTab.Value = tab;
        if (tab == "详细信息") ComputePropsDetails();
    }


    void ComputePropsDetails()
    {
        string? path = _propsTargetPath;
        if (string.IsNullOrEmpty(path))
        {
            _propsCreated.Value = "—";
            _propsAccessed.Value = "—";
            _propsContains.Value = "—";
            return;
        }
        // 只读文件元数据：极快，可同步。哈希绝不在这里算——大文件切 tab 会卡 UI。
        try { _propsCreated.Value = File.GetCreationTime(path).ToString("yyyy-MM-dd HH:mm:ss"); }
        catch { _propsCreated.Value = "—"; }
        try { _propsAccessed.Value = File.GetLastAccessTime(path).ToString("yyyy-MM-dd HH:mm:ss"); }
        catch { _propsAccessed.Value = "—"; }
        if (Directory.Exists(path))
        {
            try
            {
                int files = Directory.GetFiles(path).Length;
                int dirs = Directory.GetDirectories(path).Length;
                _propsContains.Value = files + " 个文件、" + dirs + " 个文件夹";
            }
            catch { _propsContains.Value = "—"; }
        }
        else _propsContains.Value = "—";
    }

    void RecomputePropsHash()
    {
        string? path = _propsTargetPath;
        if (string.IsNullOrEmpty(path)) { _propsHash.Value = "—"; return; }
        if (!File.Exists(path)) { _propsHash.Value = "文件夹（不计算哈希）"; return; }
        _propsHash.Value = "计算中…";
        string captured = path;
        _ = Task.Run(() =>
        {
            string hash = FileIntegrity.ComputeSha256(captured) ?? "无法读取文件";
            if (UiAlive) _propsHash.Value = hash;
        });
    }

    // ---- 批量重命名 ----


}