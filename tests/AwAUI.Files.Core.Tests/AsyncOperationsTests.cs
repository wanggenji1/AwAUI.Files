using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class AsyncOperationsTests
{
    static string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-async-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public async Task CopyAsync_ReportsProgress_PerItem()
    {
        string root = NewRoot();
        try
        {
            string src = Path.Combine(root, "src");
            string dst = Path.Combine(root, "dst");
            Directory.CreateDirectory(src);
            for (int i = 0; i < 3; i++)
                File.WriteAllText(Path.Combine(src, "f" + i + ".txt"), "x" + i);

            var seen = new List<FileOperations.Progress>();
            var progress = new Progress<FileOperations.Progress>(p => seen.Add(p));
            FileOperations.Result result = await FileOperations.CopyAsync(
                Directory.GetFiles(src), dst, progress);

            Assert.Equal(3, result.Succeeded);
            Assert.Empty(result.Failures);
            Assert.Equal(3, Directory.GetFiles(dst).Length);
            Assert.True(seen.Count >= 3);
            Assert.Equal(3, seen[seen.Count - 1].Done);
            Assert.Equal(3, seen[seen.Count - 1].Total);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task DeleteAsync_Cancellation_StopsEarly()
    {
        string root = NewRoot();
        try
        {
            string dir = Path.Combine(root, "items");
            Directory.CreateDirectory(dir);
            for (int i = 0; i < 8; i++)
                File.WriteAllText(Path.Combine(dir, "f" + i + ".txt"), "x");

            using var cts = new CancellationTokenSource();
            // Cancel from the progress callback so cancellation lands mid-batch.
            var cancelProgress = new Progress<FileOperations.Progress>(p =>
            {
                if (p.Done >= 2) cts.Cancel();
            });

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                FileOperations.DeleteAsync(Directory.GetFiles(dir), cancelProgress, cts.Token));

            // A guarded partial batch must leave at least one file undeleted.
            Assert.True(Directory.GetFiles(dir).Length > 0);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void AppSettings_Clone_DeepCopiesPathHistory()
    {
        var settings = new AppSettings();
        settings.PathHistory.Add(@"C:\Windows");
        AppSettings clone = settings.Clone();
        clone.PathHistory.Add(@"D:\Data");

        Assert.Single(settings.PathHistory);
        Assert.Equal(2, clone.PathHistory.Count);
    }

    [Fact]
    public void AppSettings_Clone_DeepCopiesFolderViews()
    {
        var settings = new AppSettings();
        settings.FolderViews[@"c:\users"] = "grid";
        AppSettings clone = settings.Clone();
        clone.FolderViews[@"c:\users"] = "list";
        clone.FolderViews[@"d:\data"] = "grid";

        Assert.Equal("grid", settings.FolderViews[@"c:\users"]);
        Assert.Single(settings.FolderViews);
        Assert.Equal(2, clone.FolderViews.Count);
    }

    [Fact]
    public void AppSettings_ResetToDefaults_ClearsFolderViews()
    {
        var settings = new AppSettings();
        settings.FolderViews[@"c:\users"] = "grid";
        settings.ResetToDefaults();

        Assert.Empty(settings.FolderViews);
    }
}
