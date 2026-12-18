using System;
using System.IO;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class RecycleBinTests
{
    [Fact]
    public void IsSupported_MatchesCurrentOS()
    {
        Assert.Equal(OperatingSystem.IsWindows(), RecycleBin.IsSupported);
    }

    [Fact]
    public void MoveToRecycleBin_NonWindows_ReturnsFalse()
    {
        if (OperatingSystem.IsWindows()) return;
        Assert.False(RecycleBin.MoveToRecycleBin(new[] { Path.GetTempFileName() }));
    }

    [Fact]
    public void MoveToRecycleBin_EmptyPaths_ReturnsTrue()
    {
        Assert.True(RecycleBin.MoveToRecycleBin(Array.Empty<string>()));
    }
}
