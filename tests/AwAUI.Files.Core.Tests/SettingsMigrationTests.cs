using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class SettingsMigrationTests
{
    [Fact]
    public void Migrate_LegacyConfig_ResetsSingleClickAndCheckBoxes()
    {
        AppSettings settings = new() { SettingsVersion = 0, SingleClickOpen = true, CheckBoxes = true, IndexWarmup = true, PreferGpu = true };

        bool changed = SettingsStore.Migrate(settings);

        Assert.True(changed);
        Assert.False(settings.SingleClickOpen);
        Assert.False(settings.CheckBoxes);
        Assert.False(settings.IndexWarmup); // v3：预热索引强制关（内存指标）
        Assert.False(settings.PreferGpu);   // v3：GPU 渲染强制关（内存指标）
        Assert.Equal(3, settings.SettingsVersion);
    }

    [Fact]
    public void Migrate_CurrentVersion_LeavesUserChoicesUntouched()
    {
        AppSettings settings = new() { SettingsVersion = 3, SingleClickOpen = true, CheckBoxes = true, IndexWarmup = true, PreferGpu = true };

        bool changed = SettingsStore.Migrate(settings);

        Assert.False(changed);
        Assert.True(settings.SingleClickOpen);
        Assert.True(settings.CheckBoxes);
        Assert.True(settings.IndexWarmup); // 已是 v3，尊重用户显式选择
        Assert.True(settings.PreferGpu);
    }

    [Fact]
    public void Migrate_IsIdempotent()
    {
        AppSettings settings = new() { SettingsVersion = 0, SingleClickOpen = true, CheckBoxes = true };

        Assert.True(SettingsStore.Migrate(settings));
        Assert.False(SettingsStore.Migrate(settings));
    }

    [Fact]
    public void Clone_PreservesSettingsVersion()
    {
        AppSettings settings = new() { SettingsVersion = 3 };
        Assert.Equal(3, settings.Clone().SettingsVersion);
    }

    [Fact]
    public void NewAppSettings_DefaultsToLegacyVersion_SoOldJsonTriggersMigration()
    {
        // 属性初始化器必须保持 0：旧 settings.json 无 settingsVersion 字段时，
        // STJ 反序列化会保留此初始值，从而命中一次性迁移。
        Assert.Equal(0, new AppSettings().SettingsVersion);
    }

    [Fact]
    public void ResetToDefaults_SetsCurrentVersion()
    {
        AppSettings settings = new() { SettingsVersion = 0, SingleClickOpen = true, CheckBoxes = true };
        settings.ResetToDefaults();
        Assert.Equal(3, settings.SettingsVersion);
        Assert.False(settings.SingleClickOpen);
        Assert.False(settings.CheckBoxes);
        Assert.False(settings.IndexWarmup);
        Assert.False(settings.PreferGpu);
    }
}
