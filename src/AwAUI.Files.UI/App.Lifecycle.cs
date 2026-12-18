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
    void ApplyLoadedSettings()
    {
        _showHidden.Value = _settings.ShowHiddenFiles;
        _previewOpen.Value = _settings.PreviewPane;
        _sortColumn.Value = _settings.SortBy switch
        {
            "修改日期" => FileSortColumn.Modified,
            "类型" => FileSortColumn.Type,
            "大小" => FileSortColumn.Size,
            _ => FileSortColumn.Name,
        };
        _descending.Value = _settings.Descending;
        _viewMode.Value = _settings.DefaultView switch
        {
            "网格" or "平铺" => "grid",
            "卡片" => "card",
            "时间线" => "timeline",
            _ => "list",
        };
        _searchScope.Value = _settings.DefaultSearchScope switch
        {
            "包含子文件夹" => "包含文件夹",
            "整台电脑" => _settings.WholeComputerSearch ? "整台电脑" : "包含文件夹",
            _ => "当前文件夹",
        };
        ApplyFluentTheme();
    }


    void RefreshRecentFiles()
    {
        var candidates = new List<string>();
        candidates.AddRange(_settings.FavoritePaths);
        candidates.AddRange(_settings.PathHistory);
        _recent = HomeData.GetRecentFiles(candidates);
    }


    void ScheduleFolderSizeCalculation(FileEntry[] entries)
    {
        if (!GetBool("ShowFolderSizes")) return;
        FileEntry[] folders = Array.FindAll(entries, e => e.IsDirectory && !_folderSizes.ContainsKey(e.FullPath));
        if (folders.Length == 0) return;
        int generation = _scanGeneration;
        CancellationToken token = _scanCts?.Token ?? default;
        _ = Task.Run(() =>
        {
            try
            {
                // 后台构造局部字典再整体替换，避免 UI 线程读到正在写入的 Dictionary。
                Dictionary<string, long> snapshot = new(_folderSizes, StringComparer.OrdinalIgnoreCase);
                object gate = new();
                // 文件夹级并行（线程池默认并行度）：大文件夹串行内部递归，多个文件夹同时算，
                // 充分利用 IO 空闲；单个目录失败不影响其余。取消令牌贯穿所有 worker。
                Parallel.ForEach(folders, new ParallelOptions { CancellationToken = token }, folder =>
                {
                    if (!UiAlive || generation != _scanGeneration) return;
                    try
                    {
                        long bytes = FolderSizeCalculator.Compute(folder.FullPath, token);
                        // Compute 失败会吞异常返回 0（与空目录同值）：干脆不缓存 0，回退 entry.SizeText，
                        // 避免把失败结果永久固化成误导性的 "0 B"（空目录保留原始占位文本，可接受）。
                        if (bytes > 0) { lock (gate) snapshot[folder.FullPath] = bytes; }
                    }
                    catch (OperationCanceledException) { }
                    catch { /* 单个目录失败不影响其余 */ }
                });
                if (!UiAlive || generation != _scanGeneration || token.IsCancellationRequested) return;
                _folderSizes = snapshot;
                _folderSizesVersion.Value++;
            }
            catch (OperationCanceledException) { }
            catch { /* 后台任务异常绝不逃逸到 TaskScheduler */ }
        });
    }


    string SizeTextOf(FileEntry entry)
    {
        if (entry.IsDirectory && GetBool("ShowFolderSizes") &&
            _folderSizes.TryGetValue(entry.FullPath, out long bytes))
        {
            return FileSizeFormatter.Format(bytes, GetBool("BinaryUnits"));
        }
        return entry.SizeText;
    }


    const string ReleasesUrl = "https://github.com/AwAUI/AwAUI.Files/releases";


    void CheckForUpdates()
    {
        // 无程序内更新器；真实打开发布页让用户在浏览器查看/下载最新版本，而不是只弹一句空话。
        if (!Uri.TryCreate(ReleasesUrl, UriKind.Absolute, out Uri? uri))
        {
            ShowToast("无法打开更新页面", isError: true);
            return;
        }
        FireAndForget(Root?.Launcher?.LaunchUriAsync(uri), "打开更新页面失败");
        _status.Value = "已在浏览器打开版本发布页：" + ReleasesUrl;
    }


    void OpenRecent(RecentFile file)
    {
        if (string.IsNullOrEmpty(file.FullPath) || !File.Exists(file.FullPath))
        {
            ShowToast("文件已不存在：" + file.Name, isError: true);
            RefreshRecentFiles();
            return;
        }
        string? parent = Path.GetDirectoryName(file.FullPath);
        if (string.IsNullOrEmpty(parent)) return;
        Navigate(parent);
        _selected.Value = file.FullPath;
        _selectedPaths.Update(_ => new HashSet<string>(new[] { file.FullPath }, StringComparer.OrdinalIgnoreCase));
        ShowToast("已定位：" + file.Name);
    }


    readonly DriveInfoModel[] _drives = HomeData.GetDrives();

    // 侧栏拖动宽度：绑定在根元素 --side-w CSS 变量上（style 内联插值 → DirectBinding 就地更新，
    // 拖动期间零 VDOM 重建）；hover-expand 模式下 root 没有 sidebar-resizable class，变量不生效。

    const int SidebarMinWidth = 160;

    const int SidebarMaxWidth = 480;

    readonly State<int> _sidebarWidth = new(232);

    double _splitterStartX;

    int _splitterStartWidth;

    bool _splitterDragging;


    RecentFile[] _recent = Array.Empty<RecentFile>();
    // 「整台电脑搜索」开关决定搜索范围是否提供该选项（Core 纯函数，非假开关）。

    string[] SearchScopes() => SettingBehaviors.VisibleSearchScopes(GetBool("WholeComputerSearch"));

    readonly string[] _searchFilters = ["类型", "大小", "修改日期"];

    readonly string[] _settingCategories =

    [

        "常规", "外观", "浏览", "标签页和窗口", "侧栏和主页",

        "文件操作", "搜索", "右键菜单", "快捷键", "集成", "关于",

    ];


    static readonly Favorite[] _favorites =

    [

        new Favorite("桌面"),

        new Favorite("下载"),

        new Favorite("文档"),

        new Favorite("图片"),

        new Favorite("音乐"),

        new Favorite("视频"),

    ];


    string SideHomeClass() => _page.Peek() == "home" ? "side-home side-home-active" : "side-home";


    string PageContentClass() => _page.Peek() == "home" ? "page-content home" : "page-content browse";

    // 最近文件位置：把原始目录路径渲染成「卷标 (盘符) › 目录 › 子目录」的易读形式。

    string RecentLocationText(string location)
    {
        if (string.IsNullOrWhiteSpace(location)) return "";
        string normalized = location.Replace('/', '\\');
        string driveName = "";
        string rest = normalized;
        foreach (DriveInfoModel drive in _drives)
        {
            string root = drive.Name.TrimEnd('\\', '/');
            if (normalized.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                (normalized.Length == root.Length || normalized[root.Length] == '\\'))
            {
                driveName = drive.Label;
                rest = normalized.Length > root.Length ? normalized.Substring(root.Length + 1) : "";
                break;
            }
        }
        if (string.IsNullOrEmpty(driveName))
        {
            string? root = Path.GetPathRoot(normalized);
            if (!string.IsNullOrEmpty(root))
            {
                driveName = root.TrimEnd('\\', '/');
                rest = normalized.Length > root.Length ? normalized.Substring(root.Length) : "";
            }
        }
        var parts = new List<string>();
        if (driveName.Length > 0) parts.Add(driveName);
        foreach (string segment in rest.Split('\\', StringSplitOptions.RemoveEmptyEntries)) parts.Add(segment);
        return string.Join(" › ", parts);
    }


    FileTab ActiveTab

    {
        get
        {
            string id = _activeTabId.Peek();
            FileTab[] tabs = _tabs.Peek();
            foreach (FileTab tab in tabs)
            {
                if (tab.Id == id) return tab;
            }
            // 关闭最后一个标签的中间态 _tabs 可能为空，绝不 IndexOutOfRange 崩 UI。
            return tabs.Length > 0 ? tabs[0] : new FileTab("tab-home", DirectoryScanner.GetInitialPath(), isHome: true);
        }
    }


    void CommitTabs() => _tabs.Update(current => new List<FileTab>(current).ToArray());


    (string Label, string Path)[] BreadcrumbSegments()
    {
        string path = _path.Peek();
        if (string.IsNullOrWhiteSpace(path)) return Array.Empty<(string, string)>();
        var result = new List<(string, string)>();
        string root = Path.GetPathRoot(path) ?? string.Empty;
        if (!string.IsNullOrEmpty(root)) result.Add((root, root));
        string rest = path.Length > root.Length ? path.Substring(root.Length) : string.Empty;
        string current = root;
        foreach (string part in rest.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            result.Add((part, current));
        }
        return result.ToArray();
    }


    string DetailType

    {
        get
        {
            FileEntry? found = FindSelected();
            return found is null ? "文件夹（当前目录）" : (found.IsDirectory ? "文件夹" : found.Extension + " 文件");
        }
    }


    string DetailSize

    {
        get
        {
            FileEntry? found = FindSelected();
            if (found is not null) return found.SizeText;
            // 未选中：汇总当前目录项目数，而非含糊的"正在计算…"
            int count = 0;
            foreach (FileEntry e in _displayEntries.Peek())
                if (!FileGrouping.IsHeader(e)) count++;
            return count + " 项";
        }
    }


    string DetailModified

    {
        get
        {
            FileEntry? found = FindSelected();
            if (found is not null) return found.ModifiedText;
            try { return Directory.GetLastWriteTime(_path.Peek()).ToString("yyyy-MM-dd HH:mm"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return "—"; }
        }
    }


    protected override void OnMount()
    {
        ReloadNetworkLocations();
        _sidebarWidth.Value = _settings.SidebarWidth is > 0 ? _settings.SidebarWidth : 232;
        ApplyFluentTheme();
        LoadUnfinishedOperations();
        Refresh();
        RefreshRight();
        // 启动预热：延迟 4s 后串行建常用根索引，首次搜索前就绪（失败不影响启动）。
        try
        {
            _indexWarmup = new IndexWarmupService(
                // 缓存已落盘就跳过：预热只负责"首次无缓存时后台建一次"，绝不在启动时 Load 整份索引——
                // TryGet 内部会 ReadString 出数十万个文件名，真机实测这一遍让托管堆 34MB→184MB、
                // 工作集 158MB→308MB，字符串沉到 Gen2/LOH 短期不回收。缓存陈旧与否交给用户搜索时
                // TryGet 的 SignatureChanged 判断重建（按需、单根、用户主动触发，成本合理）。
                (root, token) =>
                {
                    if (FileIndex.HasCache(root)) return;
                    FileIndex.TryGet(root, token, keepInMemory: false);
                },
                () => GetBool("IndexWarmup"));
            _indexWarmup.Completed += () =>
            {
                if (UiAlive)
                    ShowToast(_indexWarmup?.LastError is string err
                        ? "搜索索引预热部分失败：" + err
                        : "搜索索引已就绪，可秒速搜索", isError: _indexWarmup?.LastError is not null);
            };
            _indexWarmup.Start();
        }
        catch { /* 预热是增强，绝不阻塞启动 */ }
    }

}