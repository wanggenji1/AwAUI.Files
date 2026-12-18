using System;
using System.Collections.Generic;
using System.Globalization;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 轻量 UI 本地化：设置页与导航的高频文案中英对照表。
/// 「语言」设置真实生效路径：设 CurrentUICulture + UI 根节点 lang-zh/lang-en class，
/// 文案经 <see cref="T"/> 取词；未收录的提示性文案保持中文（诚实降级，不伪造翻译）。
/// </summary>
public static class UiLocalization
{
    static readonly Dictionary<string, string> En = new(StringComparer.Ordinal)
    {
        // 设置分类
        ["常规"] = "General", ["外观"] = "Appearance", ["浏览"] = "Browse",
        ["标签页和窗口"] = "Tabs & Windows", ["侧栏和主页"] = "Sidebar & Home",
        ["文件操作"] = "File Operations", ["搜索"] = "Search", ["右键菜单"] = "Context Menu",
        ["快捷键"] = "Keyboard", ["集成"] = "Integration", ["关于"] = "About",
        // 设置组
        ["语言与启动"] = "Language & Startup", ["设置数据"] = "Settings Data",
        ["颜色"] = "Colors", ["字体与布局"] = "Font & Layout", ["显示"] = "Display",
        ["点击"] = "Click", ["查看和排序"] = "View & Sort", ["详细信息"] = "Details",
        ["标签页"] = "Tabs", ["窗口"] = "Windows", ["侧栏"] = "Sidebar", ["主页"] = "Home",
        ["复制"] = "Copy", ["删除"] = "Delete", ["菜单"] = "Menu", ["系统"] = "System",
        // 高频设置项
        ["语言"] = "Language", ["开机启动"] = "Start with Windows",
        ["在通知区域显示图标"] = "Show tray icon", ["关闭窗口后继续后台运行"] = "Run in background",
        ["主题"] = "Theme", ["强调色"] = "Accent color", ["背景材质"] = "Background material",
        ["背景色调"] = "Background tint", ["字体"] = "Font", ["界面缩放"] = "UI scale",
        ["列表密度"] = "List density", ["系统风格"] = "System style",
        ["图标尺寸（网格/卡片）"] = "Icon size (Grid/Card)",
        ["默认视图"] = "Default view", ["排序依据"] = "Sort by", ["降序"] = "Descending",
        ["显示隐藏项"] = "Show hidden items", ["显示已知文件扩展名"] = "Show file extensions",
        ["记住每个文件夹的视图"] = "Remember folder view",
        ["备份设置"] = "Backup settings", ["导入设置"] = "Import settings",
        ["重置全部设置"] = "Reset all settings", ["检查更新"] = "Check for updates",
        ["用本程序打开文件夹"] = "Open folders with this app",
        ["Win+E 也打开本程序"] = "Replace Win+E", ["添加开始菜单项"] = "Add Start menu entry",
        ["同盘默认动作"] = "Same-disk default action", ["快速复制"] = "Quick copy",
        ["同盘操作排队"] = "Queue same-disk operations", ["复制后校验"] = "Verify after copy",
        ["启用整电脑搜索"] = "Enable whole-computer search", ["默认搜索范围"] = "Default search scope",
        // 选项值
        ["跟随系统"] = "System default", ["简体中文"] = "Simplified Chinese", ["English"] = "English",
        ["跟随强调色"] = "Follow accent", ["无"] = "None", ["自动"] = "Auto",
        ["浅色"] = "Light", ["深色"] = "Dark", ["蓝色"] = "Blue", ["橙色"] = "Orange",
        ["紫色"] = "Purple", ["绿色"] = "Green", ["小"] = "Small", ["中"] = "Medium",
        ["大"] = "Large", ["超大"] = "Extra large", ["详细信息"] = "Details",
        ["列表"] = "List", ["网格"] = "Grid", ["平铺"] = "Tiles", ["卡片"] = "Cards",
        ["时间线"] = "Timeline", ["名称"] = "Name", ["修改日期"] = "Modified",
        ["类型"] = "Type", ["大小"] = "Size", ["紧凑"] = "Compact", ["标准"] = "Standard",
        ["宽松"] = "Relaxed", ["系统默认"] = "System default", ["微软雅黑"] = "Microsoft YaHei",
        ["总是复制"] = "Always copy", ["总是移动"] = "Always move", ["资源管理器风格"] = "Explorer style",
        ["Windows"] = "Windows", ["macOS"] = "macOS", ["Linux"] = "Linux",
    };

    /// <summary>返回当前生效语言键：zh / en。跟随系统时按 CurrentUICulture 两字符码判定。</summary>
    public static string EffectiveLanguage(string setting)
    {
        if (setting == "English") return "en";
        if (setting == "简体中文") return "zh";
        string two = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return two.Equals("zh", StringComparison.OrdinalIgnoreCase) ? "zh" : "en";
    }

    /// <summary>按语言翻译；未收录或中文模式返回原文。</summary>
    public static string T(string text, string language) =>
        language == "en" && En.TryGetValue(text, out string? value) ? value : text;

    /// <summary>把语言设置应用为进程 UI Culture（影响日期/数字格式与时间字符串）。</summary>
    public static void ApplyCulture(string setting)
    {
        CultureInfo culture = setting switch
        {
            "English" => CultureInfo.GetCultureInfo("en-US"),
            "简体中文" => CultureInfo.GetCultureInfo("zh-CN"),
            _ => CultureInfo.InstalledUICulture,
        };
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
