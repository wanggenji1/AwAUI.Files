using System;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>网络位置对话框核心逻辑：UNC/SFTP/WebDAV 规范化、校验、命令生成、连接编排。</summary>
public class NetworkShareServiceTests
{
    [Fact]
    public void BuildUnc_NormalizesServerAndShare()
    {
        Assert.Equal(@"\\NAS-01\media", NetworkShareService.BuildUnc("  NAS-01 ", "/media/"));
        Assert.Equal(@"\\192.168.1.10", NetworkShareService.BuildUnc("192.168.1.10", "  "));
        Assert.Equal("", NetworkShareService.BuildUnc("  ", "share"));
    }

    [Fact]
    public void BuildSftpUri_DefaultsPort22_AndTrimsPath()
    {
        Assert.Equal("sftp://host:22/upload", NetworkShareService.BuildSftpUri("host", "", "/upload"));
        Assert.Equal("sftp://host:2222/", NetworkShareService.BuildSftpUri("host", "2222", null));
        Assert.Equal("sftp://host:22/", NetworkShareService.BuildSftpUri("host", "bad-port", ""));
    }

    [Fact]
    public void BuildWebDavUri_AddsHttps_WhenNoScheme()
    {
        Assert.Equal("https://dav.example.com/dir", NetworkShareService.BuildWebDavUri("dav.example.com/", "/dir", true));
        Assert.Equal("http://dav.example.com", NetworkShareService.BuildWebDavUri("http://dav.example.com", "", false));
    }

    [Theory]
    [InlineData("z", true)]
    [InlineData("Z", true)]
    [InlineData("ZZ", false)]
    [InlineData("1", false)]
    [InlineData("", false)]
    public void IsValidDriveLetter_OnlySingleAsciiLetter(string letter, bool expected)
    {
        Assert.Equal(expected, NetworkShareService.IsValidDriveLetter(letter));
    }

    [Fact]
    public void NormalizeDriveLetter_UppercasesAndAppendsColon()
    {
        Assert.Equal("Z:", NetworkShareService.NormalizeDriveLetter(" z "));
        Assert.Equal("", NetworkShareService.NormalizeDriveLetter("bad"));
    }

    [Fact]
    public void Validate_RequiresServer_PerProtocol()
    {
        var smb = new NetworkShareRequest(NetworkShareKind.SharedFolder, "  ", "", "", "", "", "", false);
        Assert.Contains("服务器名或地址", NetworkShareService.Validate(smb)!);
        var sftpNoHost = new NetworkShareRequest(NetworkShareKind.Sftp, "  ", "", "", "", "", "", false);
        Assert.Contains("SFTP 主机名", NetworkShareService.Validate(sftpNoHost)!);
        var davNoHost = new NetworkShareRequest(NetworkShareKind.WebDav, "", "", "", "", "", "", false);
        Assert.Contains("WebDAV 地址", NetworkShareService.Validate(davNoHost)!);
    }

    [Fact]
    public void Validate_RejectsMultiCharDrive()
    {
        var sftp = new NetworkShareRequest(NetworkShareKind.Sftp, "host", "", "", "ZZ", "", "", false);
        Assert.Contains("驱动器号", NetworkShareService.Validate(sftp)!);
    }

    [Fact]
    public void BuildMapCommand_UsesNetUse_ForSharedFolder()
    {
        var req = new NetworkShareRequest(NetworkShareKind.SharedFolder, "NAS", "media", "", "Z", "user", "pwd", true);
        string cmd = NetworkShareService.BuildMapCommand(req);
        Assert.Contains("net use Z:", cmd);
        Assert.Contains(@"\\NAS\media", cmd);
        Assert.Contains("/user:user", cmd);
        Assert.Contains("/persistent:yes", cmd);
    }

    [Fact]
    public void BuildMapCommand_UsesRclone_ForSftpAndWebDav()
    {
        var sftp = new NetworkShareRequest(NetworkShareKind.Sftp, "host", "2222", "/up", "", "", "", false);
        Assert.Contains("rclone mount sftp://host:2222/up", NetworkShareService.BuildMapCommand(sftp));
        var dav = new NetworkShareRequest(NetworkShareKind.WebDav, "https://dav.example.com", "", "/dir", "", "", "", false);
        Assert.Contains("rclone mount webdav:https://dav.example.com/dir", NetworkShareService.BuildMapCommand(dav));
    }

    [Fact]
    public void Connect_SharedFolder_NoDrive_DoesNotInvokeRunner()
    {
        var runner = new RecordingRunner(0, "");
        var req = new NetworkShareRequest(NetworkShareKind.SharedFolder, "NAS", "media", "", "", "", "", false);
        var result = NetworkShareService.Connect(req, runner);
        Assert.True(result.Ok);
        Assert.Equal(@"\\NAS\media", result.Location);
        Assert.Equal(0, runner.Calls); // 未填驱动器号时不执行 net use
    }

    [Fact]
    public void Connect_SharedFolder_MappingFailure_StillSavesLocation()
    {
        var runner = new RecordingRunner(2, "系统错误 67");
        var req = new NetworkShareRequest(NetworkShareKind.SharedFolder, "NAS", "media", "", "Z", "", "", false);
        var result = NetworkShareService.Connect(req, runner);
        Assert.Equal(1, runner.Calls);
        Assert.Equal(@"\\NAS\media", result.Location);
        Assert.Contains("映射失败", result.Message);
    }

    [Fact]
    public void Connect_Sftp_SavesUri_AndReturnsMapCommand()
    {
        var req = new NetworkShareRequest(NetworkShareKind.Sftp, "host", "22", "/up", "", "", "", false);
        var result = NetworkShareService.Connect(req, new RecordingRunner(0, ""));
        Assert.True(result.Ok);
        Assert.Equal("sftp://host:22/up", result.Location);
        Assert.NotNull(result.MapCommand);
        Assert.Contains("rclone", result.MapCommand!);
    }

    [Fact]
    public void Connect_InvalidRequest_ReturnsFailure()
    {
        var req = new NetworkShareRequest(NetworkShareKind.SharedFolder, "", "", "", "", "", "", false);
        var result = NetworkShareService.Connect(req, new RecordingRunner(0, ""));
        Assert.False(result.Ok);
        Assert.Equal("", result.Location);
    }

    [Fact]
    public void IsTerminalCommand_RecognizesCommonAliases()
    {
        Assert.True(ExternalTools.IsTerminalCommand("cmd"));
        Assert.True(ExternalTools.IsTerminalCommand("CMD:"));
        Assert.True(ExternalTools.IsTerminalCommand(" powershell "));
        Assert.True(ExternalTools.IsTerminalCommand("终端"));
        Assert.False(ExternalTools.IsTerminalCommand("C:\\Windows"));
    }

    sealed class RecordingRunner : ICommandRunner
    {
        private readonly int _code;
        private readonly string _output;
        public int Calls { get; private set; }
        public RecordingRunner(int code, string output) { _code = code; _output = output; }
        public (int, string) Run(string fileName, string arguments, int timeoutMs)
        {
            Calls++;
            return (_code, _output);
        }
    }
}
