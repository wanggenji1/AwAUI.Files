using System;
using System.IO;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;

namespace AwAUI.Files.Desktop;

/// <summary>
/// 宿主级系统集成：托盘图标、关闭后后台运行、窗口背景材质。
/// 这些能力依赖 PlatformBackend / Window 实例，必须放在 Desktop 工程（共享 UI 层不可直接调平台 API）。
/// 所有平台调用均以 GetService 可空 + try/catch 兜底，headless/非 Windows 自动降级不崩。
/// </summary>
internal sealed class SystemIntegrationHost : IDisposable
{
    readonly PlatformBackend _platform;
    readonly Window _window;
    readonly Action _showWindow;
    TrayIcon? _tray;
    NativeMenu? _trayMenu;
    AppSettings _settings;
    FileSystemWatcher? _settingsWatcher;

    public SystemIntegrationHost(PlatformBackend platform, Window window, Action showWindow, AppSettings settings)
    {
        _platform = platform;
        _window = window;
        _showWindow = showWindow;
        _settings = settings;
    }

    public void Start()
    {
        ApplyBackdrop();
        if (_settings.ShowTrayIcon) SetupTray();
        _window.ClosingRequested += OnClosingRequested;
        WatchSettings();
    }

    /// <summary>
    /// 监听 settings.json 变化，让设置页修改托盘/后台/背景材质后即时生效（不必重启）。
    /// 共享 UI 层只管 PersistSettings 写盘，宿主层在此感知，避免 UI 直接调平台 API。
    /// </summary>
    void WatchSettings()
    {
        try
        {
            string path = SettingsStore.SettingsPath;
            string? dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            _settingsWatcher = new FileSystemWatcher(dir, Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };
            _settingsWatcher.Changed += (_, _) => ReloadFromDisk();
            _settingsWatcher.Created += (_, _) => ReloadFromDisk();
            _settingsWatcher.Renamed += (_, _) => ReloadFromDisk();
            _settingsWatcher.EnableRaisingEvents = true;
        }
        catch { /* 监听失败不影响功能，仅失去即时生效 */ }
    }

    void ReloadFromDisk()
    {
        try
        {
            // 原子写会产生 .tmp+Move，Changed 事件可能在写入中途到达；稍等再读，避免读到半截 JSON。
            System.Threading.Thread.Sleep(60);
            ReloadSettings(SettingsStore.Load());
        }
        catch { /* 设置重载失败保持原状 */ }
    }

    /// <summary>窗口背景材质（Mica/MicaAlt/Acrylic/Auto/None），设置即时生效。</summary>
    public void ApplyBackdrop()
    {
        try
        {
            WindowBackdrop backdrop = _settings.BackgroundMaterial switch
            {
                "Mica" => WindowBackdrop.Mica,
                "Mica Alt" => WindowBackdrop.MicaAlt,
                "Acrylic" => WindowBackdrop.Acrylic,
                "自动" => WindowBackdrop.Auto,
                "无" => WindowBackdrop.None,
                _ => WindowBackdrop.Auto,
            };
            _window.Backdrop = backdrop;
        }
        catch { /* 平台不支持 backdrop 时静默降级 */ }
    }

    public void ReloadSettings(AppSettings settings)
    {
        _settings = settings;
        ApplyBackdrop();
        if (_settings.ShowTrayIcon) SetupTray();
        else DestroyTray();
    }

    void OnClosingRequested(WindowClosingEventArgs e)
    {
        if (!_settings.RunInBackground || e.Reason != WindowCloseReason.UserClosing) return;
        e.Cancel = true;
        try { _window.Hide(); } catch { /* 隐藏失败则退回普通关闭 */ e.Cancel = false; }
    }

    void SetupTray()
    {
        if (_tray is not null) return;
        try
        {
            TrayIconProvider? provider = _platform.GetService<TrayIconProvider>();
            if (provider is null) return;
            _tray = provider.Create();
            _tray.ToolTip = "AwAUI.Files 文件管理器";
            _tray.Title = "AwAUI.Files";
            _tray.ClickBehavior = TrayIconClickBehavior.ClickOpensActionRightClickOpensMenu;
            _trayMenu = new NativeMenu();
            _trayMenu.Items.Add(new NativeMenuItem("显示主窗口", _showWindow));
            _trayMenu.Items.Add(NativeMenuItem.Separator());
            _trayMenu.Items.Add(new NativeMenuItem("退出", _platform.Exit));
            _trayMenu.NotifyChanged();
            _tray.Menu = _trayMenu;
            _tray.Clicked += _showWindow;
            _tray.IsVisible = true;
        }
        catch { DestroyTray(); }
    }

    void DestroyTray()
    {
        try
        {
            if (_tray is not null) { _tray.IsVisible = false; _tray.Dispose(); }
        }
        catch { /* 托盘拆除失败不影响退出 */ }
        _tray = null;
        _trayMenu = null;
    }

    /// <summary>显示窗口时若托盘存在则更新提示（占位，保留扩展点）。</summary>
    public void NotifyShown()
    {
        if (_tray is not null) try { _tray.ToolTip = "AwAUI.Files"; } catch { }
    }

    public void Dispose()
    {
        try { _window.ClosingRequested -= OnClosingRequested; } catch { }
        try { _settingsWatcher?.Dispose(); } catch { }
        DestroyTray();
    }
}
