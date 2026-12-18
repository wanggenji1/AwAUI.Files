using System;
using System.Diagnostics;
using System.Globalization;

namespace AwAUI.Files.Core.Services;

/// <summary>网络位置协议：对应「添加网络位置」对话框的三个页签。</summary>
public enum NetworkShareKind
{
    SharedFolder,
    Sftp,
    WebDav,
}

/// <summary>「添加网络位置」对话框收集到的原始输入（纯数据，UI 无关）。</summary>
/// <param name="Kind">协议类型</param>
/// <param name="Server">服务器 / 主机名 / URL</param>
/// <param name="Share">共享名（SMB）或端口（SFTP）</param>
/// <param name="Path">远端路径（SFTP / WebDAV 可选子目录）</param>
/// <param name="DriveLetter">驱动器号（单个字母，可空）</param>
/// <param name="UserName">用户名</param>
/// <param name="Password">密码（不写入设置文件）</param>
/// <param name="RememberCredentials">记住凭据（net use /persistent:yes）</param>
public sealed record NetworkShareRequest(
    NetworkShareKind Kind,
    string Server,
    string Share,
    string Path,
    string DriveLetter,
    string UserName,
    string Password,
    bool RememberCredentials);

/// <summary>
/// 连接结果。Ok=true 表示位置已可用或已保存；MapCommand 给出可复制到终端的挂载命令
/// （SFTP/WebDAV 需要第三方客户端，应用本身不假装已完成挂载）。
/// </summary>
public sealed record NetworkShareResult(bool Ok, string Location, string Message, string? MapCommand);

/// <summary>外部命令执行抽象，便于单测注入（真机默认 <see cref="ProcessCommandRunner"/>）。</summary>
public interface ICommandRunner
{
    (int ExitCode, string Output) Run(string fileName, string arguments, int timeoutMs);
}

/// <summary>用 Process 执行命令，超时 Kill，输出截断防内存膨胀。</summary>
public sealed class ProcessCommandRunner : ICommandRunner
{
    public (int, string) Run(string fileName, string arguments, int timeoutMs)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        using Process? process = Process.Start(psi);
        if (process is null) return (-1, "无法启动命令");
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        if (!process.WaitForExit(timeoutMs))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return (-1, "命令超时" + (output.Length > 0 ? "：" + output : ""));
        }
        if (output.Length > 2000) output = output.Substring(0, 2000);
        return (process.ExitCode, output);
    }
}

/// <summary>
/// 网络位置纯逻辑：UNC/SFTP/WebDAV 地址规范化、字段校验、挂载命令生成、连接编排。
/// Core 层只依赖 BCL，命令执行经 <see cref="ICommandRunner"/> 注入，可完整单测。
/// </summary>
public static class NetworkShareService
{
    public static string NormalizeServer(string? server) =>
        (server ?? "").Trim().Trim('\\', '/').Replace('/', '\\');

    public static string NormalizeShare(string? share) =>
        (share ?? "").Trim().Trim('\\', '/').Replace('/', '\\');

