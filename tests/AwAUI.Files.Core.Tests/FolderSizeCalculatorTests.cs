using System;
using System.IO;
using System.Threading;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>避坑批 10：目录大小计算的取消语义与重解析点跳过回归。</summary>
public class FolderSizeCalculatorTests
{
    static string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "awdirsize-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public void Compute_SumsFilesRecursively()
    {
        string root = NewRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "sub"));
            File.WriteAllBytes(Path.Combine(root, "a.bin"), new byte[100]);
            File.WriteAllBytes(Path.Combine(root, "sub", "b.bin"), new byte[250]);

            Assert.Equal(350, FolderSizeCalculator.Compute(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Compute_MissingPath_ReturnsZero()
    {
        Assert.Equal(0, FolderSizeCalculator.Compute(Path.Combine(Path.GetTempPath(), "aw-missing-" + Guid.NewGuid().ToString("N"))));
    }

    [Fact]
    public void Compute_Precancelled_ThrowsOperationCanceled()
    {
        string root = NewRoot();
        try
        {
            File.WriteAllBytes(Path.Combine(root, "a.bin"), new byte[10]);
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() => FolderSizeCalculator.Compute(root, cts.Token));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Compute_MaxFiles_LimitsEnumeration()
    {
        string root = NewRoot();
        try
        {
            for (int i = 0; i < 5; i++) File.WriteAllBytes(Path.Combine(root, "f" + i + ".bin"), new byte[10]);
            // 上限 2：只累加前两个文件，不会因遍历更多文件而超过 20 字节。
            long size = FolderSizeCalculator.Compute(root, maxFiles: 2);
            Assert.True(size > 0 && size <= 20, "maxFiles 应限制累加的文件数，实际 " + size);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
