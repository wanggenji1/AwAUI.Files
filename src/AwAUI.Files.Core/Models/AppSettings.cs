using System.Collections.Generic;

namespace AwAUI.Files.Core.Models;

/// <summary>
/// 设置项按 11 个分类组织。字段均为可 JSON 往返的简单类型，
/// Clone 必须逐字段复制，任何遗漏都会在开发节点的快照/撤销里静默丢设置。
/// </summary>
public sealed class AppSettings
{
    /// <summary>
    /// 设置结构版本：用于一次性纠正旧版本写入的非默认交互配置。
    /// 注意默认值必须为 0：旧 settings.json 没有该字段时，反序列化会保留 0 从而命中迁移；
    /// 新配置由 SettingsStore.CurrentDefaults 显式写 2。
    /// </summary>
    public int SettingsVersion { get; set; }

    // 常规
    public string Language { get; set; } = "跟随系统";
    public bool StartWithWindows { get; set; } = true;
    public bool ShowTrayIcon { get; set; } = true;
    public bool RunInBackground { get; set; } = true;
    /// <summary>
    /// 启动时后台预热搜索索引。默认关闭：真机实测预热会把整份索引名字池读进托管堆
    /// （约 10 万字符串 / +30MB 私有内存），让空闲内存从 47MB 涨到 77MB，越过 60MB 指标。
    /// 磁盘缓存已存在时搜索本就只 Load（几百 ms），无需预热；缓存不存在时首次搜索才建。
    /// 追求"首次搜索零等待"的用户可手动打开，代价是启动内存升高。
    /// </summary>
    public bool IndexWarmup { get; set; } = false;
    /// <summary>
    /// 用 GPU 渲染（D3D11）。默认 false＝软件渲染：真机实测 GPU 模式会加载厂商驱动并分配约 180MB
    /// 私有显存/缓冲区（进程私有内存 243MB），软件渲染仅 66MB；启动时间软件反而略快、搜索是纯 Core
    /// 不受影响。需要 GPU 加速的用户可在设置里打开，重启生效。
    /// </summary>
    public bool PreferGpu { get; set; } = false;

    // 外观
    public string Theme { get; set; } = "跟随系统";
    public string AccentColor { get; set; } = "蓝色";
    public string BackgroundMaterial { get; set; } = "Mica";
    public string BackgroundTint { get; set; } = "无";
    public string Font { get; set; } = "系统默认";
    public string UiScale { get; set; } = "100%";
    public string ListDensity { get; set; } = "标准";
    // 系统风格：Windows（发丝分隔线）/ macOS（无行线、更松弛）/ Linux（浅分隔线）
    public string SystemStyle { get; set; } = "macOS";

    // 浏览
    public bool ShowHiddenFiles { get; set; } = false;
    public bool HideDotFiles { get; set; } = false;
    public bool ShowProtectedSystemFiles { get; set; } = false;
    public bool ShowExtensions { get; set; } = true;
    public bool ShowThumbnails { get; set; } = true;
    public bool ShowFolderSizes { get; set; } = true;
    public bool SingleClickOpen { get; set; } = false;
    public bool HoverSelect { get; set; } = true;
    public bool CheckBoxes { get; set; } = false;
    public bool PreviewPane { get; set; } = true;
    public string DefaultView { get; set; } = "详细信息";
    public string SortBy { get; set; } = "名称";
    public bool Descending { get; set; } = false;
    public string FolderFirst { get; set; } = "靠前";
    public bool RememberFolderView { get; set; } = true;
    public string DateFormat { get; set; } = "短日期";
    public bool BinaryUnits { get; set; } = true;

    // 标签页和窗口
    public string TabPosition { get; set; } = "侧栏";
    public bool OneTabPerFolder { get; set; } = true;
    public string CloseLastTab { get; set; } = "关闭窗口";
    public string NewWindowTarget { get; set; } = "主页";
    public bool SingleWindow { get; set; } = true;

    // 侧栏和主页
    public bool SidebarHoverExpand { get; set; } = false;
    public bool TreeFollowFolder { get; set; } = false;
    public bool RecycleBinPinned { get; set; } = true;
    public bool HomeShowRecent { get; set; } = true;

    // 侧栏拖动分隔条记住的宽度（0 = 默认 232）
    public int SidebarWidth { get; set; } = 0;

    // 文件操作
    public string SameDiskCopyMode { get; set; } = "资源管理器风格";
    public bool QuickCopy { get; set; } = true;
    public bool QueueSameDisk { get; set; } = true;
    public bool VerifyCopy { get; set; } = false;
    public bool QuickRecycle { get; set; } = true;
    public bool DeleteConfirmation { get; set; } = false;
    public bool WarnExtensionChange { get; set; } = true;

    // 搜索
    public bool WholeComputerSearch { get; set; } = false;
    public string DefaultSearchScope { get; set; } = "此文件夹";
    public bool SearchHistory { get; set; } = true;
    public bool RememberFolders { get; set; } = true;
    public bool RememberCommands { get; set; } = true;

    // 右键菜单
    public bool ExpandMoreOptions { get; set; } = false;
    public string CopyPathStyle { get; set; } = "带引号";

    // 集成
    public bool IntegrateWithShell { get; set; } = false;
    public bool ReplaceWinE { get; set; } = false;
    public bool StartMenuEntry { get; set; } = false;

    // 收藏夹（右侧设置项与右键菜单共用，随设置持久化）
    public List<string> FavoritePaths { get; set; } = new();

    // 最近搜索词（最新在前）
    public List<string> SearchQueries { get; set; } = new();

    // 地址栏历史（Ctrl+G 前往文件夹下拉，最新在前）
    public List<string> PathHistory { get; set; } = new();

