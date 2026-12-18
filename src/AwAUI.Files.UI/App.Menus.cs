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
    NodeList EntryMenuItems(FileEntry entry)
    {
        // 精简原则（用户反馈"没用的项太多"）：只保留高频且当前上下文可用的项；
        // 重复的"复制路径"收进一个子菜单；恒灰/恒无效的项直接不出现；收藏按当前状态只给一个可逆动作。
        var items = new NodeList
        {
            new MenuItem { Header = "打开", InputGesture = "Enter", OnClick = _ => OpenEntry(entry) },
        };
        if (entry.IsDirectory)
        {
            items.Add(new MenuItem { Header = "在新标签页中打开", OnClick = _ => OpenInNewTab(entry) });
            items.Add(new MenuItem { Header = "在新窗口中打开", OnClick = _ => OpenNewWindow() });
        }
        items.Add(new MenuItem { Header = "快速预览", InputGesture = "Space", OnClick = _ => OpenQuickLook(entry) });
        items.Add(new Separator());
        items.Add(new MenuItem { Header = "剪切", InputGesture = "Ctrl+X", OnClick = _ => CutSelection(entry) });
        items.Add(new MenuItem { Header = "复制", InputGesture = "Ctrl+C", OnClick = _ => CopySelection(entry) });
        items.Add(new MenuItem { Header = "粘贴到当前文件夹", InputGesture = "Ctrl+V", OnClick = _ => PasteIntoCurrent() });
        items.Add(new MenuItem
        {
            Header = "复制路径",
            Children = new NodeList
            {
                new MenuItem { Header = "完整路径", OnClick = _ => CopyPath(entry) },
                new MenuItem { Header = "相对路径", OnClick = _ => CopyRelativePath(entry) },
                new MenuItem { Header = "文件名", OnClick = _ => CopyTextToClipboard(entry.Name) },
            },
        });
        items.Add(new Separator());
        if (!entry.IsDirectory)
        {
            items.Add(new MenuItem { Header = "打开方式…", OnClick = _ => OpenWithSelected(entry) });
            if (ZipService.IsZip(entry.FullPath))
                items.Add(new MenuItem { Header = "解压到当前文件夹", OnClick = _ => ExtractZipSelected(entry) });
        }
        items.Add(new MenuItem { Header = "压缩为 ZIP", OnClick = _ => CompressSelection() });
        if (!entry.IsDirectory)
            items.Add(new MenuItem { Header = "在终端中打开所在文件夹", OnClick = _ => OpenTerminalHere() });
        items.Add(new Separator());
        items.Add(new MenuItem { Header = "重命名", InputGesture = "F2", OnClick = _ => BeginRename(entry) });
        items.Add(new MenuItem { Header = "删除（移到回收站）", InputGesture = "Delete", OnClick = _ => DeleteEntry(entry) });
        items.Add(new MenuItem { Header = "永久删除", OnClick = _ => DeleteEntryPermanent(entry) });
        items.Add(new Separator());
        // 跨栏操作只在真正双栏时给出（单栏时原本是恒灰项， user 反馈"难受"）。
        if (_dualPane.Peek())
            items.Add(new MenuItem { Header = "复制到右栏", OnClick = _ => TransferToPane(cut: false) });
        if (_dualPane.Peek())
            items.Add(new MenuItem { Header = "移动到右栏", OnClick = _ => TransferToPane(cut: true) });
        items.Add(new MenuItem
        {
            Header = "发送到",
            Children = new NodeList
            {
                new MenuItem { Header = "创建快捷方式 (.lnk)", OnClick = _ => CreateShortcutFor(entry) },
                new MenuItem { Header = "移动到新文件夹…", OnClick = _ => MoveSelectionToNewFolder() },
            },
        });
        if (!entry.IsDirectory && Path.GetExtension(entry.FullPath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            items.Add(new MenuItem { Header = "以管理员身份运行", OnClick = _ => RunSelectedAsAdmin(entry) });
        items.Add(new Separator());
        bool fav = IsFavorite(entry.FullPath);
        items.Add(new MenuItem { Header = fav ? "从收藏夹移除" : "加入收藏夹", OnClick = _ => ToggleFavorite(entry.FullPath, !fav) });
        items.Add(new MenuItem { Header = "管理标签…", OnClick = _ => TagSelected() });
        if (entry.IsDirectory)
            items.Add(new MenuItem { Header = "在文件夹中搜索", OnClick = _ => SearchInFolder(entry) });
        else
            items.Add(new MenuItem { Header = "打开所在文件夹", OnClick = _ => OpenContainingFolder(entry) });
        items.Add(new Separator());
        items.Add(new MenuItem
        {
            Header = "属性",
            InputGesture = "Alt+Enter",
            OnClick = _ => { _selected.Value = entry.FullPath; ToggleProps(); },
        });
        return items;
    }


    NodeList BlankMenuItems()
    {
        var items = new NodeList
        {
            new MenuItem
            {
                Header = "新建",
                Children = new NodeList
                {
                    new MenuItem { Header = "文件夹", InputGesture = "Ctrl+Shift+N", OnClick = _ => CreateNew(true) },
                    new MenuItem { Header = "文本文档", OnClick = _ => CreateNew(false) },
                },
            },
            new MenuItem { Header = "粘贴", InputGesture = "Ctrl+V", IsEnabled = _clipboard.Peek().Length > 0, OnClick = _ => PasteIntoCurrent() },
            new MenuItem { Header = "反选", OnClick = _ => InvertSelection() },
            new MenuItem { Header = "批量重命名", IsEnabled = _selectedPaths.Peek().Count > 0, OnClick = _ => BeginBatchRename() },
            new MenuItem { Header = "压缩选中项为 ZIP", OnClick = _ => CompressSelection() },
            new MenuItem { Header = "在此打开终端", OnClick = _ => OpenTerminalHere() },
            new MenuItem { Header = "新窗口", OnClick = _ => OpenNewWindow() },
            new MenuItem { Header = "查找重复文件", OnClick = _ => OpenDuplicateFinder() },
            new Separator(),
            new MenuItem
            {
                Header = "查看",
                Children = new NodeList
                {
                    new MenuItem { Header = "详细信息", IsRadio = true, IsChecked = _viewMode.Peek() == "list", OnClick = _ => SetViewMode("list") },
                    new MenuItem { Header = "网格", IsRadio = true, IsChecked = _viewMode.Peek() == "grid", OnClick = _ => SetViewMode("grid") },
                    new MenuItem { Header = "卡片", IsRadio = true, IsChecked = _viewMode.Peek() == "card", OnClick = _ => SetViewMode("card") },
                    new MenuItem { Header = "时间线（按日期）", IsRadio = true, IsChecked = _viewMode.Peek() == "timeline", OnClick = _ => SetViewMode("timeline") },
                },
            },
            new MenuItem
            {
                Header = "排序方式",
                Children = new NodeList
                {
                    new MenuItem { Header = "名称", IsRadio = true, IsChecked = _sortColumn.Peek() == FileSortColumn.Name, OnClick = _ => SortBy(FileSortColumn.Name) },
                    new MenuItem { Header = "修改日期", IsRadio = true, IsChecked = _sortColumn.Peek() == FileSortColumn.Modified, OnClick = _ => SortBy(FileSortColumn.Modified) },
                    new MenuItem { Header = "创建日期", IsRadio = true, IsChecked = _sortColumn.Peek() == FileSortColumn.Created, OnClick = _ => SortBy(FileSortColumn.Created) },
                    new MenuItem { Header = "类型", IsRadio = true, IsChecked = _sortColumn.Peek() == FileSortColumn.Type, OnClick = _ => SortBy(FileSortColumn.Type) },
                    new MenuItem { Header = "扩展名", IsRadio = true, IsChecked = _sortColumn.Peek() == FileSortColumn.Extension, OnClick = _ => SortBy(FileSortColumn.Extension) },
                    new MenuItem { Header = "大小", IsRadio = true, IsChecked = _sortColumn.Peek() == FileSortColumn.Size, OnClick = _ => SortBy(FileSortColumn.Size) },
                },
            },
            new MenuItem
            {
                Header = "分组依据",
                Children = new NodeList
                {
                    new MenuItem { Header = "不分组", IsRadio = true, IsChecked = _groupBy.Peek() == "无", OnClick = _ => SetGroupBy("无") },
                    new MenuItem { Header = "名称", IsRadio = true, IsChecked = _groupBy.Peek() == "名称", OnClick = _ => SetGroupBy("名称") },
                    new MenuItem { Header = "类型", IsRadio = true, IsChecked = _groupBy.Peek() == "类型", OnClick = _ => SetGroupBy("类型") },
                    new MenuItem { Header = "修改日期", IsRadio = true, IsChecked = _groupBy.Peek() == "修改日期", OnClick = _ => SetGroupBy("修改日期") },
                    new MenuItem { Header = "创建日期", IsRadio = true, IsChecked = _groupBy.Peek() == "创建日期", OnClick = _ => SetGroupBy("创建日期") },
                    new MenuItem { Header = "扩展名", IsRadio = true, IsChecked = _groupBy.Peek() == "扩展名", OnClick = _ => SetGroupBy("扩展名") },
                    new MenuItem { Header = "大小", IsRadio = true, IsChecked = _groupBy.Peek() == "大小", OnClick = _ => SetGroupBy("大小") },
                },
            },
            new MenuItem { Header = "刷新", InputGesture = "F5", OnClick = _ => Refresh() },
            new Separator(),
            new MenuItem { Header = "复制路径", OnClick = _ => CopyPath(null) },
            new MenuItem { Header = "在当前位置搜索", OnClick = _ => { _searchOpen.Value = true; _searchScope.Value = "当前文件夹"; } },
            new Separator(),
            new MenuItem
            {
                Header = IsFavorite(_path.Peek()) ? "从收藏夹移除" : "加入收藏夹",
                OnClick = _ => ToggleFavorite(_path.Peek(), !IsFavorite(_path.Peek())),
            },
            new MenuItem { Header = "属性", InputGesture = "Alt+Enter", OnClick = _ => ToggleProps() },
        };
        return items;
    }


    NodeList RecycleBinMenuItems()
    {
        int selected = _selectedPaths.Value.Count;
        return new NodeList
        {
            new MenuItem
            {
                Header = "还原选中项" + (selected > 0 ? "（" + selected + "）" : ""),
                IsEnabled = selected > 0,
                OnClick = _ => RestoreSelectedFromBin(),
            },
            new MenuItem { Header = "清空回收站", OnClick = _ => RequestClearRecycleBin() },
            new Separator(),
            new MenuItem { Header = "刷新", InputGesture = "F5", OnClick = _ => Refresh() },
        };
    }


    void RestoreSelectedFromBin()
    {
        string[] paths = _selectedPaths.Value.ToArray();
        if (paths.Length == 0) return;
        bool ok = RecycleBin.Restore(paths);
        ShowToast(ok ? "已还原 " + paths.Length + " 项" : "还原失败，可尝试手动拖出", isError: !ok);
        Refresh();
    }


    void ExecuteClearRecycleBin()
    {
        bool ok = RecycleBin.Clear();
        ShowToast(ok ? "回收站已清空" : "清空失败", isError: !ok);
        Refresh();
    }


    NodeList TabMenuItems(FileTab tab)
    {
        return new NodeList
        {
            new MenuItem { Header = "新建标签页", OnClick = _ => AddTab() },
            new MenuItem { Header = "重开已关闭标签页", InputGesture = "Ctrl+Shift+T", OnClick = _ => ReopenClosedTab() },
            new MenuItem { Header = "复制标签页", OnClick = _ => DuplicateTab(tab.Id) },
            new MenuItem { Header = tab.IsPinned ? "取消固定" : "固定标签页", OnClick = _ => TogglePinTab(tab.Id) },
            new MenuItem { Header = "重命名标签页…", OnClick = _ => RenameTab(tab.Id) },
            new Separator(),
            new MenuItem { Header = "关闭左侧标签页", OnClick = _ => CloseTabsOnSide(tab.Id, left: true) },
            new MenuItem { Header = "关闭右侧标签页", OnClick = _ => CloseTabsOnSide(tab.Id, left: false) },
            new MenuItem { Header = "关闭其他标签页", OnClick = _ => CloseOtherTabs(tab.Id) },
            new Separator(),
            new MenuItem { Header = "关闭标签页", OnClick = _ => CloseTab(tab.Id) },
        };
    }


    NodeList FavoriteMenuItems(string path)
    {
        return new NodeList
        {
            new MenuItem { Header = "打开", OnClick = _ => Navigate(path) },
            new MenuItem { Header = "在新标签页中打开", OnClick = _ => OpenPathInNewTab(path) },
            new Separator(),
            new MenuItem { Header = "复制路径", OnClick = _ => CopyTextToClipboard(path) },
            new MenuItem { Header = "重命名…", OnClick = _ => RenameFavorite(path) },
            new Separator(),
            new MenuItem { Header = "从收藏夹移除", OnClick = _ => ToggleFavorite(path, false) },
        };
    }


}