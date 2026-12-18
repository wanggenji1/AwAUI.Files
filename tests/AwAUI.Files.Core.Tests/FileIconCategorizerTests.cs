using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

public class FileIconCategorizerTests
{
    [Theory]
    [InlineData("pptx", FileIconCategorizer.Slides)]
    [InlineData("md", FileIconCategorizer.Markdown)]
    [InlineData("ini", FileIconCategorizer.Config)]
    [InlineData("ps1", FileIconCategorizer.Script)]
    [InlineData("json", FileIconCategorizer.Data)]
    [InlineData("sqlite", FileIconCategorizer.Database)]
    [InlineData("msi", FileIconCategorizer.Installer)]
    [InlineData("dll", FileIconCategorizer.Library)]
    [InlineData("ttf", FileIconCategorizer.Font)]
    [InlineData("srt", FileIconCategorizer.Subtitle)]
    [InlineData("m3u8", FileIconCategorizer.Playlist)]
    [InlineData("vcf", FileIconCategorizer.Contact)]
    [InlineData("eml", FileIconCategorizer.Mail)]
    [InlineData("url", FileIconCategorizer.Link)]
    [InlineData("torrent", FileIconCategorizer.Torrent)]
    [InlineData("epub", FileIconCategorizer.Ebook)]
    [InlineData("heic", FileIconCategorizer.Raw)]
    [InlineData("log", FileIconCategorizer.Log)]
    public void ForExtension_MapsNewCategories(string extension, string expected)
    {
        Assert.Equal(expected, FileIconCategorizer.ForExtension(extension));
    }

    [Theory]
    [InlineData(".PNG", FileIconCategorizer.Image)]
    [InlineData(" .TXT ", FileIconCategorizer.Text)]
    [InlineData("", FileIconCategorizer.Generic)]
    [InlineData("   ", FileIconCategorizer.Generic)]
    [InlineData(".", FileIconCategorizer.Generic)]
    [InlineData("unknown-xyz", FileIconCategorizer.Generic)]
    public void ForExtension_IsCaseInsensitive_HandlesDotAndFallback(string extension, string expected)
    {
        Assert.Equal(expected, FileIconCategorizer.ForExtension(extension));
    }

    [Fact]
    public void ForExtension_KeepsExistingCategoriesStable()
    {
        Assert.Equal(FileIconCategorizer.Sheet, FileIconCategorizer.ForExtension("csv"));
        Assert.Equal(FileIconCategorizer.Archive, FileIconCategorizer.ForExtension("zip"));
        Assert.Equal(FileIconCategorizer.Code, FileIconCategorizer.ForExtension("cs"));
        Assert.Equal(FileIconCategorizer.Pdf, FileIconCategorizer.ForExtension("pdf"));
        Assert.Equal(FileIconCategorizer.App, FileIconCategorizer.ForExtension("exe"));
    }
}
