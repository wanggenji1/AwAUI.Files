using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>避坑批 6：Replace 回滚 / 内容搜索取消与编码 的回归。</summary>
public class OperationSafetyTests
{
    static string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "awsafety-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public void Replace_FailedAfterBackup_OldTargetRestoredNotLost()
    {
        // 通过反射调用内部 Apply，注入一个在写入阶段抛异常的 action，模拟磁盘满/权限失败：
        // 旧目标必须先被改名备份，失败后回滚恢复，绝不能被删掉留下半成品。
        string root = NewRoot();
        try
        {
            string srcDir = Path.Combine(root, "src");
            string dstDir = Path.Combine(root, "dst");
            Directory.CreateDirectory(srcDir);
            Directory.CreateDirectory(dstDir);
            string src = Path.Combine(srcDir, "a.txt");
            string dst = Path.Combine(dstDir, "a.txt");
            File.WriteAllText(src, "NEW");
            File.WriteAllText(dst, "OLD");

            var apply = typeof(FileOperations).GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(apply);
            var throwingAction = new Action<string, string>((_, _) => throw new IOException("injected copy failure"));
            var result = (FileOperations.Result)apply!.Invoke(null, new object[]
            {
                new[] { src }, dstDir, throwingAction, NameCollision.Replace, false, false
            })!;

            Assert.Equal(0, result.Succeeded);
            Assert.Single(result.Failures);
            Assert.True(File.Exists(dst), "旧目标必须还在，不能被 Replace 先删掉");
            Assert.Equal("OLD", File.ReadAllText(dst));
            Assert.Empty(Directory.GetFiles(dstDir, "*.awbak"));
            Assert.True(File.Exists(src), "源不能被破坏");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Replace_Success_LeavesNoBackup()
    {
        string root = NewRoot();
        try
        {
            string srcDir = Path.Combine(root, "src");
            string dstDir = Path.Combine(root, "dst");
            Directory.CreateDirectory(srcDir);
            Directory.CreateDirectory(dstDir);
            string src = Path.Combine(srcDir, "a.txt");
            string dst = Path.Combine(dstDir, "a.txt");
            File.WriteAllText(src, "NEW");
            File.WriteAllText(dst, "OLD");

            FileOperations.Result result = FileOperations.Copy(new[] { src }, dstDir, NameCollision.Replace);

            Assert.Equal(1, result.Succeeded);
            Assert.Equal("NEW", File.ReadAllText(dst));
            Assert.Empty(Directory.GetFiles(dstDir, "*.awbak"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ContentSearch_Precancelled_ThrowsOperationCanceled()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "doc.txt");
            File.WriteAllText(file, "needle");
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.Throws<OperationCanceledException>(() =>
                FileContentSearcher.Matches(file, "needle", cts.Token));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ContentSearch_Utf16NoBom_MatchesAsciiQuery()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "utf16.txt");
            File.WriteAllText(file, "the needle text", new UnicodeEncoding(false, false));
            Assert.True(FileContentSearcher.Matches(file, "needle"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ContentSearch_Utf32Bom_NotMistakenForUtf16()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "utf32.txt");
            File.WriteAllText(file, "the needle text", new UTF32Encoding(false, true));
            Assert.True(FileContentSearcher.Matches(file, "needle"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ContentSearch_NulInTextFile_IsTreatedAsBinary()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "fake.txt");
            File.WriteAllBytes(file, new byte[] { (byte)'n', (byte)'e', 0, (byte)'e', (byte)'d' });
            Assert.False(FileContentSearcher.Matches(file, "need"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void DirectorySearch_Precancelled_ReturnsEmptyGracefully()
    {
        string root = NewRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "doc.txt"), "needle");
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            // 目录枚举层用 IsCancellationRequested→break 优雅停止（不抛），内容读取层用 ThrowIfCancellationRequested
            // 真正打断阻塞 IO。两层语义不同但都能终止搜索。
            FileEntry[] result = DirectoryScanner.Search(root, "needle", false,
                cancellationToken: cts.Token, searchContent: true);
            Assert.Empty(result);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Journal_BeginProgressComplete_LeavesNoUnfinished()
    {
        string dir = Path.Combine(NewRoot(), "journal");
        string id = OperationJournal.Begin("move", new[] { "a.txt", "b.txt" }, "D:\\dst", "GenerateUnique", dir);
        try
        {
            OperationJournal.Entry[] pending = OperationJournal.FindUnfinished(dir);
            Assert.Single(pending);
            Assert.Equal(2, pending[0].TotalCount);
            Assert.Equal(0, pending[0].DoneCount);
            Assert.Equal(new[] { "a.txt", "b.txt" }, pending[0].Sources);

            OperationJournal.UpdateProgress(id, 1, dir);
            Assert.Equal(1, OperationJournal.FindUnfinished(dir)[0].DoneCount);

            OperationJournal.Complete(id, dir);
            Assert.Empty(OperationJournal.FindUnfinished(dir));
        }
        finally { Directory.Delete(Path.GetDirectoryName(dir)!, recursive: true); }
    }

    [Fact]
    public void Journal_CrashBeforeComplete_SurvivesAsUnfinished_WithRealProgress()
    {
        string dir = Path.Combine(NewRoot(), "journal");
        string id = OperationJournal.Begin("copy", new[] { "a", "b", "c" }, "D:\\dst", "Replace", dir);
        try
        {
            // 模拟"做到一半崩溃"：只更新进度，不调用 Complete。
            OperationJournal.UpdateProgress(id, 2, dir);
            OperationJournal.Entry[] pending = OperationJournal.FindUnfinished(dir);
            Assert.Single(pending);
            Assert.Equal(2, pending[0].DoneCount);
            Assert.Equal(3, pending[0].TotalCount);
            Assert.Contains("2/3", OperationJournal.Describe(pending[0]));
        }
        finally { Directory.Delete(Path.GetDirectoryName(dir)!, recursive: true); }
    }

    [Fact]
    public void Journal_CorruptAndTmpFiles_AreSkipped()
    {
        string dir = Path.Combine(NewRoot(), "journal");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "bad.json"), "{ not json");
            File.WriteAllText(Path.Combine(dir, "half.json.tmp"), "{}");
            OperationJournal.Begin("move", new[] { "ok.txt" }, "D:\\dst", "Skip", dir);
            OperationJournal.Entry[] pending = OperationJournal.FindUnfinished(dir);
            Assert.Single(pending);
            Assert.Equal("ok.txt", pending[0].Sources[0]);
        }
        finally { Directory.Delete(Path.GetDirectoryName(dir)!, recursive: true); }
    }
}
