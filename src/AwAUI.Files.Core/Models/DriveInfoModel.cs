namespace AwAUI.Files.Core.Models;

public sealed class DriveInfoModel
{
    public string Name { get; }
    public string Label { get; }
    public long AvailableBytes { get; }
    public long TotalBytes { get; }
    public double UsedPercent { get; }
    public string AvailableText { get; }
    public string TotalText { get; }

    public DriveInfoModel(
        string name,
        string label,
        long availableBytes,
        long totalBytes,
        double usedPercent,
        string availableText,
        string totalText)
    {
        Name = name;
        Label = label;
        AvailableBytes = availableBytes;
        TotalBytes = totalBytes;
        UsedPercent = usedPercent;
        AvailableText = availableText;
        TotalText = totalText;
    }
}
