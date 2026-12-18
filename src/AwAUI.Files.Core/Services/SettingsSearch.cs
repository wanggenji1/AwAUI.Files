using System;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 设置项搜索的纯匹配规则：标题 / 键 / 提示任一包含查询词即命中，大小写不敏感。
/// 放在 Core 供 UI 复用并单测；空查询表示不过滤。
/// </summary>
public static class SettingsSearch
{
    public static bool Matches(string? query, string? title, string? key, string? hint)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        string q = query.Trim();
        // 设置项定义将来若传入 null 标题/键，不应让搜索框把整个设置页打崩。
        return (title?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
            || (key?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
            || (hint?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
    }
}
