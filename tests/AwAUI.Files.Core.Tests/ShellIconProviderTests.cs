using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>
/// Shell 图标懒安装契约：启动/主页阶段不加载 shell 扩展（IsAvailable=false、不触发工厂），
/// 进入文件夹时 EnsureInstalledNow 才创建平台实现（省约 23MB shell 扩展内存）。
/// </summary>
public class ShellIconProviderTests
{
    [Fact]
    public void InstallLazy_IsAvailableFalse_UntilEnsureInstalledNow()
    {
        try
        {
            int factoryCalls = 0;
            int iconCalls = 0;
            ShellIconProvider.InstallLazy(() =>
            {
                factoryCalls++;
                ShellIconProvider.Install(
                    (p, s, d) => { iconCalls++; return new byte[] { 1, 2, 3 }; },
                    (p, s, d) => null);
            });

            // 懒安装未触发：IsAvailable=false，UI 走 SVG，工厂零调用。
            Assert.False(ShellIconProvider.IsAvailable);
            Assert.Null(ShellIconProvider.Icon(@"C:\some\file.txt", 16, false));
            Assert.Equal(0, factoryCalls);

            // 进入文件夹时显式激活：工厂被调用一次，图标实现生效。
            ShellIconProvider.EnsureInstalledNow();
            Assert.Equal(1, factoryCalls);
            Assert.True(ShellIconProvider.IsAvailable);
            Assert.NotNull(ShellIconProvider.Icon(@"C:\some\file.txt", 16, false));
            Assert.Equal(1, iconCalls);

            // 幂等：再次激活不再调用工厂。
            ShellIconProvider.EnsureInstalledNow();
            Assert.Equal(1, factoryCalls);
        }
        finally
        {
            ShellIconProvider.Install(null, null); // 清理静态状态，避免污染其它用例
        }
    }

    [Fact]
    public void EnsureInstalledNow_NoFactory_IsSafe()
    {
        try
        {
            ShellIconProvider.Install(null, null);
            ShellIconProvider.EnsureInstalledNow(); // 无工厂时应安全 no-op
            Assert.False(ShellIconProvider.IsAvailable);
        }
        finally
        {
            ShellIconProvider.Install(null, null);
        }
    }
}
