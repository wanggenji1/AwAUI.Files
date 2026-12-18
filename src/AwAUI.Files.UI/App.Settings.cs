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
    void OnSplitterDown(PointerEvent e)
    {
        e.CurrentTarget?.SetPointerCapture(e.PointerId);
        _splitterDragging = true;
        _splitterStartX = e.Position.X;
        _splitterStartWidth = _sidebarWidth.Value;
    }


    void OnSplitterMove(PointerEvent e)
    {
        if (!_splitterDragging) return;
        int width = (int)Math.Clamp(_splitterStartWidth + (e.Position.X - _splitterStartX), SidebarMinWidth, SidebarMaxWidth);
        if (width != _sidebarWidth.Value) _sidebarWidth.Value = width;
    }


    void OnSplitterUp(PointerEvent e)
    {
        if (!_splitterDragging) return;
        e.CurrentTarget?.ReleasePointerCapture(e.PointerId);
        _splitterDragging = false;
        if (_sidebarWidth.Value != (_settings.SidebarWidth is > 0 ? _settings.SidebarWidth : 232))
        {
            _settings.SidebarWidth = _sidebarWidth.Value;
            PersistSettings();
        }
    }


    void ToggleTreeNode(string path)
    {
        var set = new HashSet<string>(_treeExpanded.Value, StringComparer.OrdinalIgnoreCase);
        if (!set.Add(path)) set.Remove(path);
        else if (!_treeChildren.ContainsKey(path))
        {
            var children = new List<string>();
            try
            {
                foreach (string dir in Directory.GetDirectories(path))
                {
                    var info = new DirectoryInfo(dir);
                    // junction/符号链接可能成环，展开会无限递归（Core FileOperations 已拒绝 reparse，这里同步）。
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if ((info.Attributes & FileAttributes.Hidden) != 0 && !_showHidden.Peek()) continue;
                    children.Add(dir);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            children.Sort(CompareTreeNatural);
            _treeChildren[path] = children.ToArray();
        }
        _treeExpanded.Update(_ => set);
    }

    // 「树跟随当前文件夹」：展开到 path 的所有祖先并按需加载子目录，让当前文件夹在树上可见。

    void FollowTreeTo(string path)
    {
        if (!GetBool("TreeFollowFolder") || string.IsNullOrWhiteSpace(path)) return;
        string[] ancestors = SettingBehaviors.TreeAncestorsOf(path);
        if (ancestors.Length == 0) return;
        var expanded = new HashSet<string>(_treeExpanded.Value, StringComparer.OrdinalIgnoreCase);
        foreach (string dir in ancestors)
        {
            expanded.Add(dir);
            if (_treeChildren.ContainsKey(dir)) continue;
            try
            {
                var children = new List<string>();
                foreach (string child in Directory.GetDirectories(dir))
                {
                    var info = new DirectoryInfo(child);
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if ((info.Attributes & FileAttributes.Hidden) != 0 && !_showHidden.Peek()) continue;
                    children.Add(child);
                }
                children.Sort(CompareTreeNatural);
                _treeChildren[dir] = children.ToArray();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        _treeExpanded.Update(_ => expanded);
    }


    static int CompareTreeNatural(string x, string y)
    {
        string lx = LeafName(x), ly = LeafName(y);
        int i = 0, j = 0;
        while (i < lx.Length && j < ly.Length)
        {
            if (char.IsDigit(lx[i]) && char.IsDigit(ly[j]))
            {
                int a = i, b = j;
                while (a < lx.Length && char.IsDigit(lx[a])) a++;
                while (b < ly.Length && char.IsDigit(ly[b])) b++;
                if (int.TryParse(lx.Substring(i, a - i), out int nx) && int.TryParse(ly.Substring(j, b - j), out int ny) && nx != ny)
                    return nx.CompareTo(ny);
                i = a; j = b;
            }
            else
            {
                int cmp = char.ToUpperInvariant(lx[i]).CompareTo(char.ToUpperInvariant(ly[j]));
                if (cmp != 0) return cmp;
                i++; j++;
            }
        }
        return lx.Length.CompareTo(ly.Length);
    }


    SideTreeNode[] TreeRoots()
    {
        var roots = new List<SideTreeNode>();
        string home = DirectoryScanner.GetInitialPath();
        if (Directory.Exists(home))
            roots.Add(new SideTreeNode(home, LeafName(home), 0, "folder", "", TreeIsExpanded(home)));
        foreach (var drive in _drives)
            roots.Add(new SideTreeNode(drive.Name, drive.Label, 0, "drive", drive.AvailableText, TreeIsExpanded(drive.Name)));
        return roots.ToArray();
    }


    SideTreeNode[] TreeChildren(string path)
    {
        if (!_treeChildren.TryGetValue(path, out string[]? dirs)) return Array.Empty<SideTreeNode>();
        int depth = TreeDepthOf(path) + 1;
        var result = new List<SideTreeNode>();
        foreach (string dir in dirs)
            result.Add(new SideTreeNode(dir, LeafName(dir), depth, "folder", "", TreeIsExpanded(dir)));
        return result.ToArray();
    }


    int TreeDepthOf(string path)
    {
        foreach (var root in TreeRoots())
        {
            if (string.Equals(root.Path, path, StringComparison.OrdinalIgnoreCase)) return 0;
            int d = TreeDepthIn(root.Path, path, 1);
            if (d >= 0) return d;
        }
        return 0;
    }


    int TreeDepthIn(string parent, string target, int depth)
    {
        if (!_treeChildren.TryGetValue(parent, out string[]? dirs)) return -1;
        foreach (string dir in dirs)
        {
            if (string.Equals(dir, target, StringComparison.OrdinalIgnoreCase)) return depth;
            int d = TreeDepthIn(dir, target, depth + 1);
            if (d >= 0) return d;
        }
        return -1;
    }


    SideTreeNode[] TreeVisibleRows()
    {
        var rows = new List<SideTreeNode>();
        foreach (var root in TreeRoots())
        {
            rows.Add(root);
            if (root.Expanded) AppendTreeRows(rows, root.Path, root.Depth + 1);
        }
        return rows.ToArray();
    }


    void AppendTreeRows(List<SideTreeNode> rows, string parent, int depth)
    {
        if (!_treeChildren.TryGetValue(parent, out string[]? dirs)) return;
        foreach (string dir in dirs)
        {
            var node = new SideTreeNode(dir, LeafName(dir), depth, "folder", "", TreeIsExpanded(dir));
            rows.Add(node);
            if (node.Expanded) AppendTreeRows(rows, dir, depth + 1);
        }
    }


    void TreeNodeClick(SideTreeNode node)
    {
        // 单击盘/文件夹＝在右侧新建标签打开它；展开/折叠只由角标负责（角标点击已 StopPropagation）。
        // 这符合用户预期：树节点是"打开位置"的入口，不是"展开树枝"的开关。
        OpenPathInNewTab(node.Path);
    }


    double DrivePercent(string name)
    {
        foreach (var drive in _drives)
            if (string.Equals(drive.Name, name, StringComparison.OrdinalIgnoreCase)) return drive.UsedPercent;
        return 0;
    }


    SvgDocument TreeCaretIcon(SideTreeNode node) => node.Expanded ? LucideIcons.ChevronDown : LucideIcons.ChevronRight;


    string TreeIndentClass(SideTreeNode node) => "tree-depth-" + Math.Min(node.Depth, 8);


    string TreeRowClass(SideTreeNode node)
    {
        string active = string.Equals(node.Path, _path.Peek(), StringComparison.OrdinalIgnoreCase)
            && _page.Peek() == "browse" ? " tree-row-active" : "";
        return "tree-row " + TreeIndentClass(node) + active;
    }


    void OpenDrive(string name)
    {
        _page.Value = "browse";
        Navigate(name);
    }


    void OpenFavorite(string label)
    {
        // 收藏夹/主页里的快速位置（视频/照片/文档等）一律在新标签页打开，不覆盖当前正在看的目录。
        string? path = null;
        foreach (var place in DirectoryScanner.GetQuickPlaces())
        {
            if (string.Equals(label, place.Label, StringComparison.Ordinal)) { path = place.Path; break; }
        }
        // 标签与系统目录名不一致时按目录末段兜底（下载/图片/音乐/视频等）。
        path ??= label switch
        {
            "下载" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            "文档" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "图片" => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "音乐" => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            "视频" => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            "桌面" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            _ => null,
        };
        if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) OpenPathInNewTab(path);
        else OpenBrowse();
    }


    void OpenRecycle()
    {
        // 进入回收站前清掉搜索/过滤，避免上一次的关键词或标签过滤把回收站条目全滤掉 = "打不开空白"。
        _search.Value = "";
        _searchScope.Value = "当前文件夹";
        _filterType.Value = SearchFilters.Any;
        _filterSize.Value = SearchFilters.Any;
        _filterDate.Value = SearchFilters.Any;
        _tagFilter.Value = "";
        _virtualFolder.Value = "回收站";
        _page.Value = "browse";
        Refresh();
    }


    void OpenStaging()
    {
        _virtualFolder.Value = "暂存站";
        _page.Value = "browse";
        Refresh();
    }


    void SelectScope(string scope)
    {
        _searchScope.Value = scope;
        if (_search.Peek().Trim().Length > 0) Refresh();
    }


    string ScopeClass(string scope) => scope == _searchScope.Value ? "chip chip-active" : "chip";


    static readonly (string Value, string Label)[] _typeChoices =

    [

        (SearchFilters.Any, "任意类型"), ("folder", "文件夹"), ("document", "文档"),

        ("image", "图片"), ("audio", "音频"), ("video", "视频"),

        ("archive", "压缩包"), ("code", "代码"), ("app", "应用程序"),

    ];

    static readonly (string Value, string Label)[] _sizeChoices =

    [

        (SearchFilters.Any, "任意大小"), ("gt1mb", "大于 1 MB"), ("gt100mb", "大于 100 MB"),

        ("gt1gb", "大于 1 GB"), ("empty", "空文件"),

    ];

    static readonly (string Value, string Label)[] _dateChoices =

    [

        (SearchFilters.Any, "任意时间"), ("today", "今天"), ("week", "最近 7 天"),

        ("month", "最近 1 个月"), ("year", "最近 1 年"),

    ];


    static (string Value, string Label)[] TypeFilterOptions() => _typeChoices;

    static (string Value, string Label)[] SizeFilterOptions() => _sizeChoices;

    static (string Value, string Label)[] DateFilterOptions() => _dateChoices;


    string CurrentFilter(string kind) => kind switch

    {
        "type" => _filterType.Peek(),
        "size" => _filterSize.Peek(),
        "date" => _filterDate.Peek(),
        _ => SearchFilters.Any,
    };


    string FilterLabel(string kind)
    {
        var choices = kind switch { "type" => _typeChoices, "size" => _sizeChoices, "date" => _dateChoices, _ => _typeChoices };
        string current = CurrentFilter(kind);
        foreach (var choice in choices)
            if (choice.Value == current)
                return current == SearchFilters.Any ? choice.Label : kind switch
                {
                    "type" => "类型: " + choice.Label,
                    "size" => "大小: " + choice.Label,
                    "date" => "日期: " + choice.Label,
                    _ => choice.Label,
                };
        return kind switch { "type" => "类型", "size" => "大小", "date" => "修改日期", _ => kind };
    }


    string FilterChipClass(string kind) =>

        (CurrentFilter(kind) == SearchFilters.Any ? "filter-chip" : "filter-chip filter-chip-active")

        + (_openFilter.Peek() == kind ? " filter-chip-open" : "");


    string FilterOptionClass(string kind, string value) =>

        CurrentFilter(kind) == value ? "filter-option filter-option-active" : "filter-option";


    void ToggleFilterMenu(string kind) => _openFilter.Value = _openFilter.Peek() == kind ? "" : kind;


    void SetFilter(string kind, string value)
    {
        switch (kind)
        {
            case "type": _filterType.Value = value; break;
            case "size": _filterSize.Value = value; break;
            case "date": _filterDate.Value = value; break;
        }
        _openFilter.Value = "";
        Refresh();
    }


    bool HasAnyFilter() =>

        _filterType.Peek() != SearchFilters.Any || _filterSize.Peek() != SearchFilters.Any || _filterDate.Peek() != SearchFilters.Any;


    void ClearFilters()
    {
        _filterType.Value = SearchFilters.Any;
        _filterSize.Value = SearchFilters.Any;
        _filterDate.Value = SearchFilters.Any;
        _openFilter.Value = "";
        Refresh();
    }


    void RememberSearch(string term)
    {
        if (string.IsNullOrWhiteSpace(term)) return;
        // 「记住搜索过的文件夹」：搜索时一并记录当前所在目录（独立于搜索词历史）。
        if (GetBool("RememberFolders") && !VirtualFolderService.IsVirtual(_virtualFolder.Peek()))
        {
            string folder = _path.Peek();
            if (!string.IsNullOrWhiteSpace(folder))
            {
                var folders = new List<string>(_settings.SearchFolders);
                folders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
                folders.Insert(0, folder);
                if (folders.Count > 10) folders.RemoveRange(10, folders.Count - 10);
                _settings.SearchFolders = folders;
                _searchFolders.Update(_ => folders.ToArray());
            }
        }
        if (!GetBool("SearchHistory")) { PersistSettings(); return; }
        var list = new List<string>(_settings.SearchQueries);
        list.RemoveAll(q => string.Equals(q, term, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, term);
        if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
        _settings.SearchQueries = list;
        _searchHistory.Update(_ => list.ToArray());
        PersistSettings();
    }


    void UseSearchFolder(string folder) => Navigate(folder);


    void ClearSearchFolders()
    {
        _settings.SearchFolders = new List<string>();
        _searchFolders.Update(_ => Array.Empty<string>());
        PersistSettings();
        _status.Value = "已清除搜索过的文件夹";
    }


    void UseHistory(string term)
    {
        // 点击历史只"填入"搜索框并聚焦，不立即执行搜索：用户常要在旧词上改一改再搜，
        // 原来的"点一下就搜 + 置顶"既打断输入又悄悄改变历史顺序。按 Enter 才真正搜索。
        _search.Value = term;
        _searchOpen.Value = true;
        _status.Value = "已填入「" + term + "」，按 Enter 搜索（可先修改）";
        _searchInputRef.Current?.Focus();
    }


    void ClearHistory()
    {
        _settings.SearchQueries = new List<string>();
        _searchHistory.Update(_ => Array.Empty<string>());
        PersistSettings();
        _status.Value = "已清除搜索历史";
    }

    // 「标签位置」：标题栏 / 顶部 / 侧栏。返回稳定的 CSS key 与断言行数据。

    string TabPosition() => SettingBehaviors.NormalizeTabPosition(GetSettingText("TabPosition", "顶部"));

    string TabPositionKey() => SettingBehaviors.TabPositionCssKey(TabPosition());

    bool TabsAt(string where) => TabPositionKey() == where;


    string TabClass(FileTab tab) => tab.Id == _activeTabId.Value ? "tab tab-active" : "tab";


    SvgDocument TabIcon(FileTab tab) => tab.IsSettings

        ? LucideIcons.Settings

        : (tab.IsHome ? LucideIcons.LayoutDashboard : LucideIcons.Folder);


    string SettingsNavClass(string category) =>

        category == _settingCategory.Value ? "settings-nav-item settings-nav-active" : "settings-nav-item";


    void SelectCategory(string category) => _settingCategory.Value = category;


    sealed record SettingItem(string Key, string Title, string Kind, string? Hint = null, string[]? Options = null, bool Unsupported = false, string? ActionLabel = null);

    sealed record SettingGroup(string Title, SettingItem[] Items);


    static SettingItem Toggle(string key, string title, string? hint = null, bool unsupported = false) => new(key, title, "toggle", hint, null, unsupported);

    static SettingItem Combo(string key, string title, params string[] options) => new(key, title, "combo", null, options);

    static SettingItem ComboUnsupported(string key, string title, params string[] options) => new(key, title, "combo", null, options, true);

    static SettingItem Note(string title, string? hint = null) => new("note:" + title, title, "note", hint);

    static SettingItem Action(string key, string title, string actionLabel, string? hint = null) => new(key, title, "action", hint, null, false, actionLabel);


    SettingGroup[] GroupsFor(string category) => category switch

    {
        "常规" => new[]
        {
            new SettingGroup("语言与启动", new[]
            {
                Combo("Language", "语言", "跟随系统", "简体中文", "English"),
                Toggle("StartWithWindows", "开机启动", "登录 Windows 后自动启动本程序"),
                Toggle("ShowTrayIcon", "在通知区域显示图标", "关闭窗口后可从托盘重新呼出"),
                Toggle("RunInBackground", "关闭窗口后继续后台运行", "关闭窗口隐藏到托盘，从托盘退出才真正结束"),
            }),
            new SettingGroup("设置数据", new[]
            {
                Action("BackupSettings", "备份设置", "备份到文件", "把当前全部偏好导出为 JSON 文件，可随时还原"),
                Action("ImportSettings", "导入设置", "从文件还原", "从备份的 JSON 文件还原全部偏好"),
                Action("ResetAllSettings", "重置全部设置", "重置为默认值", "清空收藏夹、搜索历史与地址历史，恢复首次启动状态"),
            }),
        },
        "外观" => new[]
        {
            new SettingGroup("颜色", new[]
            {
                Combo("Theme", "主题", "跟随系统", "浅色", "深色"),
                Combo("AccentColor", "强调色", "蓝色", "橙色", "紫色", "绿色"),
                Combo("BackgroundMaterial", "背景材质", "Mica", "Mica Alt", "Acrylic", "自动", "无"),
                Combo("BackgroundTint", "背景色调", "无", "浅色", "深色", "跟随强调色"),
            }),
            new SettingGroup("字体与布局", new[]
            {
                Combo("Font", "字体", "系统默认", "Segoe UI", "微软雅黑", "Consolas"),
                Combo("UiScale", "界面缩放", "100%", "125%", "150%"),
                Combo("ListDensity", "列表密度", "紧凑", "标准", "宽松"),
                Combo("IconSize", "图标尺寸（网格/卡片）", "小", "中", "大", "超大"),
                Combo("SystemStyle", "系统风格", "Windows", "macOS", "Linux"),
            }),
        },
        "浏览" => new[]
        {
            new SettingGroup("显示", new[]
            {
                Toggle("ShowHiddenFiles", "显示隐藏项"),
                Toggle("HideDotFiles", "隐藏点文件"),
                Toggle("ShowProtectedSystemFiles", "显示受保护的系统文件"),
                Toggle("ShowExtensions", "显示已知文件扩展名"),
                Toggle("ShowThumbnails", "显示缩略图"),
                Toggle("ShowFolderSizes", "计算文件夹大小"),
            }),
            new SettingGroup("点击", new[]
            {
                Toggle("SingleClickOpen", "单击打开"),
                Toggle("HoverSelect", "悬停选中"),
                Toggle("CheckBoxes", "选择时显示复选框"),
                Toggle("PreviewPane", "显示预览窗格"),
            }),
            new SettingGroup("查看和排序", new[]
            {
                Combo("DefaultView", "默认视图", "详细信息", "列表", "网格", "平铺", "卡片", "时间线"),
                Combo("SortBy", "排序依据", "名称", "修改日期", "类型", "大小"),
                Toggle("Descending", "降序"),
                Combo("FolderFirst", "文件夹位置", "靠前", "靠后", "不区分"),
                Toggle("RememberFolderView", "记住每个文件夹的视图", "按文件夹分别记住列表/网格视图"),
            }),
            new SettingGroup("详细信息", new[]
            {
                Combo("DateFormat", "日期格式", "短日期", "长日期", "相对时间"),
                Toggle("BinaryUnits", "使用二进制单位 (KiB / MiB)"),
            }),
        },
        "标签页和窗口" => new[]
        {
            new SettingGroup("标签页", new[]
            {
                Combo("TabPosition", "标签位置", "顶部", "标题栏", "侧栏"),
                Toggle("OneTabPerFolder", "一个文件夹只开一个标签"),
                Combo("CloseLastTab", "关闭最后一个标签时", "关闭窗口", "转到主页", "什么都不做"),
            }),
            new SettingGroup("窗口", new[]
            {
                Combo("NewWindowTarget", "新窗口打开到", "主页", "当前文件夹", "上一个文件夹"),
                Toggle("SingleWindow", "单窗口模式", "开启后「新窗口」命令不可用，仅用标签页"),
            }),
        },
        "侧栏和主页" => new[]
        {
            new SettingGroup("侧栏", new[]
            {
                Toggle("SidebarHoverExpand", "侧栏悬停展开", "开启后侧栏默认收窄，鼠标移入展开，移出自动收起"),
                Toggle("TreeFollowFolder", "树跟随当前文件夹", "导航后自动展开左侧树到当前文件夹"),
                Toggle("RecycleBinPinned", "回收站固定在侧栏"),
            }),
            new SettingGroup("主页", new[] { Toggle("HomeShowRecent", "主页显示最近文件") }),
        },
        "文件操作" => new[]
        {
            new SettingGroup("复制", new[]
            {
                Combo("SameDiskCopyMode", "同盘默认动作", "资源管理器风格", "总是复制", "总是移动"),
                Toggle("QuickCopy", "快速复制", "开启后复制不显示逐项进度，仅在任务中心汇总"),
                Toggle("QueueSameDisk", "同盘操作排队", "同一磁盘的多个文件操作依次执行，避免争抢 IO"),
                Toggle("VerifyCopy", "复制后校验", "复制完成后逐项比对源与目标内容，不一致记为失败"),
            }),
            new SettingGroup("删除", new[]
            {
                Toggle("QuickRecycle", "快速移到回收站", "开启后 Delete 直接移入回收站，跳过确认对话框"),
                Toggle("DeleteConfirmation", "删除前确认"),
                Toggle("WarnExtensionChange", "扩展名更改时警告", "重命名若改变文件类型（扩展名）先弹出确认"),
            }),
        },
        "搜索" => new[]
        {
            new SettingGroup("搜索", new[]
            {
                Toggle("IndexWarmup", "启动时预建搜索索引", "开启后后台为常用目录建索引，首次搜索即可秒响应；关闭则退回首次搜索时才建"),
                Toggle("PreferGpu", "使用 GPU 加速渲染", "默认关闭：软件渲染内存占用低得多（实测私有内存 66MB vs 243MB），启动更快；开启后需重启，显卡驱动会分配额外显存"),
                Toggle("WholeComputerSearch", "启用整电脑搜索", "关闭后搜索范围不提供「整台电脑」选项"),
                Combo("DefaultSearchScope", "默认搜索范围", "此文件夹", "包含子文件夹", "整台电脑"),
                Toggle("SearchHistory", "保存搜索历史"),
                Toggle("RememberFolders", "记住搜索过的文件夹", "保存每次搜索所在目录，搜索框可快速切换"),
                Toggle("RememberCommands", "记住搜索命令"),
            }),
        },
        "右键菜单" => new[]
        {
            new SettingGroup("菜单", new[]
            {
                Toggle("ExpandMoreOptions", "展开“更多选项”"),
                Combo("CopyPathStyle", "复制路径样式", "带引号", "纯路径"),
            }),
        },
        "快捷键" => new[]
        {
            new SettingGroup("可编辑快捷键（点击键位后按键，Esc 取消）", ShortcutCatalog.Commands
                .Select(c => new SettingItem(c.Id, c.Label, "shortcut")).ToArray()),
            new SettingGroup("说明", new[]
            {
                Note("方向键 / Enter / Esc / Backspace / Delete 为固定导航键，不开放编辑"),
                Note("点击键位进入捕获，按 Esc 取消；与现有命令冲突的键位不会保存"),
            }),
        },
        "集成" => new[]
        {
            new SettingGroup("系统", new[]
            {
                Toggle("IntegrateWithShell", "用本程序打开文件夹", "在文件夹右键菜单加入「用 AwAUI.Files 打开」"),
                Toggle("ReplaceWinE", "Win+E 也打开本程序", "接管系统 Win+E（关闭时自动还原原关联）"),
                Toggle("StartMenuEntry", "添加开始菜单项", "在开始菜单创建本程序快捷方式"),
            }),
        },
        "关于" => new[]
        {
            new SettingGroup("关于", new[]
            {
                Note("AwAUI.Files — 基于 AwAUI 的文件管理器"),
                Note("AwAUI 0.2.22 · net11.0"),
                Action("CheckForUpdates", "检查更新", "立即检查", "当前为本地离线构建，检查结果会明确反馈"),
            }),
        },
        _ => Array.Empty<SettingGroup>(),
    };

    // 搜索时跨全部分类过滤，组标题带分类名，避免用户不知道匹配项来自哪里。

    SettingGroup[] FilteredSettingGroups()
    {
        string query = _settingQuery.Value?.Trim() ?? "";
        if (query.Length == 0) return GroupsFor(_settingCategory.Value);

        var groups = new List<SettingGroup>();
        foreach (string category in _settingCategories)
        {
            foreach (SettingGroup group in GroupsFor(category))
            {
                SettingItem[] matched = group.Items
                    .Where(item => AwAUI.Files.Core.Services.SettingsSearch.Matches(query, item.Title, item.Key, item.Hint))
                    .ToArray();
                if (matched.Length > 0)
                    groups.Add(new SettingGroup(category + " · " + group.Title, matched));
            }
        }
        return groups.ToArray();
    }


    SvgDocument CategoryIcon(string category) => category switch

    {
        "常规" => UiIcons.Sliders,
        "外观" => UiIcons.Palette,
        "浏览" => LucideIcons.Folder,
        "标签页和窗口" => UiIcons.Tabs,
        "侧栏和主页" => UiIcons.Sidebar,
        "文件操作" => LucideIcons.Copy,
        "搜索" => LucideIcons.Search,
        "右键菜单" => UiIcons.Menu,
        "快捷键" => UiIcons.Keyboard,
        "集成" => UiIcons.Plug,
        "关于" => LucideIcons.Info,
        _ => LucideIcons.Settings,
    };


    string UnsupportedValueText(SettingItem item)
    {
        if (item.Kind == "toggle") return GetBool(item.Key) ? "已开启" : "已关闭";
        string current = GetSettingText(item.Key, item.Options is { Length: > 0 } ? item.Options[0] : "");
        return string.IsNullOrEmpty(current) ? "—" : current;
    }


    void RunSettingAction(string key)
    {
        if (key == "ResetAllSettings") ResetAllSettings();
        else if (key == "BackupSettings") BackupSettings();
        else if (key == "ImportSettings") ImportSettings();
        else if (key == "CheckForUpdates") CheckForUpdates();
    }


    void ResetAllSettings()
    {
        _settings.ResetToDefaults();
        PersistSettings();
        ApplyLoadedSettings();
        _settingsRevision.Value++;
        _searchHistory.Update(_ => _settings.SearchQueries.ToArray());
        _userFavorites.Update(_ => new List<string>(_settings.FavoritePaths));
        RefreshRecentFiles();
        Refresh();
        RefreshRight();
        ShowToast("已重置全部设置");
    }

    // 外观设置 → 根 class，由 CSS 真实改变配色/缩放/密度。

    string RootClass()
    {
        _ = _settingsRevision.Value; // 订阅：设置变更时强制重建根 class
        string theme = GetSettingText("Theme", "跟随系统");
        string accent = GetSettingText("AccentColor", "蓝色");
        string scale = GetSettingText("UiScale", "100%");
        string density = GetSettingText("ListDensity", "标准");
        string font = GetSettingText("Font", "系统默认");
        string systemStyle = GetSettingText("SystemStyle", "macOS");
        string cls = "root";
        cls += theme switch { "浅色" => " theme-light", "深色" => " theme-dark", _ => " theme-system" };
        cls += accent switch { "橙色" => " accent-orange", "紫色" => " accent-purple", "绿色" => " accent-green", _ => " accent-blue" };
        cls += scale switch { "125%" => " scale-125", "150%" => " scale-150", _ => " scale-100" };
        cls += density switch { "紧凑" => " density-compact", "宽松" => " density-relaxed", _ => " density-standard" };
        cls += font switch { "Segoe UI" => " font-segoe", "微软雅黑" => " font-yahei", "Consolas" => " font-consolas", _ => " font-default" };
        cls += " lang-" + UiLocalization.EffectiveLanguage(GetSettingText("Language", "跟随系统"));
        cls += systemStyle switch { "Windows" => " style-windows", "Linux" => " style-linux", _ => " style-macos" };
        string tint = GetSettingText("BackgroundTint", "无");
        cls += tint switch { "浅色" => " tint-light", "深色" => " tint-dark", "跟随强调色" => " tint-accent", _ => " tint-none" };
        if (!GetBool("HoverSelect")) cls += " no-hover-select";
        if (GetBool("CheckBoxes")) cls += " show-checkboxes";
        if (GetBool("SidebarHoverExpand")) cls += " sidebar-hover-expand";
        else cls += " sidebar-resizable";
        if (!_sidebarOpen.Value) cls += " sidebar-collapsed";
        cls += " tabs-" + TabPositionKey();
        return cls;
    }

    // 让 Fluent 内置控件（ToggleSwitch/ComboBox/Button/Input）与自绘 div 的主题一致，
    // 否则会出现「浅色 div + 深色控件」的黑一块白一块。

    void ApplyFluentTheme()
    {
        if (Root is null) return;
        string theme = GetSettingText("Theme", "跟随系统");
        var variant = theme switch
        {
            "浅色" => FluentThemeVariant.Light,
            "深色" => FluentThemeVariant.Dark,
            _ => FluentThemeVariant.System,
        };
        FluentTheme.SetVariant(Root, variant);
    }


    bool GetBool(string key)
    {
        var property = typeof(AppSettings).GetProperty(key);
        return property is not null && property.GetValue(_settings) is bool value && value;
    }


    void SetBool(string key, bool value)
    {
        var property = typeof(AppSettings).GetProperty(key);
        if (property is not null && property.PropertyType == typeof(bool)) property.SetValue(_settings, value);

        ApplySystemIntegration(key, value);

        // 让每个开关即时生效，而不是只写进 JSON 当空壳。
        switch (key)
        {
            case "ShowHiddenFiles":
                _showHidden.Value = value;
                Refresh();
                break;
            case "PreviewPane":
                _previewOpen.Value = value;
                break;
            case "ShowExtensions":
            case "ShowThumbnails":
            case "HideDotFiles":
            case "ShowProtectedSystemFiles":
            case "ShowFolderSizes":
            case "BinaryUnits":
                Refresh();
                break;
            case "WholeComputerSearch":
                // 关闭后若当前正停在整台电脑范围，回退到包含子文件夹，避免停在不可见选项上。
                if (!value && _searchScope.Peek() == "整台电脑") _searchScope.Value = "包含文件夹";
                break;
            case "Descending":
                _descending.Value = value;
                Refresh();
                break;
            case "HomeShowRecent":
                RefreshRecentFiles();
                break;
            case "RecycleBinPinned":
            case "ExpandMoreOptions":
                // 侧栏/右键菜单按 GetBool 实时渲染，_settingsRevision 触发根重建即可。
                break;
            case "SingleClickOpen":
            case "HoverSelect":
            case "CheckBoxes":
                // 交互类开关由 SelectEntry / 行渲染实时读取 _settings，无需重建。
                break;
        }
        _settingsRevision.Value++;
        PersistSettings();
        _status.Value = "已应用设置：" + SettingDisplayName(key);
    }

    // 设置项 key → 中文显示名（仅用于状态栏反馈，无渲染依赖）。
    static string SettingDisplayName(string key) => key switch
    {
        "ShowHiddenFiles" => "显示隐藏文件",
        "PreviewPane" => "预览窗格",
        "ShowExtensions" => "显示扩展名",
        "ShowThumbnails" => "缩略图",
        "HideDotFiles" => "隐藏点文件",
        "ShowProtectedSystemFiles" => "受保护系统文件",
        "ShowFolderSizes" => "计算文件夹大小",
        "BinaryUnits" => "二进制单位",
        "WholeComputerSearch" => "整台电脑搜索",
        "Descending" => "降序排列",
        "HomeShowRecent" => "主页最近文件",
        "RecycleBinPinned" => "固定回收站",
        "ExpandMoreOptions" => "更多选项菜单",
        "SingleClickOpen" => "单击打开",
        "HoverSelect" => "悬停选中",
        "CheckBoxes" => "复选框",
        "StartWithWindows" => "开机启动",
        "ShowTrayIcon" => "托盘图标",
        "RunInBackground" => "后台运行",
        "IntegrateWithShell" => "Shell 集成",
        "StartMenuEntry" => "开始菜单",
        "ReplaceWinE" => "替换 Win+E",
        _ => key,
    };


    string CurrentLang() => UiLocalization.EffectiveLanguage(GetSettingText("Language", "跟随系统"));


    string T(string text)
    {
        _ = _settingsRevision.Value;
        return UiLocalization.T(text, CurrentLang());
    }


    string[] LocalizedOptions(string[]? options)
    {
        if (options is null) return Array.Empty<string>();
        string lang = CurrentLang();
        return options.Select(o => UiLocalization.T(o, lang)).ToArray();
    }


    int GetIndex(string key, string[]? options)
    {
        if (options is null || options.Length == 0) return -1;
        string? current = typeof(AppSettings).GetProperty(key)?.GetValue(_settings) as string;
        int index = Array.IndexOf(options, current);
        return index < 0 ? 0 : index;
    }


    void SetIndex(string key, string[]? options, int index)
    {
        if (options is null || index < 0 || index >= options.Length) return;
        var property = typeof(AppSettings).GetProperty(key);
        if (property is not null && property.PropertyType == typeof(string)) property.SetValue(_settings, options[index]);

        switch (key)
        {
            case "Language":
                UiLocalization.ApplyCulture(options[index]);
                break;
            case "Theme":
                ApplyFluentTheme();
                break;
            case "SortBy":
                _sortColumn.Value = options[index] switch
                {
                    "修改日期" => FileSortColumn.Modified,
                    "类型" => FileSortColumn.Type,
                    "大小" => FileSortColumn.Size,
                    _ => FileSortColumn.Name,
                };
                Refresh();
                break;
            case "DefaultView":
                _viewMode.Value = options[index] switch
                {
                    "网格" or "平铺" => "grid",
                    "卡片" => "card",
                    "时间线" => "timeline",
                    _ => "list",
                };
                break;
            case "DefaultSearchScope":
                _searchScope.Value = options[index] switch
                {
                    "包含子文件夹" => "包含文件夹",
                    "整台电脑" => "整台电脑",
                    _ => "当前文件夹",
                };
                break;
            case "FolderFirst":
            case "DateFormat":
            case "IconSize":
            case "SystemStyle":
                // IconSize 影响网格/卡片图标与行高，SystemStyle 影响行分隔线，均需重建列表。
                Refresh();
                break;
            case "BackgroundTint":
                // RootClass 已含 tint class，无需重扫目录。
                break;
        }
        _settingsRevision.Value++;
        PersistSettings();
        _status.Value = "已应用设置：" + SettingDisplayName(key);
    }


    string GetSettingText(string key, string fallback) =>

        typeof(AppSettings).GetProperty(key)?.GetValue(_settings) as string ?? fallback;


    static string KindClass(string kind) => kind switch

    {
        "image" => "fav-pink",
        "archive" => "fav-red",
        _ => "fav-blue",
    };

}