using System;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 原生 Shell 图标桥（write-only 注入 + read 消费）。
/// Desktop 启动时注入 Windows 实现（SHGetFileInfo / IShellItemImageFactory，返回 PNG 字节），
/// UI 层在列表/网格/详情渲染时消费；未注入（headless / 非 Windows / 测试）时 IsAvailable=false，
/// UI 自动回退到自绘 SVG 矢量图标，保证零回归、可在 headless 下测试。
///
/// 依赖方向：本类在 Core，UI 与 Desktop 都能引用；真正的平台调用留在 Desktop，UI 不碰平台 API。
///
/// 懒安装：Windows 上加载 Shell 图标实现会连带加载 TortoiseSVN 等 shell 扩展（真机约 23MB 私有内存）。
/// 首页/首次启动不渲染文件列表，无需图标。故支持 InstallLazy(factory)——只在第一次真正取图标时
/// 才创建平台实现；IsAvailable 对懒安装返回 true 让 UI 走图标通道（首次会触发一次安装）。
/// </summary>
public static class ShellIconProvider
{
    /// <summary>path → 主图标 PNG 字节；size 为期望边长（像素）；isDirectory 提示按文件夹取图标。</summary>
    static Func<string, int, bool, byte[]?>? _icon;

    /// <summary>path → overlay（SVN/Git/共享等）PNG 字节；无角标返回 null。</summary>
    static Func<string, int, bool, byte[]?>? _overlay;

    /// <summary>懒安装工厂：第一次取图标时才创建平台实现，避免启动期加载 shell 扩展。</summary>
    static Action? _lazyFactory;

    /// <summary>是否已有可用的平台图标实现。懒安装未触发时返回 false，UI 走 SVG——
    /// 保证启动/主页阶段绝不加载 shell 扩展；进入文件夹时由 EnsureInstalledNow 立即激活。</summary>
    public static bool IsAvailable => _icon is not null;

    /// <summary>由 Desktop 在启动时注入实现；重复注入以最后一次为准（设置热切场景）。</summary>
    public static void Install(Func<string, int, bool, byte[]?>? icon, Func<string, int, bool, byte[]?>? overlay)
    {
        _lazyFactory = null;
        _icon = icon;
        _overlay = overlay;
    }

    /// <summary>由 Desktop 注入懒安装工厂：第一次 Icon/Overlay 调用时才真正构建平台实现。</summary>
    public static void InstallLazy(Action factory)
    {
        _icon = null;
        _overlay = null;
        _lazyFactory = factory;
    }

    /// <summary>立即激活懒安装的平台实现（进入真实文件夹时调用）。幂等。</summary>
    public static void EnsureInstalledNow()
    {
        var factory = _lazyFactory;
        if (factory is null) return;
        _lazyFactory = null; // 先清空，避免重入；工厂内部会调用 Install 填入真实委托。
        try { factory(); }
        catch { /* 平台实现创建失败：保持未注入，UI 回退 SVG */ }
    }

    /// <summary>取主图标 PNG；未注入/失败一律返回 null，调用方回退 SVG。
    /// 懒安装未激活时不自动触发——由进入文件夹时 EnsureInstalledNow 显式激活，
    /// 避免任何隐蔽调用路径在启动期意外加载 shell 扩展。</summary>
    public static byte[]? Icon(string? path, int size, bool isDirectory)
    {
        if (string.IsNullOrWhiteSpace(path) || _icon is null) return null;
        try { return _icon(path, size, isDirectory); }
        catch { return null; }
    }

    /// <summary>取 overlay PNG；未注入/无角标/失败返回 null。同样不自动触发懒安装。</summary>
    public static byte[]? Overlay(string? path, int size, bool isDirectory)
    {
        if (string.IsNullOrWhiteSpace(path) || _overlay is null) return null;
        try { return _overlay(path, size, isDirectory); }
        catch { return null; }
    }
}