    /// <summary>\\server\share：server 必填，share 可空（表示仅连接到服务器）。</summary>
    public static string BuildUnc(string? server, string? share)
    {
        string s = NormalizeServer(server);
        string h = NormalizeShare(share);
        if (s.Length == 0) return "";
        return @"\\" + s + (h.Length > 0 ? @"\" + h : "");
    }

    /// <summary>sftp://host:port/path，端口非法回退 22。</summary>
    public static string BuildSftpUri(string? host, string? port, string? path)
    {
        string h = (host ?? "").Trim();
        if (h.Length == 0) return "";
        int p = int.TryParse(port, out int n) && n > 0 && n <= 65535 ? n : 22;
        string tail = (path ?? "").Trim().TrimStart('/');
        return "sftp://" + h + ":" + p.ToString(CultureInfo.InvariantCulture) + "/" + tail;
    }

    /// <summary>WebDAV URL：没写协议时按 https 参数补 http/https。</summary>
    public static string BuildWebDavUri(string? host, string? path, bool https)
    {
        string h = (host ?? "").Trim().TrimEnd('/');
        if (h.Length == 0) return "";
        if (!h.Contains("://", StringComparison.Ordinal))
            h = (https ? "https://" : "http://") + h;
        string tail = (path ?? "").Trim();
        return tail.Length > 0 ? h + "/" + tail.TrimStart('/') : h;
    }

    public static bool IsValidDriveLetter(string? letter)
    {
        string s = (letter ?? "").Trim();
        return s.Length == 1 && char.IsAsciiLetter(s[0]);
    }

    public static string NormalizeDriveLetter(string? letter)
    {
        string s = (letter ?? "").Trim();
        return IsValidDriveLetter(s) ? s.ToUpperInvariant() + ":" : "";
    }

    /// <summary>校验对话框输入，返回错误文案；合法返回 null。</summary>
    public static string? Validate(NetworkShareRequest request)
    {
        if (request is null) return "请填写网络位置信息";
        if ((request.Server ?? "").Trim().Length == 0)
            return request.Kind switch
            {
                NetworkShareKind.Sftp => "请填写 SFTP 主机名",
                NetworkShareKind.WebDav => "请填写 WebDAV 地址",
                _ => "请填写服务器名或地址（如 NAS-01）",
            };
        string drive = (request.DriveLetter ?? "").Trim();
        if (drive.Length > 0 && !IsValidDriveLetter(drive))
            return "驱动器号只能是单个字母（如 Z）";
        return null;
    }

    /// <summary>
    /// 生成挂载命令：Windows 共享文件夹用 net use；SFTP/WebDAV 用 rclone mount
    /// （需用户本机安装 rclone，诚实提示而不伪装成内置能力）。
    /// </summary>
    public static string BuildMapCommand(NetworkShareRequest request)
    {
        string drive = NormalizeDriveLetter(request.DriveLetter);
        string user = (request.UserName ?? "").Trim();
        string pass = request.Password ?? "";
        switch (request.Kind)
        {
            case NetworkShareKind.SharedFolder:
            {
                string unc = BuildUnc(request.Server, request.Share);
                string cmd = "net use " + (drive.Length > 0 ? drive : "*") + " \"" + unc + "\"";
                if (user.Length > 0) cmd += " /user:" + user + (pass.Length > 0 ? " \"" + pass + "\"" : "");
                if (request.RememberCredentials) cmd += " /persistent:yes";
                return cmd;
            }
            case NetworkShareKind.Sftp:
            {
                string uri = BuildSftpUri(request.Server, request.Share, request.Path);
                return "rclone mount " + uri + " " + (drive.Length > 0 ? drive : "X:") + " --allow-other";
            }
            default:
            {
                string uri = BuildWebDavUri(request.Server, request.Path, true);
                return "rclone mount webdav:" + uri + " " + (drive.Length > 0 ? drive : "X:") + " --allow-other";
            }
        }
    }

    /// <summary>
    /// 连接编排：UNC 有驱动器号时尝试 net use 映射（失败不影响位置保存）；
    /// SFTP/WebDAV 只保存地址并返回 rclone 提示。所有协议都返回可持久化的 Location。
    /// </summary>
    public static NetworkShareResult Connect(NetworkShareRequest request, ICommandRunner? runner = null)
    {
        string? error = Validate(request);
        if (error is not null) return new NetworkShareResult(false, "", error, null);

        if (request.Kind == NetworkShareKind.SharedFolder)
        {
            string unc = BuildUnc(request.Server, request.Share);
            string drive = NormalizeDriveLetter(request.DriveLetter);
            string? mapError = null;
            if (drive.Length > 0 && OperatingSystem.IsWindows())
            {
                string arguments = "use " + drive + " \"" + unc + "\"";
                string user = (request.UserName ?? "").Trim();
                if (user.Length > 0)
                    arguments += " /user:" + user + " \"" + (request.Password ?? "") + "\"";
                arguments += request.RememberCredentials ? " /persistent:yes" : " /persistent:no";
                var (code, output) = (runner ?? new ProcessCommandRunner()).Run("net.exe", arguments, 15000);
                if (code != 0) mapError = output.Trim();
            }
            bool ok = mapError is null;
            string message = mapError is null
                ? (drive.Length > 0 ? "已连接并映射到 " + drive : "网络位置已添加：" + unc)
                : "位置已保存，但映射失败：" + mapError + "（可稍后手动连接）";
            return new NetworkShareResult(ok, unc, message, BuildMapCommand(request));
        }

        string location = request.Kind == NetworkShareKind.Sftp
            ? BuildSftpUri(request.Server, request.Share, request.Path)
            : BuildWebDavUri(request.Server, request.Path, true);
        return new NetworkShareResult(true, location,
            "位置已保存。SFTP/WebDAV 需要本机安装 rclone 后挂载；已为你生成挂载命令。",
            BuildMapCommand(request));
    }
}
