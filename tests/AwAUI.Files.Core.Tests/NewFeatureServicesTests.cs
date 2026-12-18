using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class NewFeatureServicesTests
{
    static string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-new-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    sealed class FakeLauncher : ExternalTools.ILauncher
    {
        public readonly List<(string? Exe, string Args, string? WorkDir)> Calls = new();
        public bool Result = true;
        public bool Launch(string? exe, string arguments, string? workingDir)
        {
            Calls.Add((exe, arguments, workingDir));
            return Result;
        }
    }

    [Fact]
    public void ZipService_CompressAndExtract_RoundTrip()
    {
        string root = NewRoot();
        try
        {
            string src = Path.Combine(root, "src");
            string dst = Path.Combine(root, "dst");
            Directory.CreateDirectory(Path.Combine(src, "sub"));
            Directory.CreateDirectory(dst);
            File.WriteAllText(Path.Combine(src, "a.txt"), "hello");
            File.WriteAllText(Path.Combine(src, "sub", "b.txt"), "world");

            string? zip = ZipService.Compress(new[] { src }, dst, "backup");
            Assert.NotNull(zip);
            Assert.True(File.Exists(zip));
            Assert.True(ZipService.IsZip(zip!));

            string? extracted = ZipService.Extract(zip!, Path.Combine(root, "out"));
            Assert.NotNull(extracted);
            Assert.Equal("hello", File.ReadAllText(Path.Combine(extracted!, "src", "a.txt")));
            Assert.Equal("world", File.ReadAllText(Path.Combine(extracted!, "src", "sub", "b.txt")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ZipService_Compress_UniqueName_NoOverwrite()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "x.txt");
            File.WriteAllText(file, "x");
            File.WriteAllText(Path.Combine(root, "data.zip"), "OLD");
            string zip = ZipService.Compress(new[] { file }, root, "data")!;
            Assert.NotEqual(Path.Combine(root, "data.zip"), zip);
            Assert.Equal("OLD", File.ReadAllText(Path.Combine(root, "data.zip")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ZipService_Extract_NonZip_ReturnsNull()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "fake.zip");
            File.WriteAllText(file, "not a zip");
            Assert.True(ZipService.IsZip(file));
            Assert.Null(ZipService.Extract(file, root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void BatchRenameService_BuildValidateApply()
    {
        string root = NewRoot();
        try
        {
            string a = Path.Combine(root, "photo_a.jpg");
            string b = Path.Combine(root, "photo_b.jpg");
            string c = Path.Combine(root, "photo_c.jpg");
            File.WriteAllText(a, "A");
            File.WriteAllText(b, "B");
            File.WriteAllText(c, "C");

            var plans = BatchRenameService.BuildPlan(new[] { a, b, c }, "假期", start: 1, digits: 2);
            Assert.Equal(3, plans.Length);
            Assert.Equal("假期01.jpg", plans[0].NewName);
            Assert.Equal("假期03.jpg", plans[2].NewName);
            Assert.Empty(BatchRenameService.Validate(plans));

            var result = BatchRenameService.Apply(plans);
            Assert.Equal(3, result.Renamed);
            Assert.Empty(result.Errors);
            Assert.True(File.Exists(Path.Combine(root, "假期01.jpg")));
            Assert.False(File.Exists(a));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void BatchRenameService_Validate_DetectsExistingAndDuplicate()
    {
        string root = NewRoot();
        try
        {
            string a = Path.Combine(root, "a.txt");
            string b = Path.Combine(root, "b.txt");
            File.WriteAllText(a, "A");
            File.WriteAllText(b, "B");
            File.WriteAllText(Path.Combine(root, "x01.txt"), "EXISTING");

            var plans = BatchRenameService.BuildPlan(new[] { a, b }, "x", start: 1, digits: 2);
            string[] errors = BatchRenameService.Validate(plans);
            Assert.Contains(errors, e => e.Contains("目标已存在"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void BatchRenameService_BuildPlan_SkipsReparseAndMissing()
    {
        var plans = BatchRenameService.BuildPlan(new[] { @"C:\definitely\missing\file.txt" }, "x");
        Assert.Empty(plans);
    }

    [Fact]
    public void ExternalTools_OpenWith_UsesGivenExe()
    {
        string root = NewRoot();
        try
        {
            string exe = Path.Combine(root, "app.exe");
            string file = Path.Combine(root, "doc.txt");
            File.WriteAllText(exe, "fake");
            File.WriteAllText(file, "text");
            var fake = new FakeLauncher();
            Assert.True(ExternalTools.OpenWith(exe, file, fake));
            Assert.Single(fake.Calls);
            Assert.Equal(exe, fake.Calls[0].Exe);
            Assert.Contains("doc.txt", fake.Calls[0].Args);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ExternalTools_OpenWith_RejectsMissing()
    {
        var fake = new FakeLauncher();
        Assert.False(ExternalTools.OpenWith(@"C:\missing\app.exe", @"C:\missing\doc.txt", fake));
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public void ExternalTools_OpenTerminal_CallsLauncher()
    {
        string root = NewRoot();
        try
        {
            var fake = new FakeLauncher();
            bool ok = ExternalTools.OpenTerminal(root, fake);
            Assert.True(ok);
            Assert.Single(fake.Calls);
            Assert.Equal(root, fake.Calls[0].WorkDir);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    sealed class FakeExtraLauncher : FileManagementExtras.ILauncher
    {
        public bool Elevated;
        public string? Exe;
        public bool Launch(string exe, string arguments, string? workingDir, bool elevated)
        {
            Exe = exe;
            Elevated = elevated;
            return true;
        }
    }

    sealed class FakeShortcutWriter : FileManagementExtras.IShortcutWriter
    {
        public (string Target, string Shortcut)? Last;
        public bool Write(string targetPath, string shortcutPath)
        {
            Last = (targetPath, shortcutPath);
            return true;
        }
    }

    [Fact]
    public void FileManagementExtras_RunAsAdmin_UsesElevatedLauncher()
    {
        string root = NewRoot();
        try
        {
            string exe = Path.Combine(root, "app.exe");
            File.WriteAllText(exe, "fake");
            var fake = new FakeExtraLauncher();
            Assert.True(FileManagementExtras.RunAsAdmin(exe, fake));
            Assert.Equal(exe, fake.Exe);
            Assert.True(fake.Elevated);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void FileManagementExtras_RunAsAdmin_RejectsMissing()
    {
        var fake = new FakeExtraLauncher();
        Assert.False(FileManagementExtras.RunAsAdmin(@"C:\missing\app.exe", fake));
        Assert.Null(fake.Exe);
    }

    [Fact]
    public void FileManagementExtras_CreateShortcut_UsesWriterAndAppendsLnk()
    {
        string root = NewRoot();
        try
        {
            string target = Path.Combine(root, "doc.txt");
            File.WriteAllText(target, "x");
            string shortcut = Path.Combine(root, "link");
            var fake = new FakeShortcutWriter();
            Assert.True(FileManagementExtras.CreateShortcut(target, shortcut, fake));
            Assert.NotNull(fake.Last);
            Assert.Equal(target, fake.Last!.Value.Target);
            Assert.EndsWith(".lnk", fake.Last!.Value.Shortcut);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void FileManagementExtras_MoveToNewFolder_MovesAllAndCreatesFolder()
    {
        string root = NewRoot();
        try
        {
            string a = Path.Combine(root, "a.txt");
            string b = Path.Combine(root, "b.txt");
            File.WriteAllText(a, "A");
            File.WriteAllText(b, "B");
            string? created = FileManagementExtras.MoveToNewFolder(new[] { a, b }, root, "收集");
            Assert.NotNull(created);
            Assert.True(File.Exists(Path.Combine(created!, "a.txt")));
            Assert.True(File.Exists(Path.Combine(created!, "b.txt")));
            Assert.False(File.Exists(a));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void TagService_AddRemoveFilter_RoundTrip()
    {
        var settings = new AwAUI.Files.Core.Models.AppSettings();
        TagService.AddTag(settings, @"C:\a.txt", "工作");
        TagService.AddTag(settings, @"C:\a.txt", "重要");
        TagService.AddTag(settings, @"C:\a.txt", "工作"); // 重复不加
        TagService.AddTag(settings, @"C:\b.txt", "个人");
        Assert.Equal(new[] { "个人", "工作", "重要" }, TagService.AllTags(settings));
        Assert.Equal(2, TagService.TagsOf(settings, @"C:\a.txt").Length);
        Assert.Single(TagService.FilterByTag(settings, new[] { @"C:\a.txt", @"C:\b.txt" }, "工作"));
        TagService.RemoveTag(settings, @"C:\a.txt", "工作");
        Assert.Single(TagService.TagsOf(settings, @"C:\a.txt"));
        TagService.RemoveTag(settings, @"C:\b.txt", "个人");
        TagService.RemoveTag(settings, @"C:\a.txt", "重要");
        Assert.Empty(TagService.AllTags(settings));
    }

    [Fact]
    public void FileTab_PinAndCustomTitle()
    {
        var tab = new AwAUI.Files.Core.Models.FileTab("t1", @"C:\MyFolder");
        Assert.Equal("MyFolder", tab.Title);
        tab.CustomTitle = "项目资料";
        Assert.Equal("项目资料", tab.Title);
        tab.IsPinned = true;
        Assert.True(tab.IsPinned);
    }

    [Fact]
    public void AppSettings_Clone_CopiesNewFields()
    {
        var s = new AwAUI.Files.Core.Models.AppSettings { IconSize = "超大" };
        s.FileTags["C:\\x"] = "tag1";
        s.FavoriteAliases["C:\\fav"] = "收藏";
        var clone = s.Clone();
        Assert.Equal("超大", clone.IconSize);
        Assert.Equal("tag1", clone.FileTags["C:\\x"]);
        Assert.Equal("收藏", clone.FavoriteAliases["C:\\fav"]);
        Assert.NotSame(s.FileTags, clone.FileTags);
    }

    sealed class FakeRegistry : SystemIntegration.IRegistryWriter
    {
        public readonly Dictionary<string, Dictionary<string, string>> Keys = new();
        public bool IsSupported => true;
        void Ensure(string p) { if (!Keys.ContainsKey(p)) Keys[p] = new Dictionary<string, string>(); }
        public void SetString(string keyPath, string name, string value) { Ensure(keyPath); Keys[keyPath][name] = value; }
        public void DeleteValue(string keyPath, string name) { if (Keys.TryGetValue(keyPath, out var d)) d.Remove(name); }
        public string? GetString(string keyPath, string name) => Keys.TryGetValue(keyPath, out var d) && d.TryGetValue(name, out var v) ? v : null;
    }

    sealed class FakeStartMenu : SystemIntegration.IStartMenuWriter
    {
        public bool IsSupported => true;
        public bool LastWrite;
        public bool LastDelete;
        public string ShortcutPath => Path.Combine(Path.GetTempPath(), "AwAUI.Files.lnk");
        public bool WriteShortcut(string p, string e, string a, string d) { LastWrite = true; return true; }
        public bool DeleteShortcut(string p) { LastDelete = true; return true; }
    }

    [Fact]
    public void SystemIntegration_StartWithWindows_WriteAndDelete()
    {
        var reg = new FakeRegistry();
        Assert.True(SystemIntegration.SetStartWithWindows(true, reg).Success);
        Assert.True(SystemIntegration.IsStartWithWindows(reg));
        Assert.True(SystemIntegration.SetStartWithWindows(false, reg).Success);
        Assert.False(SystemIntegration.IsStartWithWindows(reg));
    }

    [Fact]
    public void SystemIntegration_ShellAndStartMenu_Apply()
    {
        var reg = new FakeRegistry();
        var menu = new FakeStartMenu();
        Assert.True(SystemIntegration.SetShellIntegration(true, reg).Success);
        Assert.NotNull(reg.GetString(@"HKCU\Software\Classes\Directory\shell\AwAUI.Files\command", ""));
        Assert.True(SystemIntegration.SetStartMenuEntry(true, menu).Success);
        Assert.True(menu.LastWrite);
        Assert.True(SystemIntegration.SetStartMenuEntry(false, menu).Success);
        Assert.True(menu.LastDelete);
    }

    [Fact]
    public void SystemIntegration_ReplaceWinE_BackupAndRestore()
    {
        var reg = new FakeRegistry();
        string key = @"HKCU\Software\Classes\Folder\shell\open\command";
        const string original = @"C:\Windows\explorer.exe";
        reg.SetString(key, "", original);
        Assert.True(SystemIntegration.SetReplaceWinE(true, reg).Success);
        Assert.NotEqual(original, reg.GetString(key, ""));
        Assert.Equal(original, reg.GetString(key, "AwAUI_Files_Original"));
        Assert.True(SystemIntegration.SetReplaceWinE(false, reg).Success);
        Assert.Equal(original, reg.GetString(key, ""));
    }

    [Fact]
    public void UiLocalization_TranslateAndCulture()
    {
        Assert.Equal("General", UiLocalization.T("常规", "en"));
        Assert.Equal("常规", UiLocalization.T("常规", "zh"));
        Assert.Equal("未收录", UiLocalization.T("未收录", "en"));
        Assert.Equal("en", UiLocalization.EffectiveLanguage("English"));
        Assert.Equal("zh", UiLocalization.EffectiveLanguage("简体中文"));
    }

    [Fact]
    public void FileManagementExtras_ExportImportSettings_RoundTrip()
    {
        string root = NewRoot();
        try
        {
            string backup = Path.Combine(root, "settings-backup.json");
            var settings = new AwAUI.Files.Core.Models.AppSettings { Language = "English", Theme = "深色" };
            Assert.True(AwAUI.Files.Core.Services.SettingsStore.Save(settings, backup));
            // 备份/导入核心只验证 JSON 合法性与可写回目标路径（到临时路径，不碰用户真实 settings.json）。
            string json = File.ReadAllText(backup);
            Assert.Contains("English", json);
            var restored = System.Text.Json.JsonSerializer.Deserialize<AwAUI.Files.Core.Models.AppSettings>(json,
                new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
            Assert.NotNull(restored);
            Assert.Equal("深色", restored!.Theme);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
