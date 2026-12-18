using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>避坑批 5：设置持久化 / 树去重 / 格式化 / 最近文件 的回归。</summary>
public class SettingsRobustnessTests
{
    [Fact]
    public void DeserializedNullCollections_NormalizeToWritableEmpty()
    {
        var settings = new AppSettings
        {
            FavoritePaths = null!,
            SearchQueries = null!,
            PathHistory = null!,
            RecentCommands = null!,
            FolderViews = null!,
        };

        SettingsStore.NormalizeCollections(settings);

        Assert.NotNull(settings.FavoritePaths);
        Assert.NotNull(settings.SearchQueries);
        Assert.NotNull(settings.PathHistory);
        Assert.NotNull(settings.RecentCommands);
        Assert.NotNull(settings.FolderViews);
        // 归一化后可安全执行业务写法（AddRange / 索引赋值），不再 NRE。
        settings.FavoritePaths.Add("C:\\x");
        settings.FolderViews["c:\\x"] = "grid";
    }

    [Fact]
    public void Clone_WithNullCollections_DoesNotThrow()
    {
        var settings = new AppSettings
        {
            FavoritePaths = null!, SearchQueries = null!, PathHistory = null!, RecentCommands = null!, FolderViews = null!
        };

        AppSettings clone = settings.Clone();

        Assert.NotNull(clone.FavoritePaths);
        Assert.NotNull(clone.FolderViews);
        Assert.NotNull(clone.RecentCommands);
        Assert.Empty(clone.PathHistory);
    }

    [Fact]
    public void Save_ReturnsTrue_AndRoundTrips()
    {
        string root = Path.Combine(Path.GetTempPath(), "awsave-ok-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(root, "settings.json");
            var settings = new AppSettings();
            settings.FavoritePaths.Add("C:\\fav");
            settings.RecentCommands.Add("cmd.a");

            Assert.True(SettingsStore.Save(settings, path));
            Assert.True(File.Exists(path));
            Assert.False(File.Exists(path + ".tmp"), "原子写后临时文件应被 Move 掉");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Save_UnwritablePath_ReturnsFalse()
    {
        // 目标路径指向一个已存在的目录：File.Move(temp, 目录) 抛 IOException → Save 返回 false 不抛。
        string root = Path.Combine(Path.GetTempPath(), "awsave-bad-" + Guid.NewGuid().ToString("N"));
        string asDirectory = Path.Combine(root, "occupied");
        Directory.CreateDirectory(asDirectory);
        try
        {
            Assert.False(SettingsStore.Save(new AppSettings(), asDirectory));
            Assert.False(SettingsStore.Save(null!, Path.Combine(root, "x.json")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RecentCommands_CloneAndReset_RoundTrips()
    {
        var settings = new AppSettings();
        settings.RecentCommands.AddRange(new[] { "cmd.a", "cmd.b" });

        AppSettings clone = settings.Clone();
        Assert.Equal(new[] { "cmd.a", "cmd.b" }, clone.RecentCommands);
        clone.RecentCommands.Add("cmd.c");
        Assert.Equal(2, settings.RecentCommands.Count); // 深拷贝，互不污染

        settings.ResetToDefaults();
        Assert.Empty(settings.RecentCommands); // 反射恢复默认值路径包含新字段
    }

    [Fact]
    public void Flatten_DuplicateRoots_EmittedOnce()
    {
        string root = Path.Combine(Path.GetTempPath(), "awdup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var folder = new FileEntry("dup", root, true, false, 0, DateTimeOffset.UnixEpoch, "", "文件夹", "—", "");
            var sameCase = new FileEntry("DUP", root.ToUpperInvariant(), true, false, 0, DateTimeOffset.UnixEpoch, "", "文件夹", "—", "");

            FileEntry[] rows = FileTreeFlattener.Flatten(
                new[] { folder, folder, sameCase }, new HashSet<string>());

            Assert.Single(rows);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void FileSizeFormatter_NegativeBytes_ReturnsDash()
    {
        Assert.Equal("—", FileSizeFormatter.Format(-1, binary: true));
        Assert.Equal("—", FileSizeFormatter.Format(-1, binary: false));
        Assert.Equal("—", FileSizeFormatter.Format(long.MinValue));
    }

    [Fact]
    public void SettingsSearch_NullTitleOrKey_DoesNotThrow()
    {
        Assert.True(SettingsSearch.Matches(null, null, null, null));
        Assert.True(SettingsSearch.Matches("x", null, "key-x", null));
        Assert.False(SettingsSearch.Matches("zzz", null, null, "hint"));
    }

    [Fact]
    public void RecentFiles_DirectoryCandidate_ExpandsToNewestFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), "awrecent-dir-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string oldFile = Path.Combine(root, "old.txt");
            string newFile = Path.Combine(root, "new.txt");
            File.WriteAllText(oldFile, "a");
            File.WriteAllText(newFile, "b");
            File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddDays(-3));
            File.SetLastWriteTimeUtc(newFile, DateTime.UtcNow.AddMinutes(-2));

            // 候选是文件夹路径（收藏夹/地址栏历史就是这个口径）。
            RecentFile[] recent = HomeData.GetRecentFiles(new[] { root });

            Assert.Equal(2, recent.Length);
            Assert.Equal("new.txt", recent[0].Name);
            Assert.Equal(newFile, recent[0].FullPath);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RecentFiles_SameFileViaDifferentCandidateForms_Deduped()
    {
        string root = Path.Combine(Path.GetTempPath(), "awrecent-dedup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "same.txt");
            File.WriteAllText(file, "x");

            RecentFile[] recent = HomeData.GetRecentFiles(new[] { file, root, file + Path.DirectorySeparatorChar });

            Assert.All(recent, r => Assert.Equal("same.txt", r.Name));
            Assert.Equal(recent.Length, recent.Select(r => r.FullPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RecentFiles_MaxZero_ReturnsEmpty()
    {
        Assert.Empty(HomeData.GetRecentFiles(new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }, max: 0));
        Assert.Empty(HomeData.GetRecentFiles(max: -5));
    }

    [Fact]
    public void AttributesEditor_SystemFile_RejectedWhenProtectionOff()
    {
        if (!OperatingSystem.IsWindows()) return;
        string root = Path.Combine(Path.GetTempPath(), "awsysattr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "sys.ini");
        try
        {
            File.WriteAllText(file, "x");
            File.SetAttributes(file, FileAttributes.System);

            Assert.False(FileAttributesEditor.Set(file, true, false, allowProtectedSystem: false));
            Assert.True(FileAttributesEditor.Set(file, true, false, allowProtectedSystem: true));
            Assert.True(FileAttributesEditor.Read(file)!.ReadOnly);
        }
        finally
        {
            if (File.Exists(file)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }
            Directory.Delete(root, recursive: true);
        }
    }
}
