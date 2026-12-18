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
    sealed record Favorite(string Label);

    sealed record PaletteCommand(string Id, string Title, string Hint, SvgDocument Icon, Action Run, int Index = 0);

    sealed record ToastItem(int Id, string Message, bool IsError);

    sealed record TaskItem(int Id, string Kind, string Detail, int Done, int Total, string Current, bool Finished, bool Failed);

    readonly State<string> _taskTab = new("tasks");

    // 右下角进度提示可见性：开始操作时开，切标签后关（操作历史里仍显示进度）。
    readonly State<bool> _toastProgressVisible = new(false);

    readonly record struct SideTreeNode(string Path, string Name, int Depth, string Kind, string Extra, bool Expanded);


    readonly State<bool> _sidebarOpen = new(true);

    readonly State<bool> _commandBarOpen = new(true);

    readonly State<bool> _searchOpen = new(false);

    readonly State<bool> _searchContent = new(false);

    readonly State<string> _search = new("");

    readonly State<string> _searchScope = new("当前文件夹");

    readonly State<string> _filterType = new(SearchFilters.Any);

    readonly State<string> _filterSize = new(SearchFilters.Any);

    readonly State<string> _filterDate = new(SearchFilters.Any);

    readonly State<string> _openFilter = new("");

    readonly State<string[]> _searchHistory;

    readonly State<string[]> _searchFolders;
    // 快捷键编辑器：合并后的有效绑定表 + 正在捕获的命令 Id（捕获对话框逐键监听）。

    Dictionary<string, string> _keyBindings = new(StringComparer.OrdinalIgnoreCase);

    readonly State<string> _capturingCommand = new("");

    readonly State<string> _capturePreview = new("");

    readonly State<string> _captureError = new("");

    readonly State<bool> _paletteOpen = new(false);

    readonly State<string> _paletteQuery = new("");

    readonly State<int> _paletteSelected = new(0);

    readonly State<string[]> _recentCommands = new(Array.Empty<string>());

    readonly State<string> _page = new("browse");

    readonly State<FileTab[]> _tabs;

    readonly State<string> _activeTabId;

    int _tabSeq = 1;

    readonly State<string> _path = new(DirectoryScanner.GetInitialPath());

    readonly State<string> _status = new("就绪");

    readonly State<FileEntry[]> _entries = new(Array.Empty<FileEntry>());

    // 搜索后台任务是否仍在进行：用于把“正在搜索…”与真实结果区分开，
    // 绝不让上一批的旧列表冒充当前关键词的匹配结果（否则表现为“假搜索”）。
    readonly State<bool> _searching = new(false);

    readonly State<HashSet<string>> _expandedFolders = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    readonly State<FileEntry[]> _displayEntries = new(Array.Empty<FileEntry>());

    readonly State<int> _settingsRevision = new(0);

    volatile Dictionary<string, long> _folderSizes = new(StringComparer.OrdinalIgnoreCase);

    readonly State<int> _folderSizesVersion = new(0);

    readonly State<string?> _selected = new((string?)null);

    readonly State<HashSet<string>> _selectedPaths = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    string? _anchorPath;

    readonly State<string> _settingCategory = new("常规");

    readonly State<string> _settingQuery = new("");

    readonly State<bool> _showHidden;

    readonly ScrollController _scroll = new();

    readonly State<string> _virtualFolder = new("");

    readonly State<bool> _dualPane = new(false);

    readonly State<string> _rightPath = new(DirectoryScanner.GetInitialPath());

    readonly State<FileEntry[]> _rightEntries = new(Array.Empty<FileEntry>());

    readonly Func<object?, Node> _rightRowTemplate;

    readonly State<FileSortColumn> _sortColumn = new(FileSortColumn.Name);

    readonly State<bool> _descending = new(false);

    readonly State<bool> _sortMenuOpen = new(false);

    readonly Func<object?, Node> _rowTemplate;

    readonly AppSettings _settings;

    readonly Action? _minimizeWindow;

    readonly Action? _maximizeWindow;

    readonly Action? _closeWindow;

    readonly Action? _beginDragMove;

    int _scanGeneration;

    bool _disposed;

    long _lastClickMs;

    string? _lastClickPath;

    readonly State<string[]> _clipboard = new(Array.Empty<string>());

    readonly State<bool> _clipboardCut = new(false);

    readonly State<string> _groupBy = new("无");

    readonly State<string> _tagFilter = new("");

    string? _tagTargetPath;

    readonly State<bool> _tagModalOpen = new(false);

    readonly State<string> _tagInput = new("");

    string? _renameTabTargetId;

    readonly State<bool> _renameTabModalOpen = new(false);

    readonly State<string> _renameTabInput = new("");

    string? _favRenameTarget;

    readonly State<bool> _favRenameModalOpen = new(false);

    readonly State<string> _favRenameInput = new("");

    readonly State<bool> _columnsMenuOpen = new(false);

    // 与 FileColumns.All 对齐：名称/修改日期/类型/大小默认显示，创建日期/扩展名默认隐藏（列菜单可勾选）。
    readonly State<bool[]> _columns = new(new[] { true, true, true, true, false, false });

    readonly State<bool> _renameOpen = new(false);

    readonly State<string> _renameText = new("");

    string? _renameTarget;

    string _renameOriginalExtension = "";
    // 「扩展名更改时警告」：确认对话框复用 _confirm* 状态，但 rename 走独立的待提交目标，不与删除共用。

    string? _pendingRenameTarget;

    string _pendingRenameFinal = "";

    readonly State<bool> _pathEditOpen = new(false);

    readonly State<string> _pathEditValue = new("");

    readonly State<string[]> _pathSuggestions = new(Array.Empty<string>());

    readonly State<string> _viewMode = new("list");

    readonly State<bool> _propsOpen = new(false);

    readonly State<bool> _propsReadOnly = new(false);

    readonly State<bool> _propsHidden = new(false);

    string? _propsTargetPath;

    readonly State<string> _propsTab = new("常规");

    readonly State<string> _propsHash = new("尚未计算");

    readonly State<string> _propsCreated = new("—");

    readonly State<string> _propsAccessed = new("—");

    readonly State<string> _propsContains = new("—");

    // 批量重命名：多选取源，前缀+连续编号

    readonly State<bool> _batchRenameOpen = new(false);

    readonly State<string> _batchPrefix = new("");

    readonly State<string> _batchStart = new("1");

    // 打开方式：选中的文件 + 已知程序列表

    FileEntry? _openWithEntry;

    readonly State<List<string>> _userFavorites;

    readonly State<bool> _gotoOpen = new(false);

    readonly State<string> _gotoValue = new("");

    readonly State<bool> _confirmDeleteOpen = new(false);

    readonly State<string[]> _pendingDelete = new(Array.Empty<string>());

    readonly State<string> _confirmTitle = new("确认删除");

    readonly State<string> _confirmMessage = new("");

    readonly State<string> _confirmActionLabel = new("删除");

    string _confirmKind = "delete";

    readonly State<bool> _collisionOpen = new(false);

    readonly State<string[]> _collisionNames = new(Array.Empty<string>());

    readonly State<int> _collisionCount = new(0);

    string[] _pendingPaste = Array.Empty<string>();

    string _pendingPasteDestination = "";

    bool _pendingPasteCut;

    readonly State<bool> _gridShowAll = new(false);

    readonly List<FileTab> _closedTabs = new();

    readonly State<bool> _previewOpen;
    // Quick Look（空格浮层预览）：打开时冻结目标，避免背后选中项变化导致预览跳文件。

    readonly State<bool> _quickLookOpen = new(false);

    FileEntry? _quickLookEntry;

    string _quickLookText = "";

    readonly State<ToastItem[]> _toasts = new(Array.Empty<ToastItem>());

    readonly State<TaskItem[]> _tasks = new(Array.Empty<TaskItem>());

    // 崩溃恢复：启动时扫描到的未完成批量操作（预写日志）。仅提示用户核对，绝不自动重放——
    // 崩溃可能发生在"已移动源但尚未记完进度"的任意点，自动续做会造成重复/覆盖。
    readonly State<OperationJournal.Entry[]> _unfinished = new(Array.Empty<OperationJournal.Entry>());

    readonly State<bool> _taskCenterOpen = new(false);

    readonly State<HashSet<string>> _treeExpanded = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    readonly Dictionary<string, string[]> _treeChildren = new(StringComparer.OrdinalIgnoreCase);

    readonly State<bool> _stagingTreeOpen = new(false);

    readonly State<bool> _networkTreeOpen = new(false);

    readonly State<bool> _favoritesOpen = new(true);
    // 文件操作撤销/重做栈（会话级，不持久化——重启后磁盘可能已被外部改变）

    readonly UndoRedoStack _undoRedo = new();


    NetworkLocation[] _networkLocations = Array.Empty<NetworkLocation>();
    // 「添加网络位置」对话框状态

    readonly State<bool> _netDialogOpen = new(false);

    readonly State<string> _netKind = new("共享文件夹");

    readonly State<string> _netServer = new("");

    readonly State<string> _netShare = new("");

    readonly State<string> _netPath = new("");

    readonly State<string> _netDrive = new("");

    readonly State<string> _netUser = new("");

    readonly State<string> _netPassword = new("");

    readonly State<bool> _netRemember = new(false);

    readonly State<string> _netMessage = new("");

    readonly State<string> _netMountCommand = new("");
    // 重复文件查找对话框

    readonly State<bool> _dupOpen = new(false);

    readonly State<bool> _dupScanning = new(false);

    readonly State<DuplicateGroup[]> _dupGroups = new(Array.Empty<DuplicateGroup>());

    readonly State<string> _dupMessage = new("");

    readonly Ref<Element> _searchInputRef = new();

    readonly Ref<Element> _netFirstInputRef = new();

    int _toastSeq;

    int _taskSeq;

    CancellationTokenSource? _operationCts;
    // 扫描/搜索专用 CTS：与文件操作的 _operationCts 分离，刷新/搜索词变化即取消上一次扫描，
    // 真正终止卡在坏盘/网络盘上的内容搜索 worker（仅靠 generation 丢弃结果无法停 IO）。

    CancellationTokenSource? _scanCts;
    // 缩略图：按 FullPath+mtime+size 缓存，坏图/超限文件不缓存（下次刷新可重试），条目数封顶防长期泄漏。

    static readonly Dictionary<string, ImageSource?> _thumbCache = new(StringComparer.OrdinalIgnoreCase);

    const long MaxThumbBytes = 20L * 1024 * 1024;

    const int MaxThumbCache = 256;
    // 文本预览缓存：模板同一渲染会求值 PreviewText() 两次（判空 + 显示），且任意 State 变化都重建，
    // 缓存按 FullPath+mtime+size 命中，避免每次在 UI 线程重复同步读盘。

    string _previewCacheKey = "";

    string _previewCacheText = "";

    // 启动后台索引预热：首次搜索前就把常用根索引建好/加载好，搜索时纯内存查询。
    readonly State<string> _warmupStatus = new("");
    IndexWarmupService? _indexWarmup;

    public App(Action? minimizeWindow = null, Action? maximizeWindow = null, Action? closeWindow = null,

        Action? beginDragMove = null, string? initialPath = null)

    {
        _settings = SettingsStore.Load();
        _keyBindings = ShortcutCatalog.Merge(_settings.KeyBindings);
        string initial = !string.IsNullOrEmpty(initialPath) && Directory.Exists(initialPath)
            ? initialPath : DirectoryScanner.GetInitialPath();
        bool startInFolder = initialPath is not null && Directory.Exists(initialPath);
        _tabs = new State<FileTab[]>(new[]
        {
            new FileTab("tab-home", initial, isHome: !startInFolder),
            new FileTab("tab-main", initial),
        });
        // 新窗口按「当前文件夹/上一个文件夹」打开时直接落在目录页，不再停在主页。
        _activeTabId = new State<string>(startInFolder ? "tab-main" : "tab-home");
        _showHidden = new State<bool>(_settings.ShowHiddenFiles);
        _userFavorites = new State<List<string>>(new List<string>(_settings.FavoritePaths));
        _searchHistory = new State<string[]>(_settings.SearchQueries.ToArray());
        _searchFolders = new State<string[]>(_settings.SearchFolders.ToArray());
        _recentCommands = new State<string[]>(_settings.RecentCommands.ToArray());
        _previewOpen = new State<bool>(_settings.PreviewPane);
        _minimizeWindow = minimizeWindow;
        _maximizeWindow = maximizeWindow;
        _closeWindow = closeWindow;
        _beginDragMove = beginDragMove;
        _rowTemplate = RenderFileRow;
        _rightRowTemplate = item => BuildFileRow((FileEntry)item!, (entry, _) => SelectRightEntry(entry));

        // 启动时应用持久化设置，避免"设置保存了但重开无效"。
        ApplyLoadedSettings();
        RefreshRecentFiles();
    }


}