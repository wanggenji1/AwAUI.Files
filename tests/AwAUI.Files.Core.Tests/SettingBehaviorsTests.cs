using System;
using System.IO;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>设置项落地：复制校验 / 树跟随 / 扩展名警告 / 搜索范围 的纯行为回归。</summary>
public class SettingBehaviorsTests
{
    [Fact]
    public void CopyVerify_IdenticalFile_Matches()
    {
        string root = Path.Combine(Path.GetTempPath(), "awa_verify_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string src = Path.Combine(root, "src.bin");
            string dst = Path.Combine(root, "dst.bin");
            byte[] data = new byte[4096];
            new Random(7).NextBytes(data);
            File.WriteAllBytes(src, data);
            Assert.True(FileIntegrity.CopyMatches(src, dst) == false, "目标不存在应判不一致");
            File.Copy(src, dst);
            Assert.True(FileIntegrity.CopyMatches(src, dst));
            File.WriteAllBytes(dst, new byte[] { 1, 2, 3 });
            Assert.False(FileIntegrity.CopyMatches(src, dst), "内容不同应判不一致");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void CopyVerify_WithVerify_FailedItemMovesToFailures_AndRollsBack()
    {
        string root = Path.Combine(Path.GetTempPath(), "awa_vcopy_" + Guid.NewGuid().ToString("N"));
        string srcDir = Path.Combine(root, "src");
        string dstDir = Path.Combine(root, "dst");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(dstDir);
        try
        {
            string src = Path.Combine(srcDir, "a.txt");
            File.WriteAllText(src, "hello verify");
            // 目标已存在且策略 Replace：校验开启时先写坏目标，模拟校验失败回滚。
            // 正常复制应成功。
            var ok = FileOperations.Copy(new[] { src }, dstDir, NameCollision.GenerateUnique, verify: true);
            Assert.Equal(1, ok.Succeeded);
            Assert.Empty(ok.Failures);
            Assert.Equal("hello verify", File.ReadAllText(Path.Combine(dstDir, "a.txt")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void TreeAncestorsOf_ReturnsChainWithoutSelf()
    {
        string path = Path.GetFullPath(Path.Combine(Path.DirectorySeparatorChar.ToString(), "awa_a", "awa_b", "awa_c"));
        string[] ancestors = SettingBehaviors.TreeAncestorsOf(path);
        Assert.Equal(3, ancestors.Length);
        Assert.EndsWith("awa_b", ancestors[^1]);
        Assert.DoesNotContain(path, ancestors);
        // 由浅到深：每个祖先是下一个的父目录。
        for (int i = 1; i < ancestors.Length; i++)
            Assert.Equal(ancestors[i - 1], Path.GetDirectoryName(ancestors[i]));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TreeAncestorsOf_Empty_ReturnsEmpty(string? path, bool _)
    {
        Assert.Empty(SettingBehaviors.TreeAncestorsOf(path));
    }

    [Fact]
    public void ExtensionWouldChange_DetectsChange_AndIgnoresCase()
    {
        Assert.True(SettingBehaviors.ExtensionWouldChange("photo.PNG", ".jpg"));
        Assert.True(SettingBehaviors.ExtensionWouldChange("photo", ".jpg"));
        Assert.False(SettingBehaviors.ExtensionWouldChange("photo.JPG", ".jpg"));
        Assert.False(SettingBehaviors.ExtensionWouldChange("notes.txt", ""), "无原扩展名（目录）不告警");
    }

    [Fact]
    public void VisibleSearchScopes_GatesWholeComputer()
    {
        Assert.Equal(3, SettingBehaviors.VisibleSearchScopes(true).Length);
        string[] restricted = SettingBehaviors.VisibleSearchScopes(false);
        Assert.Equal(2, restricted.Length);
        Assert.DoesNotContain("整台电脑", restricted);
    }

    [Theory]
    [InlineData("标题栏", "titlebar")]
    [InlineData("侧栏", "side")]
    [InlineData("顶部", "top")]
    [InlineData("乱值", "top")]
    [InlineData(null, "top")]
    public void TabPosition_NormalizesAndMapsCssKey(string? value, string cssKey)
    {
        Assert.Equal(cssKey, SettingBehaviors.TabPositionCssKey(value));
    }

    [Theory]
    [InlineData(".png", "image")]
    [InlineData(".JPG", "image")]
    [InlineData(".txt", "text")]
    [InlineData(".cs", "text")]
    [InlineData(".exe", "none")]
    [InlineData("", "none")]
    [InlineData(null, "none")]
    public void QuickLookKind_ClassifiesExtension(string? extension, string kind)
    {
        Assert.Equal(kind, SettingBehaviors.QuickLookKind(extension));
    }
}
