using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 文件管理扩展能力（创建快捷方式 / 管理员运行 / 移动到新文件夹 / 设置备份还原）。
/// 全部为纯 BCL，注入 ILauncher/Shell 便于单测；桌面宿主以外 gracefully 返回 false。
/// </summary>
public static class FileManagementExtras
{
    public interface ILauncher
    {
        bool Launch(string exe, string arguments, string? workingDir, bool elevated);
    }

    sealed class ProcessLauncher : ILauncher
    {
        public bool Launch(string exe, string arguments, string? workingDir, bool elevated)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = arguments,
                    UseShellExecute = true,
                    WorkingDirectory = string.IsNullOrWhiteSpace(workingDir) ? Environment.CurrentDirectory : workingDir!,
                    Verb = elevated && OperatingSystem.IsWindows() ? "runas" : "",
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

    /// <summary>以管理员身份运行可执行文件（Windows Verb=runas，其它平台普通启动）。</summary>
    public static bool RunAsAdmin(string path, ILauncher? launcher = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        return (launcher ?? Default).Launch(path, "", Path.GetDirectoryName(path), elevated: true);
    }

    /// <summary>
    /// 创建 Windows .lnk 快捷方式：用 Shell.Application COM（IWshShortcut），失败返回 false。
    /// 非 Windows 平台返回 false（跨平台 UI 层诚实降级）。
    /// </summary>
    public static bool CreateShortcut(string targetPath, string shortcutPath, IShortcutWriter? writer = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath) && !Directory.Exists(targetPath)) return false;
        if (string.IsNullOrWhiteSpace(shortcutPath)) return false;
        if (!shortcutPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) shortcutPath += ".lnk";
        if (File.Exists(shortcutPath)) return false;
        return (writer ?? DefaultShortcutWriter.Instance).Write(targetPath, shortcutPath);
    }

    public interface IShortcutWriter
    {
        bool Write(string targetPath, string shortcutPath);
    }

    sealed class DefaultShortcutWriter : IShortcutWriter
    {
        public static readonly DefaultShortcutWriter Instance = new();

        public bool Write(string targetPath, string shortcutPath)
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType is null) return false;
                object shell = Activator.CreateInstance(shellType)!;
                try
                {
                    object? shortcut = shellType.InvokeMember("CreateShortcut",
                        System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                    if (shortcut is null) return false;
                    Type type = shortcut.GetType();
                    type.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                    type.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcut,
                        new object[] { Directory.Exists(targetPath) ? targetPath : Path.GetDirectoryName(targetPath) ?? "" });
                    type.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
                    return File.Exists(shortcutPath);
                }
                finally
                {
                    if (shell is IDisposable disposable) disposable.Dispose();
                }
            }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or System.Reflection.TargetInvocationException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// 把选中项移动到新建子文件夹：先在 destParent 下建唯一名子目录，再逐项 Move。
    /// 返回新建目录路径，失败返回 null（不吞异常、给出调用方可提示的失败）。
    /// </summary>
    public static string? MoveToNewFolder(IEnumerable<string> sources, string destParent, string folderName)
    {
        var list = new List<string>(sources);
        if (list.Count == 0 || string.IsNullOrWhiteSpace(destParent) || !Directory.Exists(destParent) || string.IsNullOrWhiteSpace(folderName)) return null;
        string name = PathSafety.IsValidFileName(folderName) ? folderName : "新建文件夹";
        string target = UniqueDirectory(Path.Combine(destParent, name));
        try
        {
            Directory.CreateDirectory(target);
            FileOperations.Result result = FileOperations.Move(list, target, NameCollision.GenerateUnique);
            if (result.Succeeded != list.Count)
            {
                // 部分失败：把已移动项移回原处，避免"新文件夹建了但东西没进去"的半吊子状态。
                foreach (string path in result.TargetList)
                {
                    string back = Path.Combine(destParent, Path.GetFileName(path));
                    if (File.Exists(path) || Directory.Exists(path)) FileOperations.Move(new[] { path }, back, NameCollision.GenerateUnique);
                }
                try { Directory.Delete(target, recursive: true); } catch { /* 保留现场 */ }
                return null;
            }
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    static string UniqueDirectory(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) return path;
        for (int i = 2; i < 1024; i++)
        {
            string candidate = path + " (" + i + ")";
            if (!Directory.Exists(candidate) && !File.Exists(candidate)) return candidate;
        }
        return path + "-" + Guid.NewGuid().ToString("N");
    }

    /// <summary>导出设置到指定文件（原子写，返回是否成功）。</summary>
    public static bool ExportSettings(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return false;
        return SettingsStore.Save(SettingsStore.Load(), targetPath);
    }

    /// <summary>从备份文件还原设置：先反序列化验证合法，再原子覆盖当前 settings.json。</summary>
    public static bool ImportSettings(string sourcePath, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) { error = "备份文件不存在"; return false; }
        try
        {
            string json = File.ReadAllText(sourcePath);
            var settings = System.Text.Json.JsonSerializer.Deserialize<Models.AppSettings>(json, new System.Text.Json.JsonSerializerOptions
            {
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
            });
            if (settings is null) { error = "备份文件内容无效"; return false; }
            SettingsStore.NormalizeCollections(settings);
            if (!SettingsStore.Save(settings)) { error = "写入设置失败"; return false; }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or NotSupportedException)
        {
            error = "备份文件损坏或不可读";
            return false;
        }
    }
}
