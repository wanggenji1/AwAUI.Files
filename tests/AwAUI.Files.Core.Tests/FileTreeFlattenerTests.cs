using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwAUI.Files.Core.Models;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class FileTreeFlattenerTests
{
    [Fact]
    public void Flatten_NoExpanded_ReturnsRootsUnchanged()
    {
        string root = CreateTree();
        try
        {
            FileEntry[] roots = DirectoryScanner.Scan(root);
            FileEntry[] rows = FileTreeFlattener.Flatten(roots, new HashSet<string>());
            Assert.Equal(roots.Length, rows.Length);
            Assert.All(rows, r => Assert.Equal(0, r.Depth));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Flatten_ExpandedFolder_InsertsChildrenWithDepthAndCaret()
    {
        string root = CreateTree();
        try
        {
            FileEntry[] roots = DirectoryScanner.Scan(root);
            FileEntry folder = roots.Single(e => e.Name == "alpha");
            var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { folder.FullPath };

            FileEntry[] rows = FileTreeFlattener.Flatten(roots, expanded);

            int alphaIndex = Array.FindIndex(rows, r => r.Name == "alpha");
            Assert.True(alphaIndex >= 0);
            Assert.True(rows[alphaIndex].TreeExpanded);
            Assert.True(rows[alphaIndex].Expandable);
            Assert.Equal("child-a.txt", rows[alphaIndex + 1].Name);
            Assert.Equal(1, rows[alphaIndex + 1].Depth);
            Assert.True(rows.Single(r => r.Name == "beta.txt").Expandable == false);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Flatten_CyclicExpandedSet_NoInfiniteLoop()
    {
        string root = CreateTree();
        try
        {
            FileEntry[] roots = DirectoryScanner.Scan(root);
            // 把一个目录当成自己的子项展开集合，visiting 集合应阻止递归环。
            var expanded = new HashSet<string>();
            foreach (FileEntry e in roots) expanded.Add(e.FullPath);
            FileEntry[] rows = FileTreeFlattener.Flatten(roots, expanded);
            Assert.True(rows.Length > 0);
            Assert.True(rows.Length <= FileTreeFlattener.MaxTotalRows);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    static string CreateTree()
    {
        string root = Path.Combine(Path.GetTempPath(), "awtree-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "alpha"));
        File.WriteAllText(Path.Combine(root, "alpha", "child-a.txt"), "x");
        File.WriteAllText(Path.Combine(root, "beta.txt"), "x");
        return root;
    }
}
