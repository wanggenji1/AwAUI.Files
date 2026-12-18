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
    void OpenPathInNewTab(string path)
    {
        string id = "tab-" + _tabSeq++;
        var tab = new FileTab(id, path);
        _tabs.Update(current => new List<FileTab>(current) { tab }.ToArray());
        _activeTabId.Value = id;
        _page.Value = "browse";
        CommitTabs();
        Navigate(path, allowReuse: false);
    }


    bool IsFavorite(string path)
    {
        foreach (string fav in _userFavorites.Peek())
            if (string.Equals(fav, path, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }


    void ToggleFavorite(string path, bool add)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var list = new List<string>(_userFavorites.Peek());
        int index = -1;
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i], path, StringComparison.OrdinalIgnoreCase)) { index = i; break; }
        if (add && index < 0) list.Add(path);
        else if (!add && index >= 0) list.RemoveAt(index);
        _userFavorites.Update(_ => list);
        _settings.FavoritePaths = new List<string>(list);
        PersistSettings();
        _status.Value = add ? "已加入收藏夹：" + path : "已从收藏夹移除：" + path;
    }


    void OpenSelected()
    {
        FileEntry? entry = FindSelected();
        if (entry is not null) OpenEntry(entry);
    }


    void ToggleFavoriteSelected()
    {
        FileEntry? entry = FindSelected();
        if (entry is null) return;
        bool isFav = _userFavorites.Peek().Any(p => string.Equals(p, entry.FullPath, StringComparison.OrdinalIgnoreCase));
        ToggleFavorite(entry.FullPath, !isFav);
    }


    void OpenInNewTab(FileEntry entry)
    {
        if (!entry.IsDirectory) return;
        string id = "tab-" + _tabSeq++;
        var tab = new FileTab(id, entry.FullPath);
        _tabs.Update(current => new List<FileTab>(current) { tab }.ToArray());
        _activeTabId.Value = id;
        Navigate(entry.FullPath);
    }


    void CopyRelativePath(FileEntry entry)
    {
        string relative = Path.GetRelativePath(_path.Peek(), entry.FullPath);
        FireAndForget(Root?.Input.Clipboard?.SetTextAsync(relative), "复制相对路径");
        _status.Value = "已复制相对路径：" + relative;
    }


    void CopySelectedRelativePath()
    {
        FileEntry? entry = SelectedEntryFromState();
        if (entry is null) { _status.Value = "请先选择一项"; return; }
        CopyRelativePath(entry);
    }


    void CopyFileName(FileEntry? entry)
    {
        if (entry is null) { _status.Value = "请先选择一项"; return; }
        FireAndForget(Root?.Input.Clipboard?.SetTextAsync(entry.Name), "复制文件名");
        _status.Value = "已复制文件名：" + entry.Name;
    }


    void OpenContainingFolderSelected()
    {
        FileEntry? entry = SelectedEntryFromState();
        if (entry is null) { _status.Value = "请先选择一项"; return; }
        OpenContainingFolder(entry);
    }


    void ToggleShowExtensions()
    {
        bool next = !GetBool("ShowExtensions");
        SetBool("ShowExtensions", next);
        _status.Value = next ? "已显示文件扩展名" : "已隐藏文件扩展名";
    }


    void SearchInFolder(FileEntry entry)
    {
        if (!entry.IsDirectory) return;
        _searchOpen.Value = true;
        _searchScope.Value = "当前文件夹";
        Navigate(entry.FullPath);
        _status.Value = "在文件夹中搜索：" + entry.Name;
    }


    void OpenContainingFolder(FileEntry entry)
    {
        // 与资源管理器「打开所在文件夹」语义一致：无论文件还是目录，都跳到它的父目录。
        string parent = Path.GetDirectoryName(entry.FullPath.TrimEnd('\\', '/')) ?? _path.Peek();
        Navigate(parent);
    }


    void SetViewMode(string mode)
    {
        _viewMode.Value = mode;
        RememberFolderView(mode);
    }


    string FolderViewKey(string path) => path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();


    void RememberFolderView(string mode)
    {
        if (!GetBool("RememberFolderView") || _page.Peek() != "browse") return;
        string path = _path.Peek();
        if (string.IsNullOrWhiteSpace(path)) return;
        _settings.FolderViews[FolderViewKey(path)] = mode;
        PersistSettings();
    }


    void ApplyFolderView(string path)
    {
        if (!GetBool("RememberFolderView") || _page.Peek() != "browse") return;
        _viewMode.Value = _settings.FolderViews.TryGetValue(FolderViewKey(path), out string? mode) && mode is "list" or "grid" or "card" or "timeline"
            ? mode
            : (_settings.DefaultView is "网格" or "平铺" ? "grid" : _settings.DefaultView is "卡片" ? "card" : _settings.DefaultView is "时间线" ? "timeline" : "list");
    }

    // 排序菜单/列头点击此前只改 State + Refresh，从不写回 AppSettings → 重启即丢，
    // 而设置页 Descending 开关是持久的，两处行为不一致。三个入口统一落盘。

    void PersistSort()
    {
        _settings.SortBy = SortLabel();
        _settings.Descending = _descending.Value;
        PersistSettings();
    }


    void SortBy(FileSortColumn column)
    {
        if (_sortColumn.Value == column) _descending.Value = !_descending.Value;
        else { _sortColumn.Value = column; _descending.Value = false; }
        _sortMenuOpen.Value = false;
        PersistSort();
        Refresh();
    }


    void ToggleSortMenu() => _sortMenuOpen.Value = !_sortMenuOpen.Value;


    void ToggleSortDirection()
    {
        _descending.Value = !_descending.Value;
        PersistSort();
        Refresh();
    }

    void SetSortDirection(bool descending)
    {
        if (_descending.Value == descending) return;
        _descending.Value = descending;
        PersistSort();
        Refresh();
    }


    void DuplicateTab(string id)
    {
        FileTab[] current = _tabs.Peek();
        int index = Array.FindIndex(current, t => t.Id == id);
        if (index < 0) return;
        FileTab source = current[index];
        string newId = "tab-" + _tabSeq++;
        var copy = new FileTab(newId, source.Path, isHome: source.IsHome, isSettings: source.IsSettings);
        _tabs.Update(_ =>
        {
            var list = new List<FileTab>(current);
            list.Insert(index + 1, copy);
            return list.ToArray();
        });
        _activeTabId.Value = newId;
        ApplyActivePath(copy.Path);
    }


    void CloseTabsOnSide(string id, bool left)
    {
        FileTab[] current = _tabs.Peek();
        int index = Array.FindIndex(current, t => t.Id == id);
        if (index < 0) return;
        var kept = new List<FileTab>();
        for (int i = 0; i < current.Length; i++)
        {
            bool remove = left ? i < index : i > index;
            if (!remove || current[i].Id == id) kept.Add(current[i]);
            else RememberClosedTab(current[i]);
        }
        if (kept.Count == current.Length) return;
        // 关闭左侧时被右键的标签是 kept[0]；旧公式用原 index 会选到不相干的靠后标签。
        // 关闭右侧时目标仍在原下标，Math.Min 夹到末项正确。
        int nextIndex = left ? 0 : Math.Min(index, kept.Count - 1);
        _tabs.Update(_ => kept.ToArray());
        if (kept.FindIndex(t => t.Id == _activeTabId.Peek()) < 0) SwitchTab(kept[nextIndex].Id);
    }


    void CloseOtherTabs(string id)
    {
        FileTab[] current = _tabs.Peek();
        // 右键菜单可能陈旧（目标已被别的动作关闭）：FindIndex=-1 时原逻辑会把 kept 置空，
        // 绕过 CloseTab 的 CloseLastTab 策略留下空标签栏。
        if (Array.FindIndex(current, t => t.Id == id) < 0) return;
        var kept = new List<FileTab>();
        foreach (FileTab tab in current)
        {
            if (tab.Id == id) kept.Add(tab);
            else RememberClosedTab(tab);
        }
        if (kept.Count == current.Length) return;
        _tabs.Update(_ => kept.ToArray());
        if (_activeTabId.Peek() != id) SwitchTab(id);
    }


    Node RenderFileRow(object? item) => BuildFileRow((FileEntry)item!, (entry, e) => SelectEntry(entry, e));


    Node BuildFileRow(FileEntry entry, Action<FileEntry, PointerEvent> onClick)
    {
        // 分组标题行：整行是一个不可点击的分组头，视觉上带图标与计数，不参与选择/右键。
        if (FileGrouping.IsHeader(entry))
        {
            return new Div
            {
                Class = "group-header",
                Children = new NodeList
                {
                    new Icon(LucideIcons.ChevronDown) { Size = "12px" },
                    new Div { Class = "group-header-name", Children = new NodeList { new global::AwAUI.UI.Text(entry.Name) } },
                },
            };
        }
        var children = new NodeList();
        int depth = entry.Depth;
        if (depth > 0)
        {
            children.Add(new Div { Class = "tree-indent", Children = new NodeList { new global::AwAUI.UI.Text(new string(' ', depth * 2)) } });
        }
        if (entry.Expandable)
        {
            children.Add(new Div
            {
                Class = "tree-caret file-tree-caret",
                Children = new NodeList { new Icon(entry.TreeExpanded ? LucideIcons.ChevronDown : LucideIcons.ChevronRight) { Size = "12px" } },
                OnClick = _ => ToggleFolderExpanded(entry),
            });
        }
        else
        {
            children.Add(new Div { Class = "tree-caret tree-caret-spacer" });
        }
        if (GetBool("CheckBoxes"))
        {
            bool checkedState = _selectedPaths.Value.Contains(entry.FullPath);
            children.Add(new Div
            {
                Class = checkedState ? "row-checkbox row-checkbox-on" : "row-checkbox",
                Children = checkedState
                    ? new NodeList { new Icon(LucideIcons.Check) { Size = "11px" } }
                    : new NodeList(),
                OnClick = _ => ToggleSelectionOnly(entry),
            });
        }
        bool thumb = GetBool("ShowThumbnails") && !entry.IsDirectory &&
            entry.Extension is not null &&
            (".png".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".jpg".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".jpeg".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".gif".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".bmp".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".webp".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase) ||
             ".ico".Equals(entry.Extension, StringComparison.OrdinalIgnoreCase));
        ImageSource? thumbSource = thumb ? ThumbnailSource(entry) : null;
        if (thumbSource is not null)
        {
            children.Add(new Image
            {
                Source = thumbSource,
                Width = 20f,
                Height = 20f,
                Class = "file-kind file-thumb",
                Alt = entry.Name,
            });
        }
        else
        {
            // 缩略图关闭/失败：优先用 Windows 原生 Shell 图标（含 SVN/Git 角标），无原生则回退矢量图标。
            // 绝不因单张坏图击穿整行——ShellIconProvider 与 ImageSource.FromBytes 失败都返回 null。
            children.Add(FileIcons.ForEntry(entry.FullPath, entry.Extension ?? "", entry.IsDirectory, 20f, "file-kind"));
        }
        foreach (FileColumn column in VisibleColumns())
        {
            string value = column.Sort == FileSortColumn.Size ? SizeTextOf(entry) : column.ValueOf(entry);
            if (column.Sort == FileSortColumn.Name && !GetBool("ShowExtensions") && !entry.IsDirectory)
            {
                value = Path.GetFileNameWithoutExtension(entry.Name);
            }
            children.Add(new Div
            {
                Class = column.RowClass,
                Children = new NodeList { new global::AwAUI.UI.Text(value) },
            });
        }
        string rowClass = "file-row";
        if (_selectedPaths.Value.Contains(entry.FullPath)) rowClass += " file-row-selected";
        var row = new Div
        {
            Class = rowClass,
            Children = children,
            OnClick = e => onClick(entry, e),
        };
        return new ContextMenu
        {
            Children = new NodeList { row },
            Items = EntryMenuItems(entry),
        };
    }


    void OpenEntry(FileEntry entry)
    {
        if (entry.IsDirectory) { Navigate(entry.FullPath); return; }
        RememberPath(entry.FullPath);
        RefreshRecentFiles();
        // new Uri(路径) 对含 #/%/空格的路径会同步抛 UriFormatException，沿 onkeydown 逃逸到原生层；
        // TryCreate 失败改为提示，启动 Task 用 FireAndForget 观察异常。
        if (!Uri.TryCreate(entry.FullPath, UriKind.Absolute, out Uri? uri))
        {
            ShowToast("无法打开：" + entry.FullPath, isError: true);
            return;
        }
        FireAndForget(Root?.Launcher?.LaunchUriAsync(uri), "打开失败");
    }


    void CopyPath(FileEntry? entry) => CopyTextToClipboard(entry?.FullPath ?? _path.Peek());


    void CopyTextToClipboard(string path)
    {
        string text = _settings.CopyPathStyle == "纯路径" ? path : "\"" + path + "\"";
        FireAndForget(Root?.Input.Clipboard?.SetTextAsync(text), "复制路径");
        _status.Value = "已复制路径：" + text;
    }


    void DeleteEntry(FileEntry entry)
    {
        // 「快速移到回收站」开启时跳过确认对话框（Delete 直达回收站）。
        if (GetBool("DeleteConfirmation") && !GetBool("QuickRecycle"))
        {
            OpenConfirm("delete", "确认删除", "确定要删除这 1 项吗？此操作会将项目移到回收站。", "删除", new[] { entry.FullPath });
            return;
        }
        DeleteEntryCore(entry, permanent: false);
    }


    void DeleteEntryPermanent(FileEntry entry) =>

        OpenConfirm("deletePermanent", "确认永久删除", "确定要永久删除“" + entry.Name + "”吗？此操作无法撤销。", "永久删除", new[] { entry.FullPath });


    void DeleteEntryCore(FileEntry entry, bool permanent)
    {
        try
        {
            bool recycled = !permanent && RecycleBin.IsSupported && RecycleBin.MoveToRecycleBin(new[] { entry.FullPath });
            if (!recycled)
            {
                if (entry.IsDirectory) Directory.Delete(entry.FullPath, recursive: true);
                else File.Delete(entry.FullPath);
            }
            // 永久删除不可撤销；回收站删除记录原路径，撤销时反查 Shell 项还原。
            if (recycled)
                RecordDeletionForUndo(new[] { entry.FullPath });
            string verb = recycled ? "已移到回收站：" : "已删除：";
            _status.Value = verb + entry.Name;
            // 单项删除后清掉残留的选中态，否则后续复制/剪切/状态栏计数仍基于已删项。
            _selectedPaths.Update(_ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            if (string.Equals(_selected.Peek(), entry.FullPath, StringComparison.OrdinalIgnoreCase)) _selected.Value = null;
            _anchorPath = null;
            ShowToast(_status.Value);
            Refresh();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _status.Value = "删除失败：" + exception.Message;
            ShowToast(_status.Value, isError: true);
        }
    }

    // ---- 文件操作撤销 / 重做 ----


}