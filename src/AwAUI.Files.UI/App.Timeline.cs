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
    sealed record TimelineGroup(string Key, string Label, List<FileEntry> Entries);


    IEnumerable<TimelineGroup> TimelineGroups()
    {
        var result = new List<TimelineGroup>();
        foreach (var group in _entries.Value.GroupBy(e => e.ModifiedText.Split(' ')[0]))
            result.Add(new TimelineGroup(group.Key, group.Key, group.Take(300).ToList()));
        return result;
    }


    static bool IsAltDown(KeyEvent e) => e.Modifiers.ToString().Contains("Alt", StringComparison.Ordinal);


    string DetailName => FindSelected()?.Name

        ?? (string.IsNullOrEmpty(_virtualFolder.Peek()) ? Path.GetFileName(_path.Peek().TrimEnd('\\', '/')) : _virtualFolder.Peek());


    string DetailFullPath => FindSelected()?.FullPath ?? _path.Value;


    AwAUI.Svg.SvgDocument DetailIcon

    {
        get
        {
            FileEntry? entry = FindSelected();
            return entry is null ? FileIcons.FolderIcon : FileIcons.For(entry.IsDirectory, entry.Extension ?? "");
        }
    }


    string DetailAttributes

    {
        get
        {
            FileEntry? entry = FindSelected();
            if (entry is null) return "—";
            try
            {
                FileAttributes attr = File.GetAttributes(entry.FullPath);
                var parts = new List<string>();
                if ((attr & FileAttributes.ReadOnly) != 0) parts.Add("只读");
                if ((attr & FileAttributes.Hidden) != 0) parts.Add("隐藏");
                if ((attr & FileAttributes.System) != 0) parts.Add("系统");
                return parts.Count == 0 ? "普通" : string.Join(" ", parts);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return "—";
            }
        }
    }


    void CreateNew(bool folder)
    {
        // 虚拟文件夹视图下 _path 是上次浏览的真实目录，新建会落到那里；阻止并提示。
        if (VirtualFolderService.IsVirtual(_virtualFolder.Peek()))
        {
            _status.Value = "虚拟文件夹视图不支持新建，请先打开一个真实目录";
            ShowToast("虚拟文件夹视图不支持新建", isError: true);
            return;
        }
        string parent = _path.Peek();
        if (!Directory.Exists(parent)) { _status.Value = "当前路径不存在，无法新建"; return; }
        string name = folder ? "新建文件夹" : "新建文本文档.txt";
        string? created = folder
            ? FileOperations.CreateFolder(parent, name)
            : FileOperations.CreateFile(parent, name);
        if (created is null) { _status.Value = "新建失败：名称冲突或路径不可写"; return; }
        _undoRedo.Push(new UndoAction(UndoKind.Create, Array.Empty<string>(), new[] { created }, folder ? "folder" : "file"));
        _renameTarget = created;
        _renameOriginalExtension = folder ? "" : Path.GetExtension(created);
        _renameText.Value = GetBool("ShowExtensions") || folder
            ? Path.GetFileName(created)
            : Path.GetFileNameWithoutExtension(created);
        _renameOpen.Value = true;
        _status.Value = "已新建：" + Path.GetFileName(created);
        InvalidateTreeCache(created);
        Refresh();
    }


    void OpenPathEditor()
    {
        _pathEditValue.Value = _path.Peek();
        _pathEditOpen.Value = true;
        UpdatePathSuggestions();
    }


    void ClosePathEditor()
    {
        _pathEditOpen.Value = false;
        _pathSuggestions.Update(_ => Array.Empty<string>());
    }


    void OnPathEditInput() => UpdatePathSuggestions();


    void UpdatePathSuggestions()
    {
        string value = _pathEditValue.Peek();
        var suggestions = new List<string>();
        if (!string.IsNullOrWhiteSpace(value))
        {
            try
            {
                string parent = Directory.Exists(value)
                    ? value
                    : (Path.GetDirectoryName(value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? value);
                if (Directory.Exists(parent))
                {
                    foreach (string dir in Directory.GetDirectories(parent))
                    {
                        suggestions.Add(dir);
                        if (suggestions.Count >= 12) break;
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                suggestions.Clear();
            }
        }
        _pathSuggestions.Update(_ => suggestions.ToArray());
    }


    void OnPathEditKeyDown(KeyEvent e)
    {
        e.StopPropagation();
        if (e.Key == "Enter")
        {
            string path = _pathEditValue.Value.Trim();
            // 空输入一律恢复原路径，不让地址栏变空（用户反馈：清空回车后整条路径消失）。
            if (path.Length == 0) { RestorePathEditor(); return; }
            // 地址栏支持 cmd / powershell / pwsh / terminal / 终端，直接在当前目录开终端。
            if (ExternalTools.IsTerminalCommand(path))
            {
                ClosePathEditor();
                OpenTerminalHere();
                return;
            }
            if (Directory.Exists(path)) { ClosePathEditor(); Navigate(path); }
            else
            {
                _status.Value = "路径不存在：" + path;
                ShowToast("路径不存在：" + path, isError: true);
                RestorePathEditor();
            }
            return;
        }
        if (e.Key == "Escape") { RestorePathEditor(); return; }
        if (e.Key == "Tab" && _pathSuggestions.Value.Length > 0)
        {
            _pathEditValue.Value = _pathSuggestions.Value[0];
            UpdatePathSuggestions();
        }
    }

    // 取消编辑：把输入框恢复到当前真实路径（而非留空），保持地址栏始终可读。

    void RestorePathEditor()
    {
        _pathEditValue.Value = _path.Peek();
        ClosePathEditor();
    }


    void AcceptSuggestion(string path)
    {
        _pathEditOpen.Value = false;
        _pathSuggestions.Update(_ => Array.Empty<string>());
        Navigate(path);
    }


    PaletteCommand[] AllPaletteCommands()
    {
        return new[]
        {
            new PaletteCommand("nav.home", "主页", "导航", LucideIcons.LayoutDashboard, OpenHome),
            new PaletteCommand("nav.back", "后退", "Alt+←", LucideIcons.ArrowLeft, GoBack),
            new PaletteCommand("nav.forward", "前进", "Alt+→", LucideIcons.ArrowRight, GoForward),
            new PaletteCommand("nav.up", "返回上级", "Backspace", UiIcons.ArrowUp, GoUp),
            new PaletteCommand("nav.refresh", "刷新", "F5", LucideIcons.RefreshCw, Refresh),
            new PaletteCommand("nav.newfolder", "新建文件夹", "Ctrl+Shift+N", UiIcons.FolderPlus, () => CreateNew(true)),
            new PaletteCommand("nav.newfile", "新建文本文档", "", UiIcons.FilePlus, () => CreateNew(false)),
            new PaletteCommand("nav.newtab", "新建标签页", "Ctrl+T", LucideIcons.Plus, AddTab),
            new PaletteCommand("nav.reopen", "重开已关闭标签", "Ctrl+Shift+T", UiIcons.Undo, ReopenClosedTab),
            new PaletteCommand("nav.opennewtab", "在新标签页中打开当前文件夹", "", UiIcons.FolderOpen, () => OpenPathInNewTab(_path.Peek())),
            new PaletteCommand("nav.opencontainer", "打开所在文件夹", "", UiIcons.FolderOpen, OpenContainingFolderSelected),
            new PaletteCommand("nav.sidebar", "切换侧栏", "", UiIcons.Sidebar, ToggleSidebar),
            new PaletteCommand("nav.path", "编辑地址栏", "Ctrl+L", UiIcons.Pencil, OpenPathEditor),
            new PaletteCommand("nav.goto", "前往文件夹", "Ctrl+G", UiIcons.FolderOpen, OpenGoto),
            new PaletteCommand("nav.search", "搜索", "Ctrl+F", LucideIcons.Search, OpenSearch),
            new PaletteCommand("nav.editext", "切换显示文件扩展名", "", UiIcons.Eye, ToggleShowExtensions),
            new PaletteCommand("edit.selectall", "全选", "Ctrl+A", LucideIcons.CircleCheck, SelectAll),
            new PaletteCommand("edit.selectinvert", "反选", "", LucideIcons.CircleCheck, InvertSelection),
            new PaletteCommand("edit.copy", "复制", "Ctrl+C", LucideIcons.Copy, () => CopySelection(null)),
            new PaletteCommand("edit.copyaspath", "复制路径", "", LucideIcons.Copy, () => CopyPath(SelectedEntryFromState())),
            new PaletteCommand("edit.copyfilename", "复制文件名", "", LucideIcons.Copy, () => CopyFileName(SelectedEntryFromState())),
            new PaletteCommand("edit.copypathrel", "复制相对路径", "", LucideIcons.Copy, CopySelectedRelativePath),
            new PaletteCommand("edit.cut", "剪切", "Ctrl+X", UiIcons.Scissors, () => CutSelection(null)),
            new PaletteCommand("edit.paste", "粘贴", "Ctrl+V", UiIcons.ClipboardPaste, PasteIntoCurrent),
            new PaletteCommand("edit.batchrename", "批量重命名", "前缀+连续编号", UiIcons.Pencil, BeginBatchRename),
            new PaletteCommand("edit.compress", "压缩为 ZIP", "", UiIcons.Archive, CompressSelection),
            new PaletteCommand("edit.undo", "撤销", "Ctrl+Z", UiIcons.Undo, Undo),
            new PaletteCommand("edit.redo", "重做", "Ctrl+Y", UiIcons.Redo, Redo),
            new PaletteCommand("edit.rename", "重命名", "F2", UiIcons.Pencil, () => BeginRename(SelectedEntryFromState())),
            new PaletteCommand("edit.delete", "删除（移到回收站）", "Delete", UiIcons.Trash, DeleteSelected),
            new PaletteCommand("edit.deleteperm", "永久删除", "Shift+Delete", UiIcons.Trash, DeleteSelectedPermanent),
            new PaletteCommand("edit.props", "属性", "Alt+Enter", LucideIcons.Info, ToggleProps),
            new PaletteCommand("tool.duplicates", "查找重复文件", "当前文件夹内按大小+SHA-256", UiIcons.Archive, OpenDuplicateFinder),
            new PaletteCommand("view.list", "详细信息视图", "", UiIcons.Layout, () => SetViewMode("list")),
            new PaletteCommand("view.grid", "网格视图", "", LucideIcons.LayoutDashboard, () => SetViewMode("grid")),
            new PaletteCommand("view.card", "卡片视图", "大缩略图与文件信息", LucideIcons.LayoutDashboard, () => SetViewMode("card")),
            new PaletteCommand("view.timeline", "时间线视图", "按修改日期分组的照片墙", LucideIcons.LayoutDashboard, () => SetViewMode("timeline")),
            new PaletteCommand("view.quicklook", "快速预览（空格）", "选中项浮层预览", UiIcons.Eye, ToggleQuickLook),
            new PaletteCommand("view.dual", "切换双栏", "", LucideIcons.PanelLeft, ToggleDualPane),
            new PaletteCommand("view.preview", "预览窗格", "Ctrl+P", UiIcons.Eye, TogglePreview),
            new PaletteCommand("view.hidden", "显示/隐藏隐藏文件", "", UiIcons.EyeOff, ToggleHidden),
            new PaletteCommand("view.favorite", "加入收藏夹", "", UiIcons.Star, () => ToggleFavorite(_path.Peek(), true)),
            new PaletteCommand("view.tag", "管理文件标签", "给选中项添加/移除标签", UiIcons.Tag, TagSelected),
            new PaletteCommand("view.tasks", "任务进度中心", "", LucideIcons.LoaderCircle, ToggleTaskCenter),
            new PaletteCommand("tool.shortcut", "创建快捷方式", "为当前选中项创建 .lnk", UiIcons.FilePlus, () => CreateShortcutFor(SelectedEntryFromState())),
            new PaletteCommand("tool.movetonewfolder", "移动到新文件夹…", "把选中项收进新文件夹", UiIcons.FolderPlus, MoveSelectionToNewFolder),
            new PaletteCommand("tool.admin", "以管理员身份运行", "仅可执行文件", UiIcons.ExternalLink, () => RunSelectedAsAdmin(SelectedEntryFromState())),
            new PaletteCommand("tool.openwith", "打开方式…", "选择程序打开文件", UiIcons.FolderOpen, () => OpenWithSelected(null)),
            new PaletteCommand("tool.terminal", "在此打开终端", "", UiIcons.Archive, OpenTerminalHere),
            new PaletteCommand("tool.newwindow", "新窗口", "在新窗口打开", UiIcons.FolderPlus, OpenNewWindow),
            new PaletteCommand("tool.settings", "打开设置", "", LucideIcons.Settings, OpenSettings),
            new PaletteCommand("tool.recycle", "回收站", "", UiIcons.Trash, OpenRecycle),
            new PaletteCommand("tool.clearbin", "清空回收站", "", UiIcons.Trash, RequestClearRecycleBin),
            new PaletteCommand("tool.staging", "暂存站", "", UiIcons.Archive, OpenStaging),
        };
    }


    PaletteCommand[] FilteredPaletteCommands()
    {
        string query = _paletteQuery.Peek().Trim();
        PaletteCommand[] all = AllPaletteCommands();
        if (query.Length == 0)
        {
            var ordered = new List<PaletteCommand>();
            if (GetBool("RememberCommands"))
            {
                string[] recent = _recentCommands.Peek();
                foreach (string id in recent)
                    foreach (PaletteCommand command in all)
                        if (command.Id == id) { ordered.Add(command); break; }
                foreach (PaletteCommand command in all)
                    if (Array.IndexOf(recent, command.Id) < 0)
                        ordered.Add(command);
            }
            else
            {
                ordered.AddRange(all);
            }
            var indexed = new PaletteCommand[ordered.Count];
            for (int i = 0; i < ordered.Count; i++) indexed[i] = ordered[i] with { Index = i };
            return indexed;
        }
        var matched = new List<PaletteCommand>();
        foreach (PaletteCommand command in all)
            if (command.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || command.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || command.Hint.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                matched.Add(command with { Index = matched.Count });
        return matched.ToArray();
    }


    void OpenPalette()
    {
        if (_paletteOpen.Value) { ClosePalette(); return; }
        _paletteQuery.Value = "";
        _paletteSelected.Value = 0;
        _paletteOpen.Value = true;
    }


    void ClosePalette() => _paletteOpen.Value = false;


    string PaletteItemClass(int index) =>

        index == _paletteSelected.Peek() ? "palette-item palette-item-active" : "palette-item";


    void OnPaletteInput(string value)
    {
        _paletteQuery.Value = value;
        _paletteSelected.Value = 0;
    }


    void MovePalette(int delta)
    {
        PaletteCommand[] commands = FilteredPaletteCommands();
        if (commands.Length == 0) { _paletteSelected.Value = 0; return; }
        int next = (_paletteSelected.Peek() + delta + commands.Length) % commands.Length;
        _paletteSelected.Value = next;
    }


    void RunPaletteCommand(PaletteCommand command)
    {
        ClosePalette();
        RememberCommand(command.Id);
        // 命令面板汇聚删除/粘贴/清空回收站等 ~35 个 Action，任一抛异常都会沿 onclick 逃逸到原生层。
        Safe(() => command.Run(), "命令 " + command.Title);
    }


    void RunSelectedPaletteCommand()
    {
        PaletteCommand[] commands = FilteredPaletteCommands();
        int index = _paletteSelected.Peek();
        if (commands.Length == 0 || index < 0 || index >= commands.Length) return;
        RunPaletteCommand(commands[index]);
    }


    void OnPaletteKeyDown(KeyEvent e)
    {
        e.StopPropagation();
        if (e.Key == "ArrowDown") { MovePalette(1); return; }
        if (e.Key == "ArrowUp") { MovePalette(-1); return; }
        if (e.Key == "Enter") { RunSelectedPaletteCommand(); return; }
        if (e.Key == "Escape") { ClosePalette(); return; }
    }


    void RememberCommand(string id)
    {
        if (!GetBool("RememberCommands")) return;
        var list = new List<string>(_recentCommands.Peek());
        list.Remove(id);
        list.Insert(0, id);
        if (list.Count > 8) list.RemoveRange(8, list.Count - 8);
        _recentCommands.Update(_ => list.ToArray());
        // 之前只写内存 State：开关持久化了但"最近命令"重启即空，命令面板最近优先形同虚设。
        _settings.RecentCommands = list;
        PersistSettings();
    }

    // ---- Toast 轻提示 ----

}