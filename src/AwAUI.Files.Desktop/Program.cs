using System;
using System.IO;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Platform;
using AwAUI.Themes.Fluent;
using AwAUI.UI;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using AwAUI.Files.Desktop;
using AwAUI.Files.UI;
using WindowHitTestKind = AwAUI.Platform.WindowHitTestKind;

// 程序内搜索基准：--bench-search [关键词]  走 UI 同一条 FileIndex 路径，Stopwatch 计时，
// 报告写到 %LOCALAPPDATA%\AwAUI.Files\search-bench.log 并打印到控制台，随后退出（不启 GUI）。
int benchFlag = Array.IndexOf(args, "--bench-search");
if (benchFlag >= 0)
{
    string? benchQuery = benchFlag + 1 < args.Length && !args[benchFlag + 1].StartsWith("--")
        ? args[benchFlag + 1] : null;
    string report = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AwAUI.Files", "search-bench.log");
    var bench = SearchBenchmark.RunWholeComputer(benchQuery, randomWord: benchQuery is null, cachePath: report);
    string text = SearchBenchmark.FormatReport(bench);
    Console.WriteLine(text);
    Console.WriteLine("报告已写入：" + report);
    return 0;
}

// 后台运行开启时必须用显式退出策略：关窗隐藏到托盘后仍保持进程，只有托盘「退出」才真正结束。
// 读设置发生在 host 创建前，纯文件 IO，不触碰平台 API。
AppSettings startupSettings = SettingsStore.Load();

// 渲染后端：默认软件渲染（PreferGpu=false）。真机实测 GPU 模式加载厂商驱动并分配约 180MB 私有
// 显存/缓冲区，进程私有内存 243MB；软件渲染仅 66MB，且启动更快、搜索是纯 Core 不受影响。
// 命令行 --gpu / --software 优先于设置，便于诊断对比；设置页「使用 GPU 加速」开关持久化选择。
bool preferGpu = startupSettings.PreferGpu;
int gpuFlag = Array.IndexOf(args, "--gpu");
int swFlag = Array.IndexOf(args, "--software");
if (gpuFlag >= 0) preferGpu = true;
else if (swFlag >= 0) preferGpu = false;
ShutdownMode shutdown = startupSettings.RunInBackground
    ? ShutdownMode.OnExplicitShutdown
    : ShutdownMode.OnLastWindowClose;

return AwAppBuilder.Create()
    .UsePlatformDetect()
    .UseGpuRenderer(preferGpu)
    .UseDefaultTextEngine()
    .UseShutdownMode(shutdown)
    .ConfigureHost((host, desktopContext) =>
    {
        FilesApplication.HostPlatform = desktopContext.Platform;
        // 原生 Shell 图标：懒安装——第一次真正渲染文件列表图标时才创建 ShellIconHost。
        // 加载它会连带加载 TortoiseSVN 等 shell 扩展（真机约 23MB 私有内存），启动主页无需图标，
        // 延后到用户进入文件夹既满足启动内存指标、又保留文件类型图标与 SVN/Git 角标。
        // --no-icons 诊断/极限省内存开关：完全跳过，UI 回退内置 SVG（失去类型图标与角标）。
        bool noIcons = Array.IndexOf(args, "--no-icons") >= 0;
        if (OperatingSystem.IsWindows() && !noIcons)
            ShellIconProvider.InstallLazy(() => new ShellIconHost().Install());
        host.UseFluentTheme();
        FluentTheme.SetVariant(host.Root, FluentThemeVariant.Light);
        FluentTheme.SetCompact(host.Root, compact: false);
    })
    .Run<FilesApplication>(args);

public sealed class FilesApplication : Application
{
    /// <summary>由 ConfigureHost 捕获（Lifetime 上无公开 Platform 属性），供系统集成宿主使用。</summary>
    internal static AwAUI.Platform.PlatformBackend? HostPlatform { get; set; }
    static SystemIntegrationHost? _integration;

