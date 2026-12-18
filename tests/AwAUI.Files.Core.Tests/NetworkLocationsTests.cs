using System;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class NetworkLocationsTests
{
    [Fact]
    public void List_NeverThrows()
    {
        var locations = NetworkLocations.List();
        Assert.NotNull(locations);
    }

    [Fact]
    public void List_PathsAreUnique()
    {
        var locations = NetworkLocations.List();
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var loc in locations)
            Assert.True(seen.Add(loc.path), "重复路径：" + loc.path);
    }

    [Fact]
    public void Merge_AppendsCustom_WithShareName()
    {
        var discovered = Array.Empty<NetworkLocation>();
        var merged = NetworkLocations.Merge(discovered, new[] { @"\\nas-01\media" });

        Assert.Single(merged);
        Assert.Equal(@"\\nas-01\media", merged[0].path);
        Assert.Equal("media (nas-01)", merged[0].Name);
        Assert.Equal("custom", merged[0].Kind);
    }

    [Fact]
    public void Merge_Duplicate_IsIdempotent()
    {
        var discovered = new[] { new NetworkLocation(@"\\nas-01\media", "media (nas-01)", "mapped") };
        var merged = NetworkLocations.Merge(discovered, new[] { @"\\nas-01\media\", @"\\NAS-01\MEDIA" });

        Assert.Single(merged);
        Assert.Equal("mapped", merged[0].Kind);
    }

    [Fact]
    public void Merge_BlankAndNullPaths_AreSkipped()
    {
        var merged = NetworkLocations.Merge(Array.Empty<NetworkLocation>(), new[] { "  ", "", null! });
        Assert.Empty(merged);
    }

    [Fact]
    public void Merge_NullCustom_ReturnsDiscovered()
    {
        var discovered = new[] { new NetworkLocation(@"\\a\b", "b (a)", "mapped") };
        var merged = NetworkLocations.Merge(discovered, null!);
        Assert.Single(merged);
    }
}
