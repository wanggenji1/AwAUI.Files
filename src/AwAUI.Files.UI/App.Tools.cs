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
    void BeginBatchRename()
    {
        if (_selectedPaths.Value.Count == 0) { ShowToast("请先选择要重命名的文件", isError: true); return; }
        _batchPrefix.Value = "";
        _batchStart.Value = "1";
        _batchRenameOpen.Value = true;
    }


    void CommitBatchRename()
    {
        _batchRenameOpen.Value = false;
        if (!int.TryParse(_batchStart.Value, out int start) || start < 0) { ShowToast("起始编号必须是非负整数", isError: true); return; }
        var plans = BatchRenameService.BuildPlan(_selectedPaths.Value, _batchPrefix.Value, start, 2);
        string[] errors = BatchRenameService.Validate(plans);
        if (errors.Length > 0)
        {
            ShowToast("批量重命名已取消：" + errors[0] + (errors.Length > 1 ? " 等 " + errors.Length + " 项冲突" : ""), isError: true);
            return;
        }
        if (plans.Length == 0) { ShowToast("没有可重命名的文件"); return; }
        var result = BatchRenameService.Apply(plans);
        InvalidateTreeCache(plans.Select(p => p.Source).ToArray());
        ClearSelection();
        Refresh();
        string summary = "已批量重命名 " + result.Renamed + " 项" + (result.Errors.Count > 0 ? "，失败 " + result.Errors.Count + " 项" : "");
        _status.Value = summary;
        ShowToast(summary, result.Errors.Count > 0);
    }

    // ---- 打开方式 / 终端（BCL Process，UI 层只负责选文件与提示）----


    void OpenWithSelected(FileEntry? entry)
    {
        FileEntry? target = entry ?? FindSelected();
        if (target is null || target.IsDirectory) { ShowToast("请选择一个文件", isError: true); return; }
        _openWithEntry = target;
    }


    string[] OpenWithPrograms() => ExternalTools.KnownPrograms();


    void OpenWithNotepad(FileEntry? entry)
    {
        FileEntry? target = entry ?? FindSelected();
        if (target is null || target.IsDirectory) { ShowToast("请选择一个文件", isError: true); return; }
        bool ok = ExternalTools.OpenWith("notepad.exe", target.FullPath);
        _status.Value = ok ? "已用记事本打开：" + target.Name : "打开失败（记事本不可用）";
        ShowToast(_status.Value, !ok);
    }


    void ApplyOpenWith(string program)
    {
        FileEntry? entry = _openWithEntry;
        _openWithEntry = null;
        if (entry is null) return;
        bool ok = ExternalTools.OpenWith(program, entry.FullPath);
        _status.Value = ok ? "已用 " + Path.GetFileName(program) + " 打开：" + entry.Name : "打开失败：" + program;
        ShowToast(_status.Value, !ok);
    }


    async void PickOpenWithProgram()
    {
        FileEntry? entry = _openWithEntry;
        if (entry is null) return;
        var storage = Root?.StorageProvider;
        if (storage is null) { ShowToast("当前平台不支持文件选择器", isError: true); return; }
        var options = new FilePickerOptions { Title = "选择打开程序", AllowMultiple = false };
        options.FileTypes.Add(new FilePickerFileType("可执行文件") { Patterns = { "*.exe" } });
        StorageFile? exe = await storage.OpenFileAsync(options);
        if (exe is null || !UiAlive) return;
        ApplyOpenWith(exe.Path);
    }


    void OpenTerminalHere()
    {
        string dir = Directory.Exists(_path.Peek()) ? _path.Peek() : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        bool ok = ExternalTools.OpenTerminal(dir);
        _status.Value = ok ? "已在终端中打开：" + dir : "无法打开终端（当前平台不支持或未安装终端）";
        ShowToast(_status.Value, !ok);
    }

    // ---- 压缩 / 解压 ----


    void CompressSelection()
    {
        string[] sources = _selectedPaths.Value.Count > 0 ? _selectedPaths.Value.ToArray()
            : (FindSelected() is FileEntry one ? new[] { one.FullPath } : Array.Empty<string>());
        if (sources.Length == 0) { ShowToast("请先选择要压缩的文件或文件夹", isError: true); return; }
        string? zip = ZipService.Compress(sources, _path.Peek());
        _status.Value = zip is null ? "压缩失败" : "已压缩：" + Path.GetFileName(zip);
        ShowToast(_status.Value, zip is null);
        if (zip is not null) { InvalidateTreeCache(new[] { zip }); Refresh(); }
    }


    void ExtractZipSelected(FileEntry? entry)
    {
        FileEntry? target = entry ?? FindSelected();
        if (target is null || !ZipService.IsZip(target.FullPath)) { ShowToast("请选择一个 .zip 文件", isError: true); return; }
        string? dir = ZipService.Extract(target.FullPath, Path.GetDirectoryName(target.FullPath) ?? _path.Peek());
        _status.Value = dir is null ? "解压失败（文件损坏或目标不可写）" : "已解压到：" + dir;
        ShowToast(_status.Value, dir is null);
        if (dir is not null) { InvalidateTreeCache(new[] { dir }); Refresh(); }
    }

    // ---- 多窗口：按 NewWindowTarget/SingleWindow 设置打开新窗口 ----


    void OpenNewWindow()
    {
        if (GetBool("SingleWindow")) { ShowToast("单窗口模式已开启，请到 设置→标签页和窗口 关闭", isError: true); return; }
        var manager = WindowManager;
        if (manager is null || !manager.SupportsMultipleWindows) { ShowToast("当前平台不支持多窗口", isError: true); return; }
        string target = GetSettingText("NewWindowTarget", "主页");
        bool isHome = target == "主页";
        string path = target switch
        {
            "当前文件夹" => _path.Peek(),
            "上一个文件夹" => GoBackTarget(),
            _ => DirectoryScanner.GetInitialPath(),
        };
        string key = "files-window-" + Guid.NewGuid().ToString("N");
        // 官方范式：OpenOrActivate 创建具名窗口（重复 key 会激活已有窗口），窗口内容为新 App 实例。
        WindowManager?.OpenOrActivate(key, () => new Window(new WindowOptions
        {
            Title = "AwAUI.Files",
            Size = new Size(1280, 800),
            Decorations = WindowDecorations.None,
            StartupLocation = WindowStartupLocation.CenterOwner,
        })
        {
            Content = new App(initialPath: isHome ? null : path),
        }, owner: HostWindow);
        _status.Value = "已在新窗口打开：" + (isHome ? "主页" : path);
        ShowToast(_status.Value);
    }


    string GoBackTarget()
    {
        FileTab? tab = _tabs.Value.FirstOrDefault(t => t.Id == _activeTabId.Value);
        if (tab is null || tab.History.Count < 2) return _path.Peek();
        return tab.History[tab.History.Count - 2];
    }

    // ---- 照片时间线分组 ----


}