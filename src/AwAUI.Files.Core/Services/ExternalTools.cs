using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 外部程序启动（"打开方式" / "在终端中打开"）。AwAUI 的 Launcher 只能按 URI/文件启动，
/// 无法指定可执行程序，故这两项走 BCL Process.Start（仅桌面宿主可用，Web/移动可空降级）。
/// 注入 ILaunch 便于单测（FakeLauncher 记录调用而不真起进程）。
/// </summary>
public static class ExternalTools
{
    public interface ILauncher
    {
        /// <summary>启动程序；exe 为空表示按系统默认关联打开 path；workingDir 为工作目录。</summary>
        bool Launch(string? exe, string arguments, string? workingDir);
    }

    sealed class ProcessLauncher : ILauncher
    {
        public bool Launch(string? exe, string arguments, string? workingDir)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = string.IsNullOrWhiteSpace(exe) ? arguments : exe!,
                    Arguments = string.IsNullOrWhiteSpace(exe) ? "" : arguments,
                    UseShellExecute = true, // Windows 上 .lnk/关联打开需要 shell；终端窗口也需要新控制台
                    WorkingDirectory = string.IsNullOrWhiteSpace(workingDir) ? Environment.CurrentDirectory : workingDir!,
                };
                using Process? process = Process.Start(psi);
                return process is not null;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                return false;
            }
        }
    }

    public static readonly ILauncher Default = new ProcessLauncher();

    /// <summary>用指定程序打开文件（exe 路径来自文件选择器）。exe 不存在或文件不存在返回 false。</summary>
    public static bool OpenWith(string exe, string filePath, ILauncher? launcher = null)
    {
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return false;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return false;
        return (launcher ?? Default).Launch(exe, Quote(filePath), Path.GetDirectoryName(filePath));
    }

    /// <summary>
    /// 在目录中打开终端：Windows 用 PowerShell（目录含空格也能正确 set-location），
    /// macOS/Linux 用系统默认终端（open / xdg-open 打开目录由 shell 决定，不强制具体终端）。
    /// </summary>
    public static bool OpenTerminal(string directory, ILauncher? launcher = null)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return false;
        ILauncher l = launcher ?? Default;
        if (OperatingSystem.IsWindows())
        {
            string? powershell = FindOnPath(new[] { "pwsh.exe", "powershell.exe" });
            if (powershell is not null)
            {
                string arg = "-NoExit -Command \"Set-Location -LiteralPath '" + directory.Replace("'", "''") + "'\"";
                return l.Launch(powershell, arg, directory);
            }
            // 没有 PowerShell 时退回 cmd.exe：Set-Location 语法不适用，改用 cd /d。
            string? cmd = FindOnPath(new[] { "cmd.exe" });
            if (cmd is not null) return l.Launch(cmd, "/k \"cd /d " + Quote(directory) + "\"", directory);
            return false;
        }
        if (OperatingSystem.IsMacOS()) return l.Launch("open", Quote(directory), directory);
        if (OperatingSystem.IsLinux()) return l.Launch("xdg-open", Quote(directory), directory);
        return false;
    }

    /// <summary>
    /// 地址栏输入是否为「打开终端」命令（cmd / powershell / pwsh / terminal / 终端）。
    /// 纯函数便于单测；命中后调用方在当前目录打开终端。
    /// </summary>
    public static bool IsTerminalCommand(string? input)
    {
        string s = (input ?? "").Trim().TrimEnd(':', '/', '\\');
        return s.Equals("cmd", StringComparison.OrdinalIgnoreCase)
            || s.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase)
            || s.Equals("powershell", StringComparison.OrdinalIgnoreCase)
            || s.Equals("pwsh", StringComparison.OrdinalIgnoreCase)
            || s.Equals("terminal", StringComparison.OrdinalIgnoreCase)
            || s.Equals("终端", StringComparison.Ordinal);
    }

    /// <summary>候选程序路径（供"打开方式"对话框预填/快捷选择），只返回真实存在的 exe。</summary>
    public static string[] KnownPrograms()
    {
        var candidates = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            AddKnown(candidates, "notepad.exe", "记事本");
            AddKnown(candidates, "mspaint.exe", "画图");
            AddKnown(candidates, "explorer.exe", "资源管理器");
        }
        return candidates.ToArray();
    }

    static void AddKnown(List<string> list, string exe, string label)
    {
        string? path = FindOnPath(new[] { exe });
        if (path is not null) list.Add(path);
    }

    static string? FindOnPath(IEnumerable<string> names)
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv)) return null;
        foreach (string name in names)
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    string candidate = Path.Combine(dir, name);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { }
            }
        }
        return null;
    }

    static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";
}
