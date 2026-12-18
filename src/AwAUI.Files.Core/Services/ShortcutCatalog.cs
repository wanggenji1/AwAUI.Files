using System;
using System.Collections.Generic;
using System.Linq;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 可编辑快捷键目录（设置项「快捷键编辑器」）。
/// 纯 BCL、UI 无关：命令定义、默认值、字符串规范化、冲突检测都可单测。
/// 键位用规范串表示：修饰键按 Ctrl+Shift+Alt 排序，主键取 KeyEvent.Key 的字符串（如 p / F2 / ArrowLeft）。
/// </summary>
public static class ShortcutCatalog
{
    /// <summary>一个可编辑的快捷键绑定：命令 Id / 显示名 / 默认键位规范串。</summary>
    public sealed record Command(string Id, string Label, string DefaultShortcut);

    /// <summary>可编辑命令目录。仅收录无歧义的修饰键组合，方向键/Enter/Esc 等上下文键保持固定不开放编辑。</summary>
    public static readonly Command[] Commands =
    {
        new("app.palette",       "命令面板",       "Ctrl+Shift+P"),
        new("app.search",        "搜索当前文件夹", "Ctrl+F"),
        new("tab.new",           "新建标签页",     "Ctrl+T"),
        new("tab.reopen",        "重开已关闭标签", "Ctrl+Shift+T"),
        new("nav.goto",          "前往文件夹",     "Ctrl+G"),
        new("view.preview",      "预览窗格",       "Ctrl+P"),
        new("view.quicklook",    "快速预览",       "Space"),
        new("path.edit",         "编辑地址栏",     "Ctrl+L"),
        new("file.newFolder",    "新建文件夹",     "Ctrl+Shift+N"),
        new("file.selectAll",    "全选",           "Ctrl+A"),
        new("file.copy",         "复制",           "Ctrl+C"),
        new("file.cut",          "剪切",           "Ctrl+X"),
        new("file.paste",        "粘贴",           "Ctrl+V"),
        new("file.undo",         "撤销",           "Ctrl+Z"),
        new("file.redo",         "重做",           "Ctrl+Y"),
        new("file.rename",       "重命名",         "F2"),
        new("nav.back",          "后退",           "Alt+ArrowLeft"),
        new("nav.forward",       "前进",           "Alt+ArrowRight"),
        new("file.props",        "属性",           "Alt+Enter"),
    };

    /// <summary>默认绑定表（Id → 规范键位串）。</summary>
    public static Dictionary<string, string> Defaults() =>
        Commands.ToDictionary(c => c.Id, c => c.DefaultShortcut, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 把用户保存的覆盖表与默认表合并：只接受已知命令 Id 且键位串合法的值，
    /// 未知/空/非法项回落默认。保证旧配置/手工编辑不会让某命令变成空键位。
    /// </summary>
    public static Dictionary<string, string> Merge(IReadOnlyDictionary<string, string>? overrides)
    {
        var result = Defaults();
        if (overrides is null) return result;
        foreach (var command in Commands)
        {
            if (overrides.TryGetValue(command.Id, out string? value) && IsValid(value))
                result[command.Id] = Normalize(value);
        }
        return result;
    }

    /// <summary>键位串是否合法：修饰键 + 恰好一个主键，无重复修饰键。</summary>
    public static bool IsValid(string? shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut)) return false;
        string[] parts = shortcut.Split('+');
        if (parts.Length == 0 || parts.Length > 4) return false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool hasKey = false;
        foreach (string raw in parts)
        {
            string part = raw.Trim();
            if (part.Length == 0) return false;
            bool modifier = part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)
                         || part.Equals("Shift", StringComparison.OrdinalIgnoreCase)
                         || part.Equals("Alt", StringComparison.OrdinalIgnoreCase);
            if (modifier)
            {
                string key = part.ToLowerInvariant();
                if (!seen.Add(key)) return false; // 重复修饰键
            }
            else
            {
                if (hasKey) return false;         // 多个主键
                hasKey = true;
            }
        }
        return hasKey;
    }

    /// <summary>
    /// 规范化键位串：修饰键按 Ctrl/Shift/Alt 固定顺序，主键保留大小写原样（如 F2、ArrowLeft、p）。
    /// 非法串原样返回（调用方应先用 IsValid 判定）。
    /// </summary>
    public static string Normalize(string shortcut)
    {
        if (!IsValid(shortcut)) return shortcut;
        string[] parts = shortcut.Split('+', StringSplitOptions.TrimEntries);
        bool ctrl = false, shift = false, alt = false;
        string? key = null;
        foreach (string part in parts)
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) ctrl = true;
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase)) shift = true;
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase)) alt = true;
            // 单字符字母主键统一大写，与 KeyComboOf 的 ToUpperInvariant 口径一致，
            // 否则 "ctrl+p" 归一化后仍是 "Ctrl+p"，反查 "Ctrl+P" 时 Ordinal 比较失败。
            else key = part.Length == 1 && char.IsLetter(part[0]) ? part.ToUpperInvariant() : part;
        }
        var ordered = new List<string>(3);
        if (ctrl) ordered.Add("Ctrl");
        if (shift) ordered.Add("Shift");
        if (alt) ordered.Add("Alt");
        if (key is not null) ordered.Add(key);
        return string.Join("+", ordered);
    }

    /// <summary>
    /// 冲突检测：candidate 是否已绑定到 selfId 之外的命令。返回冲突命令 Id，无冲突返回 null。
    /// 比较统一走 Normalize，避免 "ctrl+SHIFT+p" 与 "Ctrl+Shift+P" 漏判。
    /// </summary>
    public static string? FindConflict(IReadOnlyDictionary<string, string> bindings, string selfId, string candidate)
    {
        if (!IsValid(candidate)) return null;
        string normalized = Normalize(candidate);
        foreach (var pair in bindings)
        {
            if (string.Equals(pair.Key, selfId, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(Normalize(pair.Value), normalized, StringComparison.Ordinal))
                return pair.Key;
        }
        return null;
    }

    /// <summary>
    /// 无修饰键的导航/编辑保留键：这些键有固定上下文语义（打开/删除/移动/返回/关闭浮层），
    /// 不允许绑到可编辑命令，避免抢走既有操作。带修饰键的同类键（如 Alt+ArrowLeft）不受限。
    /// </summary>
    public static bool IsReservedSoloKey(string? shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut)) return false;
        string[] parts = shortcut.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length != 1) return false;
        return parts[0] is "Escape" or "Esc" or "Enter" or "Backspace" or "Delete" or "Tab"
            or "ArrowDown" or "ArrowUp" or "ArrowLeft" or "ArrowRight";
    }

    /// <summary>按键位串反查命令 Id（用于运行时分派），未绑定返回 null。</summary>
    public static string? FindCommandByShortcut(IReadOnlyDictionary<string, string> bindings, string shortcut)
    {
        if (!IsValid(shortcut)) return null;
        string normalized = Normalize(shortcut);
        foreach (var pair in bindings)
            if (string.Equals(Normalize(pair.Value), normalized, StringComparison.Ordinal))
                return pair.Key;
        return null;
    }
}
