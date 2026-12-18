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
    static string LeafName(string path)
    {
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }


    bool TreeIsExpanded(string path) => _treeExpanded.Value.Contains(path);


    void ToggleStagingTree() => _stagingTreeOpen.Value = !_stagingTreeOpen.Value;


    void ToggleNetworkTree() => _networkTreeOpen.Value = !_networkTreeOpen.Value;

    void ToggleFavorites() => _favoritesOpen.Value = !_favoritesOpen.Value;

    // ---- 网络位置：添加 / 移除（自定义项随设置持久化，见 AppSettings.CustomNetworkLocations）----


    void ReloadNetworkLocations()
    {
        _networkLocations = NetworkLocations.Merge(NetworkLocations.List(), (_settings.CustomNetworkLocations ?? new()).ToArray());
    }


    void BeginAddNetworkLocation() => OpenNetworkDialog();


    void OpenNetworkDialog()
    {
        _networkTreeOpen.Value = true;
        _netDialogOpen.Value = true;
        _netMessage.Value = "";
        _netMountCommand.Value = "";
        _netKind.Value = "共享文件夹";
        _netServer.Value = "";
        _netShare.Value = "";
        _netPath.Value = "";
        _netDrive.Value = "";
        _netUser.Value = "";
        _netPassword.Value = "";
        _netRemember.Value = false;
        _netFirstInputRef.Current?.Focus();
    }


    void CloseNetworkDialog()
    {
        _netDialogOpen.Value = false;
        _netPassword.Value = ""; // 密码不驻留内存/设置
    }


    static string[] NetKinds() => new[] { "共享文件夹", "SFTP", "WebDAV" };


    string NetKindTabClass(string kind) => kind == _netKind.Value

        ? "net-tab net-tab-active" : "net-tab";


    void OnNetFieldKeyDown(KeyEvent e)
    {
        e.StopPropagation();
        if (e.Key == "Enter") ConnectNetworkShare();
        else if (e.Key == "Escape") CloseNetworkDialog();
    }


    NetworkShareRequest CurrentNetRequest()
    {
        NetworkShareKind kind = _netKind.Value switch
        {
            "SFTP" => NetworkShareKind.Sftp,
            "WebDAV" => NetworkShareKind.WebDav,
            _ => NetworkShareKind.SharedFolder,
        };
        return new NetworkShareRequest(kind, _netServer.Value, _netShare.Value, _netPath.Value,
            _netDrive.Value, _netUser.Value, _netPassword.Value, _netRemember.Value);
    }


    void ConnectNetworkShare()
    {
        NetworkShareResult result = NetworkShareService.Connect(CurrentNetRequest());
        _netMessage.Value = result.Message;
        _netMountCommand.Value = result.MapCommand ?? "";
        if (!result.Ok || string.IsNullOrWhiteSpace(result.Location))
        {
            ShowToast(result.Message, isError: true);
            return;
        }

        // 位置写入自定义网络列表并持久化；密码绝不写入设置文件。
        var list = new List<string>(_settings.CustomNetworkLocations ?? new());
        list.RemoveAll(p => string.Equals(PathSafety.NormalizeKey(p), PathSafety.NormalizeKey(result.Location), StringComparison.Ordinal));
        list.Insert(0, result.Location);
        _settings.CustomNetworkLocations = list;
        PersistSettings();
        ReloadNetworkLocations();
        Refresh();
        ShowToast(result.Message);

        // 共享文件夹映射成功且目录可达时直接进入该位置。
        if (_netKind.Value == "共享文件夹" && Directory.Exists(result.Location))
        {
            CloseNetworkDialog();
            Navigate(result.Location);
        }
    }


    void CopyNetMountCommand()
    {
        if (_netMountCommand.Value.Length > 0) CopyTextToClipboard(_netMountCommand.Value);
    }

    // ---- 重复文件查找 ----


    void OpenDuplicateFinder()
    {
        _dupOpen.Value = true;
        _dupGroups.Value = Array.Empty<DuplicateGroup>();
        _dupMessage.Value = "点击「开始扫描」查找当前文件夹内的重复文件";
    }


    void CloseDuplicateFinder() => _dupOpen.Value = false;


    void ScanDuplicates()
    {
        if (_dupScanning.Value) return;
        _dupScanning.Value = true;
        _dupMessage.Value = "正在扫描…";
        _dupGroups.Value = Array.Empty<DuplicateGroup>();
        // 哈希计算在后台线程，完成回 UI 线程一次性替换 State（不可变数组，符合性能护栏）。
        string dir = _virtualFolder.Value.Length == 0 ? _path.Peek() : "";
        if (dir.Length == 0 || !Directory.Exists(dir))
        {
            _dupScanning.Value = false;
            _dupMessage.Value = "请先打开一个真实文件夹再扫描";
            return;
        }
        FileEntry[] snapshot = _entries.Peek();
        Task.Run(() =>
        {
            try { return DuplicateFinder.Find(snapshot); }
            catch { return Array.Empty<DuplicateGroup>(); }
        }).ContinueWith(t =>
        {
            if (!UiAlive) return;
            _dupScanning.Value = false;
            DuplicateGroup[] groups = t.Result;
            _dupGroups.Update(_ => groups);
            long wasted = 0;
            foreach (var g in groups) wasted += g.WastedBytes;
            _dupMessage.Value = "扫描完成：" + groups.Length + " 组重复，可释放 " + FileSizeFormatter.Format(wasted);
        }, TaskScheduler.Default);
    }


    void DeleteDuplicate(DuplicateGroup group, int index)
    {
        if (index <= 0 || index >= group.Files.Length) return;
        string path = group.Files[index].FullPath;
        bool recycled = RecycleBin.IsSupported && RecycleBin.MoveToRecycleBin(new[] { path });
        if (!recycled)
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ShowToast("删除失败：" + e.Message, isError: true);
                return;
            }
        }
        if (recycled) RecordDeletionForUndo(new[] { path });
        ShowToast((recycled ? "已移到回收站：" : "已删除：") + Path.GetFileName(path));
        ScanDuplicates(); // 重新扫描刷新分组
    }


    void DeleteAllDuplicateCopies()
    {
        string[] paths = DuplicateFinder.PathsToDelete(_dupGroups.Value);
        if (paths.Length == 0) { ShowToast("没有可删除的副本"); return; }
        bool recycled = RecycleBin.IsSupported && RecycleBin.MoveToRecycleBin(paths);
        if (!recycled)
        {
            foreach (string path in paths)
            {
                try { if (File.Exists(path)) File.Delete(path); }
                catch { /* 单项失败不中断其它副本 */ }
            }
        }
        if (recycled) RecordDeletionForUndo(paths);
        ShowToast((recycled ? "已移到回收站 " : "已删除 ") + paths.Length + " 个重复副本");
        ScanDuplicates();
    }


    void RemoveNetworkLocation(string path)
    {
        var list = new List<string>(_settings.CustomNetworkLocations ?? new());
        list.RemoveAll(p => string.Equals(PathSafety.NormalizeKey(p), PathSafety.NormalizeKey(path), StringComparison.Ordinal));
        _settings.CustomNetworkLocations = list;
        PersistSettings();
        ReloadNetworkLocations();
        Refresh();
        _status.Value = "已移除网络位置：" + path;
    }

    // ---- 侧栏拖动分隔条：指针捕获 + 宽度写 --side-w CSS 变量（DirectBinding，零重建）----


}