    public override void OnFrameworkInitializationCompleted()
    {
        InstallGlobalExceptionHandlers();
        switch (Lifetime)
        {
            case DesktopApplicationLifetime desktop:
                var window = new Window(new WindowOptions
                {
                    Title = "AwAUI.Files",
                    Size = new Size(1280, 800),
                    Decorations = WindowDecorations.None,
                });
                // 这些委托由窗口原生消息循环直接调用，异常逃逸会击穿到原生层导致进程崩溃。
                // 原生回调边界一律自行兜底，异常逃逸会击穿到原生层。
                window.NonClientHitTest = point =>
                {
                    try { return HitTest(point, window.ClientSize); }
                    catch { return WindowHitTestKind.Client; }
                };
                window.Content = new App(
                    () => Safe(() => window.WindowState = WindowState.Minimized),
                    () => Safe(() => window.WindowState = window.WindowState == WindowState.Maximized
                        ? WindowState.Normal
                        : WindowState.Maximized),
                    () => Safe(window.Close),
                    () => Safe(() => window.BeginDragMove()));
                desktop.MainWindow = window;

                // 系统集成：托盘/后台/背景材质。Startup 设置只写盘，真机写入由 Desktop 启动时统一应用。
                try
                {
                    if (HostPlatform is not null)
                    {
                        _integration = new SystemIntegrationHost(HostPlatform, window, () => Safe(() =>
                        {
                            window.Show();
                            window.BringToFront();
                        }), SettingsStore.Load());
                        _integration.Start();
                        desktop.ShutdownRequested += _ =>
                        {
                            try { _integration?.Dispose(); } catch { /* 退出链上的清理失败必须吞掉 */ }
                            _integration = null;
                        };
                        SystemIntegration.ApplyAll(SettingsStore.Load(),
                            new SystemIntegration.RegistryWriter(), new SystemIntegration.StartMenuWriter());
                    }
                }
                catch (Exception ex) { LogCrash("SystemIntegration", ex); }
                break;
            case SingleViewApplicationLifetime singleView:
                singleView.MainView = new App();
                break;
        }
    }

    static void Safe(Action action)
    {
        try { action(); }
        catch (Exception ex) { LogCrash("Safe", ex); } // 原生回调边界：绝不向原生消息循环抛异常，但留痕
    }

    // 进程级异常兜底：
    // AppDomain.UnhandledException 捕获其它兜底漏掉的后台线程异常，TaskScheduler.UnobservedTaskException
    // 捕获未被 await/ContinueWith 观察的任务异常——此前这类异常静默崩进程且无日志，用户无从排障。
    // FirstChanceException 代价高（每次 throw 都触发），仅用环形计数不写盘，避免拖慢正常流程。
    static void InstallGlobalExceptionHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash("AppDomain.UnhandledException", e.ExceptionObject as Exception,
                "IsTerminating=" + e.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogCrash("TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved(); // 防止二次升级为 UnhandledException
        };
    }

    static readonly object CrashLogLock = new();
    static string CrashLogPath
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(root)) root = AppContext.BaseDirectory;
            return Path.Combine(root, "AwAUI.Files", "crash.log");
        }
    }

    /// <summary>把异常摘要写到 crash.log（追加、限额），任何写盘失败都吞掉——崩溃处理器绝不能再抛。</summary>
    static void LogCrash(string mechanism, Exception? exception, string? extra = null)
    {
        try
        {
            lock (CrashLogLock)
            {
                string path = CrashLogPath;
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string line = "[" + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + mechanism
                    + " | " + (exception?.GetType().Name ?? "unknown") + ": " + (exception?.Message ?? "")
                    + (string.IsNullOrEmpty(extra) ? "" : " | " + extra)
                    + Environment.NewLine
                    + (exception?.StackTrace ?? "") + Environment.NewLine;
                File.AppendAllText(path, line);
                // 简单限额：超过 1MB 时截断保留尾部，避免崩溃循环把日志撑爆。
                var info = new FileInfo(path);
                if (info.Length > 1024L * 1024)
                {
                    string tail = File.ReadAllText(path);
                    int keep = tail.Length - 512 * 1024;
                    if (keep > 0) File.WriteAllText(path, tail.Substring(keep));
                }
            }
        }
        catch { /* 崩溃处理链上的写盘失败必须吞掉 */ }
    }

    // Decorations=None 后由窗口自己判定非客户区。
    // 关键：标题栏必须整体返回 Client，绝不能返回 Caption。Caption(=HTCAPTION) 会把鼠标按下
    // 交给系统拖窗，导致标题栏里的搜索框/导航按钮/自绘 tab 全部收不到点击（用户实测"点不了"）。
    // 窗口拖动改由 UI 层标题栏空白区的 @onpointerdown → window.BeginDragMove() 完成。
    // 四边/四角仍交给系统缩放。
    static WindowHitTestKind HitTest(Point point, Size client)
    {
        const double edge = 8;
        double x = point.X;
        double y = point.Y;
        bool left = x < edge;
        bool right = x > client.Width - edge;
        bool top = y < edge;
        bool bottom = y > client.Height - edge;
        if (top && left) return WindowHitTestKind.ResizeNorthWest;
        if (top && right) return WindowHitTestKind.ResizeNorthEast;
        if (bottom && left) return WindowHitTestKind.ResizeSouthWest;
        if (bottom && right) return WindowHitTestKind.ResizeSouthEast;
        if (left) return WindowHitTestKind.ResizeWest;
        if (right) return WindowHitTestKind.ResizeEast;
        if (top) return WindowHitTestKind.ResizeNorth;
        if (bottom) return WindowHitTestKind.ResizeSouth;
        return WindowHitTestKind.Client;
    }
}
