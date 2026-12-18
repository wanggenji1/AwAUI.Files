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
    void Refresh()
    {
        string path = _path.Peek();
        string virtualFolder = _virtualFolder.Peek();
        string query = _search.Peek().Trim();
        string scope = _searchScope.Peek();
        bool recursive = scope != "当前文件夹";
        bool wholeComputer = scope == "整台电脑";
        string[] drivePaths = wholeComputer
            ? _drives.Select(d => d.Name).Where(Directory.Exists).ToArray()
            : Array.Empty<string>();
        FileSortColumn column = _sortColumn.Peek();
        bool descending = _descending.Peek();
        bool showHidden = _showHidden.Peek();
        bool showProtected = showHidden && GetBool("ShowProtectedSystemFiles");
        string filterType = _filterType.Peek();
        string filterSize = _filterSize.Peek();
        string filterDate = _filterDate.Peek();
        bool hasFilter = filterType != SearchFilters.Any || filterSize != SearchFilters.Any || filterDate != SearchFilters.Any;
        bool searchContent = _searchContent.Peek();
        int generation = ++_scanGeneration;
        // 新扫描先取消上一批（含正在阻塞读盘的内容搜索），避免多个 worker 并发跑与结果互相覆盖。
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        var scanCts = new CancellationTokenSource();
        _scanCts = scanCts;
        CancellationToken scanToken = scanCts.Token;

        // 搜索期间清空旧结果并显示“正在搜索…”：绝不让上一次的列表冒充当前关键词的匹配，
        // 否则递归大目录时用户看到旧数据 + 横幅，认定是“假搜索”。
        bool isSearch = virtualFolder.Length == 0 && query.Length > 0;
        if (isSearch)
        {
            _searching.Value = true;
            _entries.Update(_ => Array.Empty<FileEntry>());
            RebuildDisplayEntries();
        }
        else if (_searching.Value)
        {
            // 清空搜索/切目录：立即结束搜索态，即使被取消的旧任务不会再走到完成回调。
            _searching.Value = false;
        }

        _ = Task.Run(() =>
            {
                FileEntry[] found = virtualFolder.Length > 0
                    ? (virtualFolder == "回收站"
                        ? VirtualFolderService.GetRecycleBin()
                        : VirtualFolderService.GetStaging())
                    : query.Length > 0
                        ? wholeComputer
                            ? SearchIndexedAll(drivePaths, query, showHidden, showProtected, searchContent, scanToken)
                            : SearchIndexed(path, query, recursive, showHidden, showProtected, searchContent, scanToken)
                        : DirectoryScanner.Scan(path, column, descending, showHidden, scanToken, GetSettingText("FolderFirst", FolderOrders.First), showProtected);
                return hasFilter ? SearchFilters.Apply(found, filterType, filterSize, filterDate, DateTimeOffset.Now) : found;
            }, scanToken)
            .ContinueWith(task =>
            {
                // 只有最新一代任务才负责结束搜索态，避免被取消的旧任务提前清掉“正在搜索…”。
                if (generation == _scanGeneration) _searching.Value = false;
                // 取消属于正常的"已被新扫描取代"：静默丢弃旧结果。
                if (_disposed || generation != _scanGeneration || task.IsCanceled) return;
                if (task.IsFaulted)
                {
                    if (UiAlive) ShowToast("扫描失败：" + (task.Exception?.InnerException?.Message ?? "未知错误"), isError: true);
                    return;
                }
                _gridShowAll.Value = false;
                FileEntry[] entries = ApplyBrowseFilters(task.Result);
                // 把"二进制单位/日期格式"设置真正作用到展示文本（Core 纯函数，可单测）。
                entries = DisplayFormatService.Apply(
                    entries, GetBool("BinaryUnits"), GetSettingText("DateFormat", "短日期"), DateTimeOffset.Now);
                _entries.Update(_ => entries);
                RebuildDisplayEntries();
                ScheduleFolderSizeCalculation(entries);
                // 回收站读取失败（STA/COM 异常）时明确提示，不再静默显示空白让用户以为"打不开"。
                if (virtualFolder == "回收站" && VirtualFolderService.LastRecycleBinError is string recycleError)
                    ShowToast("回收站：" + recycleError, isError: true);
                _status.Value = virtualFolder.Length > 0
                    ? virtualFolder + "：" + entries.Length + " 项"
                    : wholeComputer
                        ? "整台电脑找到 " + entries.Length + " 个匹配项：" + query
                        : !Directory.Exists(path)
                            ? "路径不存在：" + path
                            : query.Length > 0
                            ? "找到 " + entries.Length + " 个匹配项：" + query
                            : "已加载 " + entries.Length + " 项：" + path;
            }, TaskScheduler.Default);
    }


    /// <summary>
    /// 递归范围用内存索引（首次构建后走缓存），逐字输入只查内存。
    /// 内容搜索需读文件内容，索引不含正文，回退到原磁盘搜索。
    /// </summary>
    FileEntry[] SearchIndexed(string root, string query, bool recursive, bool showHidden,
        bool showProtected, bool searchContent, CancellationToken token)
    {
        string folderOrder = GetSettingText("FolderFirst", FolderOrders.First);
        if (!recursive || searchContent)
            return DirectoryScanner.Search(root, query, recursive, _sortColumn.Peek(), _descending.Peek(),
                showHidden, token, searchContent, folderOrder, showProtected, DirectoryScanner.DefaultMaxResults);
        try
        {
            FileIndex? index = FileIndex.TryGet(root, token);
            if (index is not null)
                return index.Query(query, DirectoryScanner.DefaultMaxResults, showHidden, showProtected, recursive, token);
        }
        catch (OperationCanceledException) { throw; }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        // 索引不可用时回退，保证搜索永远有结果而不是空白。
        return DirectoryScanner.Search(root, query, recursive, _sortColumn.Peek(), _descending.Peek(),
            showHidden, token, searchContent: false, folderOrder, showProtected, DirectoryScanner.DefaultMaxResults);
    }

    FileEntry[] SearchIndexedAll(IEnumerable<string> paths, string query, bool showHidden,
        bool showProtected, bool searchContent, CancellationToken token)
    {
        var all = new List<FileEntry>();
        foreach (string path in paths)
        {
            if (token.IsCancellationRequested) break;
            all.AddRange(SearchIndexed(path, query, recursive: true, showHidden, showProtected, searchContent, token));
            if (all.Count >= DirectoryScanner.DefaultMaxResults) break;
        }
        if (all.Count > DirectoryScanner.DefaultMaxResults)
            all.RemoveRange(DirectoryScanner.DefaultMaxResults, all.Count - DirectoryScanner.DefaultMaxResults);
        return all.ToArray();
    }

    FileEntry[] ApplyBrowseFilters(FileEntry[] source)
    {
        bool hideDot = GetBool("HideDotFiles");
        bool showProtected = GetBool("ShowProtectedSystemFiles");
        string tagFilter = _tagFilter.Peek();
        if (!hideDot && showProtected && string.IsNullOrWhiteSpace(tagFilter)) return source;
        var list = new List<FileEntry>(source.Length);
        foreach (FileEntry entry in source)
        {
            if (hideDot && entry.Name.StartsWith(".", StringComparison.Ordinal)) continue;
            if (!showProtected && entry.FullPath.StartsWith("::{", StringComparison.Ordinal)) continue;
            if (!string.IsNullOrWhiteSpace(tagFilter) && !TagService.TagsOf(_settings, entry.FullPath)
                    .Any(t => string.Equals(t, tagFilter, StringComparison.OrdinalIgnoreCase))) continue;
            list.Add(entry);
        }
        return list.ToArray();
    }


    void RebuildDisplayEntries()
    {
        FileEntry[] flat = FileTreeFlattener.Flatten(
            _entries.Peek(),
            _expandedFolders.Peek(),
            _showHidden.Peek(),
            _sortColumn.Peek(),
            _descending.Peek(),
            GetSettingText("FolderFirst", FolderOrders.First));
        // 分组依据：在已排序列表上插入标题行（不分组时原样返回）。树形展开的行也按深度就近归组。
        flat = FileGrouping.WithHeaders(flat, _groupBy.Peek());
        _displayEntries.Update(_ => flat);
    }


    void ToggleFolderExpanded(FileEntry entry)
    {
        if (!entry.IsDirectory) return;
        bool nowExpanded = !_expandedFolders.Peek().Contains(entry.FullPath);
        _expandedFolders.Update(current =>
        {
            var set = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
            if (!set.Add(entry.FullPath)) set.Remove(entry.FullPath);
            return set;
        });
        RebuildDisplayEntries();
        _status.Value = (nowExpanded ? "展开：" : "折叠：") + entry.Name;
    }


    void ToggleSelectionOnly(FileEntry entry)
    {
        _selected.Value = entry.FullPath;
        _selectedPaths.Update(current =>
        {
            var set = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
            if (!set.Add(entry.FullPath)) set.Remove(entry.FullPath);
            return set;
        });
        _settingsRevision.Value++;
    }


    void OpenHome()
    {
        ActiveTab.IsHome = true;
        ActiveTab.IsSettings = false;
        RefreshRecentFiles();
        ApplyActivePath(ActiveTab.Path);
    }


    void OpenBrowse()
    {
        _virtualFolder.Value = "";
        ActiveTab.IsHome = false;
        ActiveTab.IsSettings = false;
        ApplyActivePath(ActiveTab.Path);
    }


    void OpenSettings()
    {
        FileTab? settings = null;
        foreach (FileTab tab in _tabs.Peek())
        {
            if (tab.IsSettings) { settings = tab; break; }
        }
        if (settings is null)
        {
            settings = new FileTab("tab-" + _tabSeq++, _path.Peek(), isSettings: true);
            _tabs.Update(current =>
            {
                var list = new List<FileTab>(current) { settings };
                return list.ToArray();
            });
            _activeTabId.Value = settings.Id;
        }
        else
        {
            _activeTabId.Value = settings.Id;
        }
        _page.Value = "settings";
        CommitTabs();
    }

    void ToggleSidebar() => _sidebarOpen.Value = !_sidebarOpen.Value;

    void ToggleCommandBar() => _commandBarOpen.Value = !_commandBarOpen.Value;


    void OnSettingsSearchKeyDown(KeyEvent e)
    {
        e.StopPropagation();
        if (e.Key == "Escape") { _settingQuery.Value = ""; return; }
    }

    // 标题栏拖动：Caption 命中已取消（否则吞掉子控件点击），改为在空白区按下时显式 BeginDragMove。
    // 点在搜索框/按钮/标签等交互控件上时绝不能拖窗——沿父链识别它们并放行给各自 onclick。

    void OnTitlebarPointerDown(PointerEvent e)
    {
        if (_beginDragMove is null) return;
        for (Element? el = e.Target; el is not null && !ReferenceEquals(el, e.CurrentTarget); el = el.Parent)
        {
            string tag = el.Tag ?? "";
            if (tag.Equals("input", StringComparison.OrdinalIgnoreCase) ||
                tag.Equals("button", StringComparison.OrdinalIgnoreCase)) return;
            foreach (string cls in el.Classes)
            {
                if (cls is "icon-btn" or "icon-btn-active" or "window-btn" or "close-btn" or "cmd-btn"
                    or "tab" or "tab-active" or "search-box" or "new-menu-item" or "side-splitter") return;
            }
        }
        _beginDragMove();
    }


    void OpenSearch()
    {
        // 点击/聚焦搜索框只切到 browse 页并聚焦，绝不自动展开“搜索选项”浮层。
        // 该浮层是 absolute 覆盖层，一旦在输入期展开就会盖住结果列表——这正是“假搜索”的根因：
        // 用户看到浮层(范围/筛选/历史)、看不到结果。选项只在无关键词且用户主动点击时才展开，
        // 或搜索过程中通过结果横幅的“搜索选项”按钮显式打开。
        if (_search.Peek().Trim().Length == 0) _searchOpen.Value = true;
        // 搜索结果列表只在 browse 页渲染；主页时若不切页，输入后结果被 @if(_page=="home") 隐藏。
        if (_page.Peek() != "browse") _page.Value = "browse";
        _searchInputRef.Current?.Focus();
    }

    void CloseSearch() => _searchOpen.Value = false;

    // 重新展开搜索选项浮层（范围/类型/大小/日期/内容搜索）——结果横幅上的“搜索选项”按钮调用。
    void OpenSearchOptions()
    {
        _searchOpen.Value = true;
        _searchInputRef.Current?.Focus();
    }

    void OnSearchInput()
    {
        if (_page.Peek() != "browse") _page.Value = "browse";
        // 关键：输入关键词后收起“搜索选项”浮层，露出下方结果列表。
        // 该浮层是 absolute 覆盖层，若在输入期一直展开会盖住结果，让用户以为“搜索没实现”。
        // 关键词清空时保持展开，方便再次查看搜索历史/选项；范围与筛选可随时通过结果横幅再次打开。
        _searchOpen.Value = _search.Peek().Trim().Length == 0;
        Refresh();
    }

    // 是否显示“搜索结果”横幅：处于浏览页、有关键词、且已命中结果。
    bool ShowSearchResultBar() =>
        _page.Value == "browse" && _virtualFolder.Peek().Length == 0 &&
        !_searching.Value && _search.Peek().Trim().Length > 0 && _entries.Value.Length > 0;

    // 清空搜索关键词并回到普通浏览（结果横幅的“清除”按钮）。
    void ClearSearch()
    {
        _search.Value = "";
        _searchOpen.Value = false;
        Refresh();
        _status.Value = "已清除搜索";
    }


    void OnSearchKeyDown(KeyEvent e)
    {
        // 文本框的按键不得冒泡到根 OnKeyDown，否则 Backspace 会 GoUp、Enter 会 OpenEntry、方向键会移动选中项
        // ——这正是"顶部搜索框不能用"的根因（输入即触发全局导航）。
        e.StopPropagation();
        if (e.Key == "Enter") { RememberSearch(_search.Value.Trim()); _searchOpen.Value = false; return; }
        if (e.Key == "Escape") { CloseSearch(); _search.Value = ""; Refresh(); }
    }


    bool NoSearchResults() =>
        _page.Value == "browse" && !_searching.Value &&
        _search.Peek().Trim().Length > 0 && _entries.Value.Length == 0;


    void ExpandSearch(string scope)
    {
        _searchScope.Value = scope;
        Refresh();
        _status.Value = "已在" + scope + "中搜索：" + _search.Peek();
    }


    void ToggleHidden()
    {
        _showHidden.Value = !_showHidden.Value;
        // 工具栏/快捷键切换必须回写设置，否则重启回滚且与设置页开关显示不一致。
        SetBool("ShowHiddenFiles", _showHidden.Value);
        Refresh();
    }


    void ToggleDualPane()
    {
        _dualPane.Value = !_dualPane.Value;
        RefreshRight();
    }


    int _rightScanGeneration;

    void RefreshRight()
    {
        // 双栏右窗格此前在 UI 线程同步 Scan，大目录/网络盘会卡窗口；改后台 + generation 丢弃旧结果。
        string path = _rightPath.Peek();
        FileSortColumn column = _sortColumn.Peek();
        bool descending = _descending.Peek();
        bool showHidden = _showHidden.Peek();
        string folderOrder = GetSettingText("FolderFirst", FolderOrders.First);
        int generation = ++_rightScanGeneration;
        _ = Task.Run(() => DirectoryScanner.Scan(path, column, descending, showHidden, default, folderOrder))
            .ContinueWith(task =>
            {
                if (!UiAlive || generation != _rightScanGeneration || task.IsCanceled) return;
                if (task.IsFaulted)
                {
                    if (UiAlive) ShowToast("右窗格扫描失败：" + (task.Exception?.InnerException?.Message ?? "未知错误"), isError: true);
                    return;
                }
                _rightEntries.Update(_ => task.Result);
            }, TaskScheduler.Default);
    }


    void SelectRightEntry(FileEntry entry)
    {
        if (ShouldActivate("right:" + entry.FullPath))
        {
            if (entry.IsDirectory)
            {
                _rightPath.Value = entry.FullPath;
                RefreshRight();
            }
            else OpenEntry(entry);
        }
    }


    void MinimizeWindow() => _minimizeWindow?.Invoke();

    void ToggleMaximize() => _maximizeWindow?.Invoke();

    void CloseWindow() => _closeWindow?.Invoke();


    void GoBack()
    {
        string? path = ActiveTab.Back();
        if (path is null) return;
        ApplyActivePath(path);
    }


    void GoForward()
    {
        string? path = ActiveTab.Forward();
        if (path is null) return;
        ApplyActivePath(path);
    }


    void ApplyActivePath(string path)
    {
        _path.Value = path;
        _page.Value = ActiveTab.IsSettings ? "settings" : (ActiveTab.IsHome ? "home" : "browse");
        // 进入真实文件夹时才激活原生 Shell 图标（连带加载 shell 扩展约 23MB）：
        // 启动/主页阶段保持未激活，UI 走 SVG，内存达标；用户浏览文件时才付这个成本。
        if (_page.Value == "browse")
            ShellIconProvider.EnsureInstalledNow();
        ApplyFolderView(path);
        FollowTreeTo(path);
        CommitTabs();
        Refresh();
    }


    void SwitchTab(string id)
    {
        _activeTabId.Value = id;
        FileTab tab = ActiveTab;
        _path.Value = tab.Path;
        _page.Value = tab.IsSettings ? "settings" : (tab.IsHome ? "home" : "browse");
        // 切标签此前漏调 ApplyFolderView：A 切网格→B→切回 A 仍显示 B 的模式，"记住文件夹视图"在标签切换路径失效。
        ApplyFolderView(tab.Path);
        // 切走后右下角瞬时提示失去上下文，关闭；进行中的任务仍在操作历史里继续显示进度。
        _toasts.Update(_ => Array.Empty<ToastItem>());
        _toastProgressVisible.Value = false;
        Refresh();
    }


    void AddTab()
    {
        // 「+」是显式的「新建标签页」操作：无论 OneTabPerFolder 如何设置都必须新建，
        // 否则默认开启的去重会让点击 + 表现为「没反应」。去重只用于导航/双击进入文件夹。
        string currentPath = Directory.Exists(_path.Peek()) ? _path.Peek() : DirectoryScanner.GetInitialPath();
        string id = "tab-" + _tabSeq++;
        var tab = new FileTab(id, currentPath);
        _tabs.Update(current => new List<FileTab>(current) { tab }.ToArray());
        _activeTabId.Value = id;
        _page.Value = "browse";
        CommitTabs();
        Refresh();
    }


    void RememberClosedTab(FileTab tab)
    {
        if (tab.IsHome || tab.IsSettings) return;
        _closedTabs.RemoveAll(t => string.Equals(t.Path, tab.Path, StringComparison.OrdinalIgnoreCase));
        _closedTabs.Add(new FileTab(tab.Id, tab.Path));
        if (_closedTabs.Count > 10) _closedTabs.RemoveAt(0);
    }


    void ReopenClosedTab()
    {
        if (_closedTabs.Count == 0) { _status.Value = "没有可重开的标签页"; return; }
        FileTab last = _closedTabs[_closedTabs.Count - 1];
        _closedTabs.RemoveAt(_closedTabs.Count - 1);
        if (!Directory.Exists(last.Path))
        {
            _status.Value = "原路径已不存在：" + last.Path;
            ShowToast("原路径已不存在：" + last.Path, isError: true);
            return;
        }
        string id = "tab-" + _tabSeq++;
        var tab = new FileTab(id, last.Path);
        _tabs.Update(current => new List<FileTab>(current) { tab }.ToArray());
        _activeTabId.Value = id;
        _page.Value = "browse";
        Navigate(last.Path, allowReuse: false);
        _status.Value = "已重开标签页：" + last.Path;
    }


    void CloseTab(string id)
    {
        FileTab[] current = _tabs.Peek();
        var list = new List<FileTab>(current);
        int index = list.FindIndex(t => t.Id == id);
        if (index < 0) return;
        if (list[index].IsPinned) { ShowToast("标签页已固定，请先取消固定", isError: true); return; }
        if (current.Length <= 1)
        {
            string mode = GetSettingText("CloseLastTab", "关闭窗口");
            if (mode == "转到主页")
            {
                FileTab only = current[0];
                only.IsHome = true;
                only.IsSettings = false;
                CommitTabs();
                _page.Value = "home";
                Refresh();
                _status.Value = "已转到主页";
                return;
            }
            if (mode == "关闭窗口")
            {
                _closeWindow?.Invoke();
                return;
            }
            _status.Value = "已保留最后一个标签页";
            return;
        }
        FileTab closing = list[index];
        RememberClosedTab(closing);
        list.RemoveAt(index);
        _tabs.Update(_ => list.ToArray());
        if (_activeTabId.Peek() == id)
        {
            FileTab next = list[Math.Min(index, list.Count - 1)];
            _activeTabId.Value = next.Id;
            _path.Value = next.Path;
            _page.Value = next.IsSettings ? "settings" : (next.IsHome ? "home" : "browse");
            Refresh();
        }
    }


    void GoUp()
    {
        string path = _path.Value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Navigate(parent);
    }


    void Navigate(string path, bool allowReuse = true)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        // 侧栏收藏/历史里的目录被删或改名后点击原"无反应"，用户无从判断。只提示不自动删除，
        // 避免网络盘短暂不可达时误删收藏项。
        if (!Directory.Exists(path))
        {
            _status.Value = "目录不存在：" + path;
            ShowToast("目录不存在：" + path, isError: true);
            return;
        }
        // 「一个文件夹只开一个标签」：导航到已在其它标签打开的目录时切到那个标签，不再重复开。
        // 显式的 + 新建标签与「在新标签页中打开」不受此约束（它们走 AddTab/OpenPathInNewTab）。
        if (allowReuse && GetBool("OneTabPerFolder"))
        {
            FileTab? existing = _tabs.Peek().FirstOrDefault(t =>
                !t.IsHome && !t.IsSettings && t.Id != _activeTabId.Peek() &&
                string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                SwitchTab(existing.Id);
                _status.Value = "已切换到该文件夹的标签页";
                return;
            }
        }
        // 重命名栏还开着时导航会把旧路径留成 _renameTarget，随后 CommitRename 对已不在当前目录的项改名。
        if (_renameOpen.Value) CancelRename();
        _virtualFolder.Value = "";
        ActiveTab.Navigate(path);
        RememberPath(path);
        ApplyActivePath(path);
    }


    void NavigateCurrent() => Navigate(_path.Value);

    // ---- 侧栏可展开目录树（懒加载子目录）----

}