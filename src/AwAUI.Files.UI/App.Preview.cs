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
    void TogglePreview()
    {
        bool next = !_previewOpen.Value;
        _previewOpen.Value = next;
        _settings.PreviewPane = next;
        PersistSettings();
    }


    string? PreviewImagePath()
    {
        FileEntry? entry = SelectedEntryFromState();
        if (entry is null || entry.IsDirectory) return null;
        string ext = entry.Extension.ToLowerInvariant();
        if (ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".ico")
            return entry.FullPath;
        return null;
    }


    string PreviewText()
    {
        FileEntry? entry = SelectedEntryFromState();
        if (entry is null || entry.IsDirectory) return "";
        string key = entry.FullPath + "|" + entry.LastWriteTime.UtcTicks + "|" + entry.Length;
        if (key == _previewCacheKey) return _previewCacheText;

        string text;
        // 复用 Core 的内容搜索白名单（多出 .ts/.cpp/.java/.js/.sql/.html 等几十种），统一口径；
        // 预览只读小前缀（8KB），远小于内容搜索的 MaxBytes，避免大文件预览卡顿。
        if (!FileContentSearcher.IsTextFile(entry.FullPath))
            text = "此文件类型不支持文本预览";
        else
        {
            try
            {
                using var stream = new FileStream(entry.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                byte[] buffer = new byte[Math.Min(8192, FileContentSearcher.MaxBytes)];
                int read = stream.Read(buffer, 0, buffer.Length);
                // 与内容搜索一致：按合法 UTF-8 前缀解码，避免把多字节字符截断成 U+FFFD。
                text = FileContentSearcher.DecodeUtf8Prefix(buffer, read);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                text = "无法预览：" + e.Message;
            }
        }
        _previewCacheKey = key;
        _previewCacheText = text;
        return text;
    }

    // ===== Quick Look（空格浮层预览）=====

    string QuickLookName => _quickLookEntry is null ? "" : Path.GetFileName(_quickLookEntry.FullPath.TrimEnd('\\', '/'));

    AwAUI.Svg.SvgDocument QuickLookIcon => _quickLookEntry is null

        ? FileIcons.FolderIcon

        : FileIcons.For(_quickLookEntry.IsDirectory, _quickLookEntry.Extension ?? "");


    string? QuickLookImagePath()
    {
        FileEntry? entry = _quickLookEntry;
        if (entry is null || entry.IsDirectory) return null;
        return SettingBehaviors.QuickLookKind(entry.Extension) == "image" ? entry.FullPath : null;
    }


    void ToggleQuickLook()
    {
        if (_quickLookOpen.Value) { CloseQuickLook(); return; }
        FileEntry? entry = SelectedEntryFromState();
        if (entry is null) { _status.Value = "请先选择一个项目再按空格预览"; return; }
        OpenQuickLook(entry);
    }


    void OpenQuickLook(FileEntry entry)
    {
        _quickLookEntry = entry;
        _quickLookText = "";
        if (!entry.IsDirectory && SettingBehaviors.QuickLookKind(entry.Extension) == "text")
        {
            try
            {
                using var stream = new FileStream(entry.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                byte[] buffer = new byte[8192];
                int read = stream.Read(buffer, 0, buffer.Length);
                _quickLookText = FileContentSearcher.DecodeUtf8Prefix(buffer, read);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _quickLookText = "无法预览：" + e.Message;
            }
        }
        _quickLookOpen.Value = true;
    }


    void CloseQuickLook()
    {
        _quickLookOpen.Value = false;
        _quickLookEntry = null;
        _quickLookText = "";
    }


    void OnKeyDown(KeyEvent e) => Safe(() => OnKeyDownCore(e), "快捷键");


    /// <summary>
    /// 根容器 pointerdown：点击浮层之外的任何地方关闭所有下拉浮层。
    /// 各浮层容器与触发按钮自行 StopPropagation，避免"点内部/点按钮"被这里误关。
    /// </summary>
    void OnRootPointerDown(PointerEvent e)
    {
        if (_sortMenuOpen.Value) _sortMenuOpen.Value = false;
        if (_columnsMenuOpen.Value) _columnsMenuOpen.Value = false;
        if (_openFilter.Value.Length > 0) _openFilter.Value = "";
        if (_pathSuggestions.Value.Length > 0) _pathSuggestions.Value = Array.Empty<string>();
    }

    void OnKeyDownCore(KeyEvent e)
    {
        // 快捷键捕获对话框打开时，全部按键（含 Esc）都交给捕获逻辑，绝不落到命令分派。
        if (_capturingCommand.Value.Length > 0) { OnCaptureKeyDown(e); return; }
        // Esc 先按弹窗优先级关闭最上层浮层（三个确认/冲突/属性对话框此前无 Esc 处理，
        // 用户只能找按钮关闭）。从最具体到最外层，命中即消费。
        if (e.Key == "Escape")
        {
            if (_quickLookOpen.Value) { CloseQuickLook(); return; }
            if (_propsOpen.Value) { ToggleProps(); return; }
            if (_confirmDeleteOpen.Value) { CancelDelete(); return; }
            if (_collisionOpen.Value) { CancelCollision(); return; }
            if (_pathEditOpen.Value) { RestorePathEditor(); return; }
            if (_renameOpen.Value) { CancelRename(); return; }
            if (_sortMenuOpen.Value) { _sortMenuOpen.Value = false; return; }
            if (_columnsMenuOpen.Value) { _columnsMenuOpen.Value = false; return; }
            if (_openFilter.Value.Length > 0) { _openFilter.Value = ""; return; }
            if (_pathSuggestions.Value.Length > 0) { _pathSuggestions.Value = Array.Empty<string>(); return; }
        }
        // Quick Look 打开时，空格/Esc 之外的键不改变背后选择（避免预览期间误操作）。
        if (_quickLookOpen.Value)
        {
            if (e.Key == " " || e.Key == "Spacebar") { CloseQuickLook(); return; }
            return;
        }
        // 模态框打开时屏蔽全部快捷键：否则 ↓/Enter/Delete/Ctrl+V 会在对话框背后改选/打开/删文件，
        // 而属性"应用"仍对打开时冻结的 _propsTargetPath 执行 → 用户以为改 B 实际改了 A。
        if (_propsOpen.Value || _confirmDeleteOpen.Value || _collisionOpen.Value || _pathEditOpen.Value) return;
        if (_gotoOpen.Value)
        {
            OnGotoKeyDown(e);
            return;
        }
        if (_paletteOpen.Value)
        {
            if (e.Key == "ArrowDown" || e.Key == "ArrowUp" || e.Key == "Enter" || e.Key == "Escape")
                OnPaletteKeyDown(e);
            return;
        }
        // 可编辑快捷键：命中用户自定义键位即执行命令（覆盖命令面板/标签/导航/预览/文件操作等）。
        // 未命中再走下面的固定上下文键（方向/Enter/Esc/Backspace/Delete），这些键不对用户开放编辑。
        if (TryRunBoundCommand(e)) return;
        if (e.Key == "Escape")
        {
            CloseSearch();
            _search.Value = "";
            Refresh();
            return;
        }
        if (e.Key == "Backspace") { GoUp(); return; }
        if (e.Key == "ArrowDown") { MoveSelection(1, IsShiftDown(e)); return; }
        if (e.Key == "ArrowUp") { MoveSelection(-1, IsShiftDown(e)); return; }
        if (e.Key == "Enter")
        {
            FileEntry? entry = SelectedEntryFromState();
            if (entry is not null) OpenEntry(entry);
            return;
        }
        if (e.Key == "Delete")
        {
            if (IsShiftDown(e)) DeleteSelectedPermanent();
            else DeleteSelected();
            return;
        }
    }

    // 把 KeyEvent 归一成 ShortcutCatalog 的规范键位串（Ctrl/Shift/Alt + 主键）。

    static string KeyComboOf(KeyEvent e)
    {
        string modifiers = e.Modifiers.ToString();
        bool ctrl = modifiers.Contains("Control", StringComparison.Ordinal) || modifiers.Contains("Meta", StringComparison.Ordinal);
        bool shift = modifiers.Contains("Shift", StringComparison.Ordinal);
        bool alt = modifiers.Contains("Alt", StringComparison.Ordinal);
        // 空格键在 KeyEvent.Key 里是 " "（或 "Spacebar"），但 ShortcutCatalog.IsValid 会 Trim
        // 掉纯空白导致永远匹配不上默认键位 "Space"。这里显式归一化，让可编辑的「快速预览 Space」真正生效。
        string key = e.Key == " " || e.Key == "Spacebar" ? "Space"
            : (e.Key.Length == 1 ? e.Key.ToUpperInvariant() : e.Key);
        string raw = (ctrl ? "Ctrl+" : "") + (shift ? "Shift+" : "") + (alt ? "Alt+" : "") + key;
        return ShortcutCatalog.Normalize(raw);
    }

    // 若当前按键命中某可编辑命令的自定义键位，执行命令 Id。返回是否已消费。

    bool TryRunBoundCommand(KeyEvent e)
    {
        string? id = ShortcutCatalog.FindCommandByShortcut(_keyBindings, KeyComboOf(e));
        if (id is null) return false;
        switch (id)
        {
            case "app.palette": OpenPalette(); break;
            case "app.search": OpenSearch(); break;
            case "tab.new": AddTab(); break;
            case "tab.reopen": ReopenClosedTab(); break;
            case "nav.goto": OpenGoto(); break;
            case "view.preview": TogglePreview(); break;
            case "view.quicklook": ToggleQuickLook(); break;
            case "path.edit": OpenPathEditor(); break;
            case "file.newFolder": CreateNew(folder: true); break;
            case "file.selectAll": SelectAll(); break;
            case "file.copy": CopySelection(null); break;
            case "file.cut": CutSelection(null); break;
            case "file.paste": PasteIntoCurrent(); break;
            case "file.undo": Undo(); break;
            case "file.redo": Redo(); break;
            case "file.rename": BeginRename(SelectedEntryFromState()); break;
            case "nav.back": GoBack(); break;
            case "nav.forward": GoForward(); break;
            case "file.props": ToggleProps(); break;
            default: return false;
        }
        return true;
    }

    // ---- 快捷键编辑器：捕获对话框 ----


}