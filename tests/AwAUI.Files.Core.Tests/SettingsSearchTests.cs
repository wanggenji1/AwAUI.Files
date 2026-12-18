using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class SettingsSearchTests
{
    [Theory]
    [InlineData("主题", true)]
    [InlineData("theme", true)]
    [InlineData("语言", false)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    public void Matches_ByTitle_IsCaseInsensitive(string query, bool expected)
    {
        Assert.Equal(expected, SettingsSearch.Matches(query, "主题", "Theme", null));
    }

    [Fact]
    public void Matches_ByKeyOrHint()
    {
        Assert.True(SettingsSearch.Matches("binaryunits", "二进制单位", "BinaryUnits", null));
        Assert.True(SettingsSearch.Matches("回收站", "删除前确认", "DeleteConfirmation", "删除前列出待删项（含回收站）"));
        Assert.False(SettingsSearch.Matches("剪贴板", "二进制单位", "BinaryUnits", "KiB / MiB / GiB 显示"));
    }
}
