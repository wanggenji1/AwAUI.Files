using System;
using System.Collections.Generic;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>快捷键编辑器：规范化 / 默认表 / 覆盖合并 / 冲突检测 的纯函数回归。</summary>
public class ShortcutCatalogTests
{
    [Fact]
    public void Defaults_CoverAllCommands_AndAreValid()
    {
        var defaults = ShortcutCatalog.Defaults();
        Assert.Equal(ShortcutCatalog.Commands.Length, defaults.Count);
        foreach (var command in ShortcutCatalog.Commands)
        {
            Assert.Equal(command.DefaultShortcut, defaults[command.Id]);
            Assert.True(ShortcutCatalog.IsValid(command.DefaultShortcut), command.Id + " 默认键位非法");
        }
    }

    [Theory]
    [InlineData("ctrl+shift+p", "Ctrl+Shift+P")]
    [InlineData("ALT+CTRL+T", "Ctrl+Alt+T")]
    [InlineData("Shift+F2", "Shift+F2")]
    [InlineData("P", "P")]
    public void Normalize_OrdersModifiers(string raw, string expected)
    {
        Assert.Equal(expected, ShortcutCatalog.Normalize(raw));
    }

    [Theory]
    [InlineData("Ctrl+Ctrl+P", false)]
    [InlineData("Ctrl", false)]
    [InlineData("Ctrl+Shift+Alt+P", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValid_RejectsBadCombos(string? raw, bool valid)
    {
        Assert.Equal(valid, ShortcutCatalog.IsValid(raw));
    }

    [Fact]
    public void FindConflict_DetectsCaseInsensitive_AndSkipsSelf()
    {
        var bindings = ShortcutCatalog.Defaults();
        // Ctrl+T 已被 tab.new 占用（大小写/顺序不同也应检出）。
        Assert.Equal("tab.new", ShortcutCatalog.FindConflict(bindings, "file.copy", "ctrl+t"));
        // 排除自身后不报冲突。
        Assert.Null(ShortcutCatalog.FindConflict(bindings, "tab.new", "Ctrl+T"));
        // 空闲组合无冲突。
        Assert.Null(ShortcutCatalog.FindConflict(bindings, "file.copy", "Ctrl+Alt+Q"));
    }

    [Fact]
    public void FindCommandByShortcut_ResolvesNormalized()
    {
        var bindings = ShortcutCatalog.Defaults();
        Assert.Equal("app.palette", ShortcutCatalog.FindCommandByShortcut(bindings, "ctrl+SHIFT+p"));
        Assert.Null(ShortcutCatalog.FindCommandByShortcut(bindings, "Ctrl+Alt+Z"));
    }

    [Theory]
    [InlineData("Enter", true)]
    [InlineData("ArrowDown", true)]
    [InlineData("Escape", true)]
    [InlineData("Delete", true)]
    [InlineData("Alt+ArrowLeft", false)]   // 带修饰键不受限（导航后退默认就是它）
    [InlineData("Ctrl+Enter", false)]
    [InlineData("F2", false)]             // 功能键可绑定（重命名默认）
    [InlineData("Space", false)]          // 空格可绑定（快速预览默认）
    public void IsReservedSoloKey_OnlyBareNavigationKeys(string raw, bool reserved)
    {
        Assert.Equal(reserved, ShortcutCatalog.IsReservedSoloKey(raw));
    }

    [Fact]
    public void Merge_KeepsValidOverrides_AndFallsBackInvalid()
    {
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["file.copy"] = "ctrl+alt+c",   // 合法，采用（规范化）
            ["file.paste"] = "",              // 非法，回落默认 Ctrl+V
            ["bogus.command"] = "Ctrl+Z",     // 未知命令，忽略
        };
        var merged = ShortcutCatalog.Merge(overrides);
        Assert.Equal("Ctrl+Alt+C", merged["file.copy"]);
        Assert.Equal("Ctrl+V", merged["file.paste"]);
        Assert.Equal(ShortcutCatalog.Commands.Length, merged.Count);
        Assert.False(merged.ContainsKey("bogus.command"));
    }
}
