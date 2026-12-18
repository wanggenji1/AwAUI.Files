using AwAUI.Files.Core.Models;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class FileTabTests
{
    [Fact]
    public void History_IsPerTab_AndTruncatesForwardOnNewNavigation()
    {
        var tab = new FileTab("one", "C:\\a");
        tab.Navigate("C:\\b");
        tab.Navigate("C:\\c");

        Assert.Equal("C:\\b", tab.Back());
        Assert.Equal("C:\\a", tab.Back());
        Assert.False(tab.CanBack);
        Assert.Equal("C:\\b", tab.Forward());

        tab.Navigate("C:\\d");
        Assert.False(tab.CanForward);
        Assert.Equal("C:\\d", tab.Path);
    }

    [Fact]
    public void HomeAndSettingsFlags_SurviveInitialNavigation()
    {
        Assert.True(new FileTab("home", "C:\\a", isHome: true).IsHome);
        Assert.True(new FileTab("settings", "C:\\a", isSettings: true).IsSettings);
    }

    [Fact]
    public void BackAndForward_ClearHomeAndSettingsFlags()
    {
        // OpenHome/CloseTab「转到主页」只置标志不重建历史；后退到真实目录时必须清标志，
        // 否则 _page 停在 home 而 _path 是真实目录，出现持久错配。
        var tab = new FileTab("one", "C:\\a");
        tab.Navigate("C:\\b");
        tab.IsHome = true;
        Assert.Equal("C:\\a", tab.Back());
        Assert.False(tab.IsHome);
        Assert.Equal("C:\\b", tab.Forward());
        Assert.False(tab.IsHome);

        tab.IsSettings = true;
        tab.Back();
        Assert.False(tab.IsSettings);
    }
}
