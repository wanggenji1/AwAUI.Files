using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class PathSafetyTests
{
    [Theory]
    [InlineData("CON", true)]
    [InlineData("con.txt", true)]
    [InlineData("NUL", true)]
    [InlineData("COM1.log", true)]
    [InlineData("LPT9", true)]
    [InlineData("CONSOLE", false)]
    [InlineData("COM10", false)]
    [InlineData("report.txt", false)]
    public void ReservedDeviceNames_AreDetected_WithBoundary(string name, bool expected)
    {
        Assert.Equal(expected, PathSafety.IsReservedDeviceName(name));
    }

    [Theory]
    [InlineData("ok.txt", true)]
    [InlineData("  spaced  ", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("trailing.", false)]
    [InlineData("CON.txt", false)]
    [InlineData("a/b", false)]
    public void IsValidFileName_RejectsReservedAndTrailingDot(string name, bool expected)
    {
        Assert.Equal(expected, PathSafety.IsValidFileName(name));
    }

    [Fact]
    public void IsWithin_UsesPathBoundary_NotPrefixSubstring()
    {
        Assert.True(PathSafety.IsWithin(@"C:\a\b.txt", @"C:\a"));
        Assert.True(PathSafety.IsWithin(@"C:\a", @"C:\a"));
        Assert.False(PathSafety.IsWithin(@"C:\ab\c.txt", @"C:\a"));
        Assert.False(PathSafety.IsWithin(@"C:\a", @"C:\a\b"));
    }

    [Fact]
    public void IsWithin_IsCaseInsensitive_AndNormalizesSeparators()
    {
        Assert.True(PathSafety.IsWithin(@"C:/Users/Carey/File.TXT", @"c:\users\carey"));
    }

    [Fact]
    public void NormalizeKey_StripsDevicePrefix_AndTrailingSeparator()
    {
        Assert.Equal(@"c:\users\carey", PathSafety.NormalizeKey(@"\\?\C:\Users\Carey\"));
    }

    [Fact]
    public void IsFileSystemRoot_DetectsDriveRoot_ButNotSubfolder()
    {
        string root = System.IO.Path.GetPathRoot(System.IO.Path.GetTempPath())!;
        Assert.True(PathSafety.IsFileSystemRoot(root));
        Assert.False(PathSafety.IsFileSystemRoot(System.IO.Path.GetTempPath()));
    }
}