    // 搜索过的文件夹（「记住搜索过的文件夹」开关持久化，最新在前）
    public List<string> SearchFolders { get; set; } = new();

    // 命令面板最近命令 Id（RememberCommands 开关持久化后，列表本身也要随设置落盘）
    public List<string> RecentCommands { get; set; } = new();

    // 每个文件夹的视图模式（键为小写化路径，值为 list/grid）
    public Dictionary<string, string> FolderViews { get; set; } = new();

    // 用户手动添加的网络位置（UNC 或本地路径，网络区「+」持久化，最新在前）
    public List<string> CustomNetworkLocations { get; set; } = new();

    // 用户自定义快捷键（命令 Id → 规范键位串；空表=全部默认，设置页「快捷键编辑器」持久化）
    public Dictionary<string, string> KeyBindings { get; set; } = new();

    // 图标尺寸档位（网格/卡片视图）：小 / 中 / 大 / 超大
    public string IconSize { get; set; } = "中";

    // 文件标签（文件路径 → 逗号分隔的标签，随设置持久化，支持按标签筛选）
    public Dictionary<string, string> FileTags { get; set; } = new();

    // 收藏夹别名（路径 → 显示名，右键收藏夹项「重命名」持久化）
    public Dictionary<string, string> FavoriteAliases { get; set; } = new();

    public AppSettings Clone() => new()
    {
        SettingsVersion = SettingsVersion,
        Language = Language,
        StartWithWindows = StartWithWindows,
        ShowTrayIcon = ShowTrayIcon,
        RunInBackground = RunInBackground,
        IndexWarmup = IndexWarmup,
        PreferGpu = PreferGpu,
        Theme = Theme,
        AccentColor = AccentColor,
        BackgroundMaterial = BackgroundMaterial,
        BackgroundTint = BackgroundTint,
        Font = Font,
        UiScale = UiScale,
        ListDensity = ListDensity,
        SystemStyle = SystemStyle,
        ShowHiddenFiles = ShowHiddenFiles,
        HideDotFiles = HideDotFiles,
        ShowProtectedSystemFiles = ShowProtectedSystemFiles,
        ShowExtensions = ShowExtensions,
        ShowThumbnails = ShowThumbnails,
        ShowFolderSizes = ShowFolderSizes,
        SingleClickOpen = SingleClickOpen,
        HoverSelect = HoverSelect,
        CheckBoxes = CheckBoxes,
        PreviewPane = PreviewPane,
        DefaultView = DefaultView,
        SortBy = SortBy,
        Descending = Descending,
        FolderFirst = FolderFirst,
        RememberFolderView = RememberFolderView,
        DateFormat = DateFormat,
        BinaryUnits = BinaryUnits,
        TabPosition = TabPosition,
        OneTabPerFolder = OneTabPerFolder,
        CloseLastTab = CloseLastTab,
        NewWindowTarget = NewWindowTarget,
        SingleWindow = SingleWindow,
        SidebarHoverExpand = SidebarHoverExpand,
        TreeFollowFolder = TreeFollowFolder,
        RecycleBinPinned = RecycleBinPinned,
        HomeShowRecent = HomeShowRecent,
        SameDiskCopyMode = SameDiskCopyMode,
        QuickCopy = QuickCopy,
        QueueSameDisk = QueueSameDisk,
        VerifyCopy = VerifyCopy,
        QuickRecycle = QuickRecycle,
        DeleteConfirmation = DeleteConfirmation,
        WarnExtensionChange = WarnExtensionChange,
        WholeComputerSearch = WholeComputerSearch,
        DefaultSearchScope = DefaultSearchScope,
        SearchHistory = SearchHistory,
        RememberFolders = RememberFolders,
        RememberCommands = RememberCommands,
        ExpandMoreOptions = ExpandMoreOptions,
        CopyPathStyle = CopyPathStyle,
        IntegrateWithShell = IntegrateWithShell,
        ReplaceWinE = ReplaceWinE,
        StartMenuEntry = StartMenuEntry,
        // 反序列化可能把集合写成 null（旧 JSON/手工编辑），Clone 必须容忍，否则快照/撤销直接 NRE。
        FavoritePaths = FavoritePaths is null ? new() : new List<string>(FavoritePaths),
        SearchQueries = SearchQueries is null ? new() : new List<string>(SearchQueries),
        PathHistory = PathHistory is null ? new() : new List<string>(PathHistory),
        SearchFolders = SearchFolders is null ? new() : new List<string>(SearchFolders),
        RecentCommands = RecentCommands is null ? new() : new List<string>(RecentCommands),
        FolderViews = FolderViews is null ? new() : new Dictionary<string, string>(FolderViews),
        KeyBindings = KeyBindings is null ? new() : new Dictionary<string, string>(KeyBindings),
        CustomNetworkLocations = CustomNetworkLocations is null ? new() : new List<string>(CustomNetworkLocations),
        IconSize = IconSize,
        FileTags = FileTags is null ? new() : new Dictionary<string, string>(FileTags),
        FavoriteAliases = FavoriteAliases is null ? new() : new Dictionary<string, string>(FavoriteAliases),
    };

    /// <summary>把当前实例恢复为首次启动默认值（含收藏夹与历史的清空）。</summary>
    public void ResetToDefaults()
    {
        AppSettings defaults = new();
        foreach (System.Reflection.PropertyInfo property in typeof(AppSettings).GetProperties())
        {
            if (!property.CanRead || !property.CanWrite) continue;
            object? value = property.GetValue(defaults);
            if (value is List<string> list) value = new List<string>(list);
            else if (value is Dictionary<string, string> dict) value = new Dictionary<string, string>(dict);
            property.SetValue(this, value);
        }
        SettingsVersion = 3;
    }
}
