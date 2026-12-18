namespace AwAUI.Files.Core.Models;

public sealed class RecentFile
{
    public string Name { get; }
    public string Location { get; }
    public string When { get; }
    public string Kind { get; }
    /// <summary>文件完整路径，供点击打开/定位。空表示历史记录已失效。</summary>
    public string FullPath { get; }

    public RecentFile(string name, string location, string when, string kind, string fullPath = "")
    {
        Name = name;
        Location = location;
        When = when;
        Kind = kind;
        FullPath = fullPath;
    }
}
