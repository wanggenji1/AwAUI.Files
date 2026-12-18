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
    static readonly HashSet<string> ModifierKeyNames = new(StringComparer.OrdinalIgnoreCase)

    {
        "Control", "ControlLeft", "ControlRight", "Ctrl", "LCtrl", "RCtrl", "LControl", "RControl",
        "Shift", "ShiftLeft", "ShiftRight", "LShift", "RShift",
        "Alt", "AltLeft", "AltRight", "LAlt", "RAlt",
        "Meta", "MetaLeft", "MetaRight", "Windows", "Win", "LWin", "RWin", "OSKey",
    };


    string CaptureCommandLabel => ShortcutCatalog.Commands

        .FirstOrDefault(c => string.Equals(c.Id, _capturingCommand.Value, StringComparison.OrdinalIgnoreCase))?.Label

        ?? _capturingCommand.Value;


    string ShortcutText(string commandId) =>

        _keyBindings.TryGetValue(commandId, out string? combo) ? combo : "—";


    string ShortcutRowText(string commandId) =>

        _capturingCommand.Value == commandId && _capturePreview.Value.Length > 0

            ? _capturePreview.Value

            : ShortcutText(commandId);


    void BeginCapture(string commandId)
    {
        _capturingCommand.Value = commandId;
        _capturePreview.Value = "";
        _captureError.Value = "";
    }


    void CancelCapture()
    {
        _capturingCommand.Value = "";
        _capturePreview.Value = "";
        _captureError.Value = "";
    }


    void OnCaptureKeyDown(KeyEvent e)
    {
        e.StopPropagation();
        if (e.Key == "Escape") { CancelCapture(); return; }
        string combo = KeyComboOf(e);
        // 修饰键单独按下（Ctrl/Shift/Alt/Meta）只清预览，等真正的主键落下再确定组合，
        // 否则会把 "Ctrl+Control" 这类半成品当成合法绑定写进去。
        string mainKey = combo.Contains('+') ? combo[(combo.LastIndexOf('+') + 1)..] : combo;
        if (ModifierKeyNames.Contains(mainKey))
        {
            _capturePreview.Value = "";
            _captureError.Value = "";
            return;
        }
        _capturePreview.Value = combo;
        string commandId = _capturingCommand.Value;
        if (!ShortcutCatalog.IsValid(combo))
        {
            _captureError.Value = "无效的键位组合";
            return;
        }
        if (ShortcutCatalog.IsReservedSoloKey(combo))
        {
            _captureError.Value = "该键为导航保留键，不能单独绑定";
            return;
        }
        string? conflict = ShortcutCatalog.FindConflict(_keyBindings, commandId, combo);
        if (conflict is not null)
        {
            string label = ShortcutCatalog.Commands
                .FirstOrDefault(c => string.Equals(c.Id, conflict, StringComparison.OrdinalIgnoreCase))?.Label ?? conflict;
            _captureError.Value = "键位已被「" + label + "」占用，请换一个";
            return;
        }
        ApplyBinding(commandId, combo);
        CancelCapture();
    }


    void ResetBinding(string commandId)
    {
        ShortcutCatalog.Command? command = ShortcutCatalog.Commands
            .FirstOrDefault(c => string.Equals(c.Id, commandId, StringComparison.OrdinalIgnoreCase));
        if (command is null) return;
        ApplyBinding(commandId, command.DefaultShortcut);
        CancelCapture();
    }


    void ApplyBinding(string commandId, string combo)
    {
        _keyBindings[commandId] = combo;
        _settings.KeyBindings[commandId] = combo;
        _settingsRevision.Value++;
        PersistSettings();
        string label = ShortcutCatalog.Commands
            .FirstOrDefault(c => string.Equals(c.Id, commandId, StringComparison.OrdinalIgnoreCase))?.Label ?? commandId;
        _status.Value = "已将「" + label + "」设为 " + combo;
    }


    static bool IsCommandDown(KeyEvent e)
    {
        string modifiers = e.Modifiers.ToString();
        return modifiers.Contains("Control", StringComparison.Ordinal)
            || modifiers.Contains("Meta", StringComparison.Ordinal);
    }


    static bool IsShiftDown(KeyEvent e) =>

        e.Modifiers.ToString().Contains("Shift", StringComparison.Ordinal);


    static bool PointerCommandDown(PointerEvent e)
    {
        string modifiers = e.Modifiers.ToString();
        return modifiers.Contains("Control", StringComparison.Ordinal)
            || modifiers.Contains("Meta", StringComparison.Ordinal);
    }


    static bool PointerShiftDown(PointerEvent e) =>

        e.Modifiers.ToString().Contains("Shift", StringComparison.Ordinal);


    string ItemCountText => _entries.Value.Length + " 项";


    string SelectionSummary

    {
        get
        {
            int count = _selectedPaths.Value.Count;
            return count > 0 ? "已选择 " + count + " 项" : "";
        }
    }


    string SelectionSizeText

    {
        get
        {
            HashSet<string> selected = _selectedPaths.Peek();
            if (selected.Count == 0) return "";
            long total = 0;
            foreach (FileEntry entry in _entries.Peek())
                if (!entry.IsDirectory && selected.Contains(entry.FullPath)) total += entry.Length;
            return selected.Count == 1 && FindSelected()?.IsDirectory == true ? "" : FileSizeFormatter.Format(total);
        }
    }


    void ClearSelection()
    {
        _selectedPaths.Update(_ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        _anchorPath = null;
    }


    void SelectAll()
    {
        FileEntry[] entries = _entries.Peek();
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FileEntry entry in entries) set.Add(entry.FullPath);
        _selectedPaths.Update(_ => set);
        _selected.Value = entries.Length > 0 ? entries[0].FullPath : null;
        _anchorPath = entries.Length > 0 ? entries[0].FullPath : null;
        _status.Value = "已全选 " + set.Count + " 项";
    }


    void SelectRange(string anchor, string target)
    {
        FileEntry[] entries = _entries.Peek();
        int a = -1;
        int b = -1;
        for (int i = 0; i < entries.Length; i++)
        {
            if (a < 0 && string.Equals(entries[i].FullPath, anchor, StringComparison.OrdinalIgnoreCase)) a = i;
            if (b < 0 && string.Equals(entries[i].FullPath, target, StringComparison.OrdinalIgnoreCase)) b = i;
        }
        if (a < 0 || b < 0) return;
        int lo = Math.Min(a, b);
        int hi = Math.Max(a, b);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = lo; i <= hi; i++) set.Add(entries[i].FullPath);
        _selectedPaths.Update(_ => set);
    }


    void InvertSelection()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FileEntry entry in _entries.Peek())
            if (!_selectedPaths.Peek().Contains(entry.FullPath)) set.Add(entry.FullPath);
        _selectedPaths.Update(_ => set);
        _anchorPath = null;
        _status.Value = "已反选 " + set.Count + " 项";
    }


    void SetGroupBy(string mode)
    {
        _groupBy.Value = mode;
        _settingsRevision.Value++;
        RebuildDisplayEntries();
        _status.Value = mode == FileGrouping.None ? "已取消分组" : "分组依据：" + mode;
    }


    FileColumn[] VisibleColumns()
    {
        var list = new List<FileColumn>();
        for (int i = 0; i < FileColumns.All.Length && i < _columns.Value.Length; i++)
            if (_columns.Value[i]) list.Add(FileColumns.All[i]);
        return list.Count > 0 ? list.ToArray() : new[] { FileColumns.All[0] };
    }


    void ToggleColumnsMenu() => _columnsMenuOpen.Value = !_columnsMenuOpen.Value;


    void ToggleColumn(int index)
    {
        if (index < 0 || index >= _columns.Value.Length) return;
        bool[] next = (bool[])_columns.Value.Clone();
        next[index] = !next[index];
        if (!next.Any(v => v)) return;
        _columns.Update(_ => next);
        Refresh();
    }


    string ToggleColumnGlyph(int index) => index >= 0 && index < _columns.Value.Length && _columns.Value[index] ? "✓" : "";


    void CreateShortcutFor(FileEntry? entry)
    {
        entry ??= SelectedEntryFromState();
        if (entry is null) { ShowToast("请先选择要创建快捷方式的项目", isError: true); return; }
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(desktop)) desktop = _path.Peek();
        string name = Path.GetFileNameWithoutExtension(entry.Name) + " - 快捷方式.lnk";
        string target = Path.Combine(desktop, name);
        bool ok = FileManagementExtras.CreateShortcut(entry.FullPath, target);
        ShowToast(ok ? "快捷方式已创建到桌面" : "快捷方式创建失败（仅 Windows 支持）", isError: !ok);
    }


    void MoveSelectionToNewFolder()
    {
        string[] paths = SelectionPaths(null);
        if (paths.Length == 0) { ShowToast("请先选择要移动的项目", isError: true); return; }
        FireAndForget(MoveSelectionToNewFolderCore(paths), "移动到新文件夹");
    }


    Task MoveSelectionToNewFolderCore(string[] paths)
    {
        return Task.Run(() => FileManagementExtras.MoveToNewFolder(paths, _path.Peek(), "新建文件夹"))
            .ContinueWith(task =>
            {
                if (!UiAlive) return;
                if (task.IsFaulted || task.Result is null) { ShowToast("移动到新文件夹失败", isError: true); return; }
                ShowToast("已移动到：" + Path.GetFileName(task.Result!));
                ClearSelection();
                Refresh();
            });
    }


    void RunSelectedAsAdmin(FileEntry? entry)
    {
        entry ??= SelectedEntryFromState();
        if (entry is null || entry.IsDirectory) { ShowToast("请选择一个可执行文件", isError: true); return; }
        bool ok = FileManagementExtras.RunAsAdmin(entry.FullPath);
        ShowToast(ok ? "已请求以管理员身份运行" : "启动失败（可能被系统拒绝或取消）", isError: !ok);
    }


    void TransferToPane(bool cut)
    {
        string[] paths = SelectionPaths(null);
        string destination = _rightPath.Peek();
        if (paths.Length == 0 || string.IsNullOrWhiteSpace(destination)) { ShowToast("请先选择项目并确保右栏已打开", isError: true); return; }
        FireAndForget(PasteIntoCurrentCore(paths, destination, cut, NameCollision.GenerateUnique), cut ? "移动到右栏" : "复制到右栏");
    }


    void BackupSettings()
    {
        FireAndForget(BackupSettingsCore(), "备份设置");
    }


    Task BackupSettingsCore()
    {
        return Task.Run(() =>
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrWhiteSpace(desktop)) desktop = Path.GetTempPath();
            string target = Path.Combine(desktop, "AwAUI.Files-settings-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
            bool ok = FileManagementExtras.ExportSettings(target);
            return (ok, target);
        }).ContinueWith(task =>
        {
            if (!UiAlive) return;
            if (task.IsFaulted || !task.Result.ok) { ShowToast("设置备份失败", isError: true); return; }
            ShowToast("设置已备份到：" + task.Result.target);
        });
    }


    void ImportSettings()
    {
        FireAndForget(ImportSettingsCore(), "导入设置");
    }


    async Task ImportSettingsCore()
    {
        try
        {
            var storage = Root?.StorageProvider;
            if (storage is null) { ShowToast("当前平台不支持文件选择器", isError: true); return; }
            var options = new FilePickerOptions { Title = "选择设置备份 JSON", AllowMultiple = false };
            options.FileTypes.Add(new FilePickerFileType("设置备份") { Patterns = { "*.json" } });
            StorageFile? file = await storage.OpenFileAsync(options);
            if (file is null || !UiAlive) return;
            bool ok = FileManagementExtras.ImportSettings(file.Path, out string error);
            if (!ok) { ShowToast("导入失败：" + error, isError: true); return; }
            AppSettings imported = SettingsStore.Load();
            CopySettingsInto(_settings, imported);
            ApplyLoadedSettings();
            _settingsRevision.Value++;
            Refresh();
            RefreshRight();
            ShowToast("设置已从备份还原");
        }
        catch (Exception e)
        {
            ShowToast("导入失败：" + e.Message, isError: true);
        }
    }


    static void CopySettingsInto(AppSettings target, AppSettings source)
    {
        foreach (var p in typeof(AppSettings).GetProperties())
        {
            if (!p.CanRead || !p.CanWrite) continue;
            try { p.SetValue(target, p.GetValue(source)); } catch { /* 跳过只读/索引属性 */ }
        }
    }

    // ---- 系统集成（开机启动 / Shell / 开始菜单 / Win+E）----

}