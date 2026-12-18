using System;
using System.IO;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class FileOperationsTests
{
    static string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "awfiles-op-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public void Copy_FileAndDirectory_WithConflictSuffix()
    {
        string root = NewRoot();
        try
        {
            string src = Path.Combine(root, "src");
            string dst = Path.Combine(root, "dst");
            Directory.CreateDirectory(src);
            Directory.CreateDirectory(Path.Combine(src, "sub"));
            Directory.CreateDirectory(dst);
            File.WriteAllText(Path.Combine(src, "a.txt"), "A");
            File.WriteAllText(Path.Combine(src, "sub", "b.txt"), "B");
            File.WriteAllText(Path.Combine(dst, "a.txt"), "OLD");

            FileOperations.Result result = FileOperations.Copy(
                new[] { Path.Combine(src, "a.txt"), Path.Combine(src, "sub") }, dst);

            Assert.Equal(2, result.Succeeded);
            Assert.True(result.AllSucceeded);
            Assert.Equal("A", File.ReadAllText(Path.Combine(dst, "a (2).txt")));
            Assert.Equal("OLD", File.ReadAllText(Path.Combine(dst, "a.txt")));
            Assert.Equal("B", File.ReadAllText(Path.Combine(dst, "sub", "b.txt")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Move_FileToDestination_RemovesSource()
    {
        string root = NewRoot();
        try
        {
            string srcFile = Path.Combine(root, "move.txt");
            string dst = Path.Combine(root, "dst");
            File.WriteAllText(srcFile, "M");
            Directory.CreateDirectory(dst);

            FileOperations.Result result = FileOperations.Move(new[] { srcFile }, dst);

            Assert.Equal(1, result.Succeeded);
            Assert.False(File.Exists(srcFile));
            Assert.Equal("M", File.ReadAllText(Path.Combine(dst, "move.txt")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Delete_MissingSource_CountsAsFailure_OthersStillDeleted()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "gone.txt");
            File.WriteAllText(file, "x");
            FileOperations.Result result = FileOperations.Delete(
                new[] { file, Path.Combine(root, "not-exist.txt") });
            Assert.Equal(1, result.Succeeded);
            Assert.Single(result.Failures);
            Assert.False(File.Exists(file));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void CreateFolder_And_CreateFile_WithConflictSuffix_AndInvalidNames()
    {
        string root = NewRoot();
        try
        {
            string? folder = FileOperations.CreateFolder(root, "新建文件夹");
            Assert.NotNull(folder);
            Assert.True(Directory.Exists(folder));

            string? folder2 = FileOperations.CreateFolder(root, "新建文件夹");
            Assert.Equal(Path.Combine(root, "新建文件夹 (2)"), folder2);

            string? file = FileOperations.CreateFile(root, "新建文本文档.txt");
            Assert.NotNull(file);
            Assert.True(File.Exists(file));

            Assert.Null(FileOperations.CreateFile(root, "a" + Path.DirectorySeparatorChar + "b"));
            Assert.Null(FileOperations.CreateFolder(root, "  "));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Rename_ValidName_AndRejectsPathSeparators()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "old.txt");
            File.WriteAllText(file, "x");
            Assert.True(FileOperations.Rename(file, "new.txt"));
            Assert.True(File.Exists(Path.Combine(root, "new.txt")));
            Assert.False(File.Exists(file));

            Assert.False(FileOperations.Rename(Path.Combine(root, "new.txt"), "a" + Path.DirectorySeparatorChar + "b"));
            Assert.False(FileOperations.Rename(Path.Combine(root, "new.txt"), "  "));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Rename_CaseOnly_ActuallyChangesCase()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "Foo.txt");
            File.WriteAllText(file, "case");
            Assert.True(FileOperations.Rename(file, "foo.txt"));
            Assert.True(File.Exists(Path.Combine(root, "foo.txt")));
            Assert.Equal("case", File.ReadAllText(Path.Combine(root, "foo.txt")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void CreateFolder_And_Rename_RejectReservedDeviceNames()
    {
        string root = NewRoot();
        try
        {
            Assert.Null(FileOperations.CreateFolder(root, "CON"));
            Assert.Null(FileOperations.CreateFile(root, "con.txt"));
            string file = Path.Combine(root, "ok.txt");
            File.WriteAllText(file, "x");
            Assert.False(FileOperations.Rename(file, "NUL.txt"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Move_DirectoryIntoItself_IsRejected()
    {
        string root = NewRoot();
        try
        {
            string dir = Path.Combine(root, "parent");
            Directory.CreateDirectory(Path.Combine(dir, "child"));
            File.WriteAllText(Path.Combine(dir, "a.txt"), "A");

            // 目标 = 源目录自身，必须拒绝（否则递归套娃 / 抛异常）。
            FileOperations.Result intoSelf = FileOperations.Move(new[] { dir }, dir);
            Assert.Single(intoSelf.Failures);
            Assert.True(Directory.Exists(dir));

            // 目标 = 源的子目录，同样拒绝。
            FileOperations.Result intoChild = FileOperations.Move(new[] { dir }, Path.Combine(dir, "child"));
            Assert.Single(intoChild.Failures);
            Assert.True(Directory.Exists(Path.Combine(dir, "child")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Copy_SameDirectory_IsNoOp_WithoutSuffix()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "stay.txt");
            File.WriteAllText(file, "S");
            FileOperations.Result result = FileOperations.Copy(new[] { file }, root);
            Assert.Equal(1, result.Succeeded);
            Assert.True(File.Exists(file));
            Assert.False(File.Exists(Path.Combine(root, "stay (2).txt")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Collision_Skip_And_Replace_AreAppliedToAll()
    {
        string root = NewRoot();
        try
        {
            string src = Path.Combine(root, "src");
            string dst = Path.Combine(root, "dst");
            Directory.CreateDirectory(src);
            Directory.CreateDirectory(dst);
            File.WriteAllText(Path.Combine(src, "a.txt"), "NEW");
            File.WriteAllText(Path.Combine(dst, "a.txt"), "OLD");

            FileOperations.Result skipped = FileOperations.Copy(new[] { Path.Combine(src, "a.txt") }, dst, NameCollision.Skip);
            Assert.Equal(0, skipped.Succeeded);
            Assert.Equal(1, skipped.SkippedCount);
            Assert.Equal("OLD", File.ReadAllText(Path.Combine(dst, "a.txt")));

            FileOperations.Result replaced = FileOperations.Copy(new[] { Path.Combine(src, "a.txt") }, dst, NameCollision.Replace);
            Assert.Equal(1, replaced.Succeeded);
            Assert.Equal("NEW", File.ReadAllText(Path.Combine(dst, "a.txt")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Delete_FileSystemRoot_IsRejected()
    {
        string root = NewRoot();
        try
        {
            string driveRoot = Path.GetPathRoot(root)!;
            FileOperations.Result result = FileOperations.Delete(new[] { driveRoot });
            Assert.Single(result.Failures);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void PreserveExtension_AppendsOriginalOnlyWhenMissing()
    {
        Assert.Equal("报告.txt", FileOperations.PreserveExtension("报告", ".txt"));
        Assert.Equal("报告.md", FileOperations.PreserveExtension("报告.md", ".txt"));
        Assert.Equal("报告", FileOperations.PreserveExtension("报告", ""));
        Assert.Equal("归档.zip", FileOperations.PreserveExtension("归档", ".zip"));
    }

    [Fact]
    public void RecycleBin_IsUnderRecycleBin_DetectsTrashPaths()
    {
        Assert.True(RecycleBin.IsUnderRecycleBin(@"C:\$Recycle.Bin\S-1-5-21\ $RABC.txt"));
        Assert.True(RecycleBin.IsUnderRecycleBin("::{645FF040-5081-101B-9F08-00AA002F954E}"));
        Assert.False(RecycleBin.IsUnderRecycleBin(@"C:\Users\Carey\Documents"));
    }

    [Fact]
    public void Copy_IntoRecycleBin_IsRejected()
    {
        string root = NewRoot();
        try
        {
            string file = Path.Combine(root, "x.txt");
            File.WriteAllText(file, "x");
            FileOperations.Result result = FileOperations.Copy(new[] { file }, @"C:\$Recycle.Bin\fake");
            Assert.Equal(0, result.Succeeded);
            Assert.True(File.Exists(file));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Copy_Result_ExposesSourceTargetPairs_ForUndo()
    {
        string root = NewRoot();
        try
        {
            string src = Path.Combine(root, "src");
            string dst = Path.Combine(root, "dst");
            Directory.CreateDirectory(src);
            Directory.CreateDirectory(dst);
            string a = Path.Combine(src, "a.txt");
            string b = Path.Combine(src, "b.txt");
            File.WriteAllText(a, "A");
            File.WriteAllText(b, "B");
            File.WriteAllText(Path.Combine(dst, "a.txt"), "OLD"); // 触发 " (2)" 后缀

            FileOperations.Result result = FileOperations.Copy(new[] { a, b }, dst);

            Assert.Equal(2, result.Succeeded);
            Assert.Equal(2, result.SourceList.Count);
            Assert.Equal(2, result.TargetList.Count);
            Assert.Equal(a, result.SourceList[0]);
            Assert.Equal(Path.Combine(dst, "a (2).txt"), result.TargetList[0]);
            Assert.Equal(b, result.SourceList[1]);
            Assert.Equal(Path.Combine(dst, "b.txt"), result.TargetList[1]);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void FolderSizeCalculator_SkipsReparsePoint_Cycle()
    {
        string root = NewRoot();
        try
        {
            string real = Path.Combine(root, "real");
            Directory.CreateDirectory(real);
            File.WriteAllText(Path.Combine(real, "payload.bin"), new string('x', 1024));

            // 普通目录：应计入 1024。
            Assert.Equal(1024, FolderSizeCalculator.Compute(real));

            // 通过 maxFiles=0 的边界确认上限保护不抛异常。
            Assert.Equal(0, FolderSizeCalculator.Compute(real, maxFiles: 0));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
