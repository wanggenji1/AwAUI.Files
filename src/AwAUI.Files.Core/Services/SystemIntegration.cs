using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 系统集成（开机启动 / Shell 打开文件夹 / Win+E 接管 / 开始菜单项），全部经可注入的
/// <see cref="IRegistryWriter"/> 与 <see cref="IStartMenuWriter"/> 抽象，纯逻辑与平台写入分离：
/// 单测用 Fake 验证"写什么键、什么值"，真机 Windows 用 RegistryWriter 落实，非 Windows 一律
/// graceful 降级（返回 unsupported），不引入对 Microsoft.Win32.Registry 的硬依赖。
/// </summary>
public static class SystemIntegration
{
    public sealed record OperationResult(bool Success, string Message);

    public interface IRegistryWriter
    {
        bool IsSupported { get; }
        void SetString(string keyPath, string name, string value);
        void DeleteValue(string keyPath, string name);
        string? GetString(string keyPath, string name);
    }

    public interface IStartMenuWriter
    {
        bool IsSupported { get; }
        bool WriteShortcut(string shortcutPath, string exePath, string arguments, string description);
        bool DeleteShortcut(string shortcutPath);
        string ShortcutPath { get; }
    }

    public static string ExePath => Environment.ProcessPath ?? "AwAUI.Files.Desktop.exe";

    const string RunKey = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppName = "AwAUI.Files";
    const string ShellOpenKey = @"HKCU\Software\Classes\Directory\shell\AwAUI.Files";
    const string ShellOpenCommandKey = ShellOpenKey + @"\command";
    const string WinEKey = @"HKCU\Software\Classes\Folder\shell\open\command";
    const string WinEBackupValue = "AwAUI_Files_Original";

    public static OperationResult SetStartWithWindows(bool enable, IRegistryWriter writer)
    {
        if (!writer.IsSupported) return new OperationResult(false, "当前平台不支持开机启动");
        try
        {
            if (enable)
            {
                string quoted = "\"" + ExePath + "\"";
                writer.SetString(RunKey, AppName, quoted);
                return new OperationResult(true, "已设置开机启动");
            }
            writer.DeleteValue(RunKey, AppName);
            return new OperationResult(true, "已取消开机启动");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new OperationResult(false, "开机启动设置失败：" + e.Message);
        }
    }

    public static bool IsStartWithWindows(IRegistryWriter writer)
    {
        if (!writer.IsSupported) return false;
        try
        {
            string? value = writer.GetString(RunKey, AppName);
            return !string.IsNullOrWhiteSpace(value) && value.Contains(Path.GetFileName(ExePath), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Shell 集成：注册 Directory\shell 右键「用 AwAUI.Files 打开」。</summary>
    public static OperationResult SetShellIntegration(bool enable, IRegistryWriter writer)
    {
        if (!writer.IsSupported) return new OperationResult(false, "当前平台不支持 Shell 集成");
        try
        {
            if (enable)
            {
                writer.SetString(ShellOpenKey, "", "用 AwAUI.Files 打开");
                writer.SetString(ShellOpenKey, "Icon", "\"" + ExePath + "\",0");
                writer.SetString(ShellOpenCommandKey, "", "\"" + ExePath + "\" \"%V\"");
            }
            else
            {
                writer.DeleteValue(ShellOpenCommandKey, "");
                writer.DeleteValue(ShellOpenKey, "");
                writer.DeleteValue(ShellOpenKey, "Icon");
            }
            return new OperationResult(true, enable ? "已启用 Shell 集成" : "已取消 Shell 集成");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new OperationResult(false, "Shell 集成设置失败：" + e.Message);
        }
    }

    /// <summary>
    /// Win+E 接管：备份原 command 默认值到独立值，改写为本程序；关闭时若备份存在则还原。
    /// 改系统_folder\open\command 影响范围大，显式提示危险并要求用户确认（UI 层负责确认）。
    /// </summary>
    public static OperationResult SetReplaceWinE(bool enable, IRegistryWriter writer)
    {
        if (!writer.IsSupported) return new OperationResult(false, "当前平台不支持 Win+E 接管");
        try
        {
            if (enable)
            {
                string? original = writer.GetString(WinEKey, "");
                if (!string.IsNullOrWhiteSpace(original) && !original.Contains(AppName, StringComparison.OrdinalIgnoreCase))
                    writer.SetString(WinEKey, WinEBackupValue, original!);
                writer.SetString(WinEKey, "", "\"" + ExePath + "\" \"explorer shell:MyComputerFolder\"");
            }
            else
            {
                string? backup = writer.GetString(WinEKey, WinEBackupValue);
                if (!string.IsNullOrWhiteSpace(backup)) writer.SetString(WinEKey, "", backup!);
                writer.DeleteValue(WinEKey, WinEBackupValue);
            }
            return new OperationResult(true, enable ? "已接管 Win+E（关闭时自动还原原关联）" : "已还原 Win+E 原关联");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new OperationResult(false, "Win+E 接管失败：" + e.Message);
        }
    }

    public static OperationResult SetStartMenuEntry(bool enable, IStartMenuWriter writer)
    {
        if (!writer.IsSupported) return new OperationResult(false, "当前平台不支持开始菜单项");
        try
        {
            if (enable)
            {
                bool ok = writer.WriteShortcut(writer.ShortcutPath, ExePath, "", "AwAUI.Files 文件管理器");
                return ok ? new OperationResult(true, "已添加开始菜单项") : new OperationResult(false, "创建开始菜单快捷方式失败");
            }
            bool deleted = writer.DeleteShortcut(writer.ShortcutPath);
            return new OperationResult(true, deleted ? "已移除开始菜单项" : "开始菜单项本就不存在");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new OperationResult(false, "开始菜单项设置失败：" + e.Message);
        }
    }

    /// <summary>把当前设置一次性应用到系统集成（启动时调用；只写与设置不一致的项）。</summary>
    public static string ApplyAll(AppSettings settings, IRegistryWriter registry, IStartMenuWriter startMenu)
    {
        var messages = new List<string>();
        messages.Add(SetStartWithWindows(settings.StartWithWindows, registry).Message);
        messages.Add(SetShellIntegration(settings.IntegrateWithShell, registry).Message);
        messages.Add(SetStartMenuEntry(settings.StartMenuEntry, startMenu).Message);
        // Win+E 不在启动自动应用：改系统关联风险高，必须由用户在确认框显式开启后才执行。
        return string.Join("；", messages);
    }

    /// <summary>
    /// 真实 Windows 注册表写入器（用 Microsoft.Win32.Registry，.NET 8+ 需 Windows 平台）。
    /// 单独类 + IsSupported 守卫，确保 headless/测试与非 Windows 不触碰平台 API。
    /// </summary>
    public sealed class RegistryWriter : IRegistryWriter
    {
        public bool IsSupported => OperatingSystem.IsWindows();

        static Microsoft.Win32.RegistryKey? Open(string keyPath, bool writable)
        {
            if (!OperatingSystem.IsWindows()) return null;
            string rootName = keyPath.Split('\\')[0];
            string sub = keyPath.Substring(rootName.Length).TrimStart('\\');
            Microsoft.Win32.RegistryKey? root = rootName switch
            {
                "HKCU" => Microsoft.Win32.Registry.CurrentUser,
                "HKLM" => Microsoft.Win32.Registry.LocalMachine,
                _ => null,
            };
            return root?.OpenSubKey(sub, writable);
        }

        public void SetString(string keyPath, string name, string value)
        {
            if (!OperatingSystem.IsWindows()) return;
            using Microsoft.Win32.RegistryKey? root = Open(keyPath, writable: true) ?? Create(keyPath);
            root?.SetValue(name, value);
        }

        static Microsoft.Win32.RegistryKey? Create(string keyPath)
        {
            if (!OperatingSystem.IsWindows()) return null;
            string rootName = keyPath.Split('\\')[0];
            string sub = keyPath.Substring(rootName.Length).TrimStart('\\');
            Microsoft.Win32.RegistryKey? root = rootName == "HKCU" ? Microsoft.Win32.Registry.CurrentUser : null;
            return root?.CreateSubKey(sub);
        }

        public void DeleteValue(string keyPath, string name)
        {
            if (!OperatingSystem.IsWindows()) return;
            using Microsoft.Win32.RegistryKey? key = Open(keyPath, writable: true);
            key?.DeleteValue(name, throwOnMissingValue: false);
        }

        public string? GetString(string keyPath, string name)
        {
            if (!OperatingSystem.IsWindows()) return null;
            using Microsoft.Win32.RegistryKey? key = Open(keyPath, writable: false);
            return key?.GetValue(name) as string;
        }
    }

    /// <summary>开始菜单写入器：用 WScript.Shell COM 建 .lnk（与 FileManagementExtras 同款范式）。</summary>
    public sealed class StartMenuWriter : IStartMenuWriter
    {
        public bool IsSupported => OperatingSystem.IsWindows();

        public string ShortcutPath
        {
            get
            {
                string start = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
                if (string.IsNullOrWhiteSpace(start)) start = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(start, "Programs", AppName + ".lnk");
            }
        }

        public bool WriteShortcut(string shortcutPath, string exePath, string arguments, string description)
        {
            if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(shortcutPath)) return false;
            try
            {
                string? dir = Path.GetDirectoryName(shortcutPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir!);
                Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType is null) return false;
                object shell = Activator.CreateInstance(shellType)!;
                try
                {
                    object? shortcut = shellType.InvokeMember("CreateShortcut",
                        System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                    if (shortcut is null) return false;
                    Type type = shortcut.GetType();
                    type.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
                    type.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { arguments });
                    type.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { description });
                    type.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
                    return File.Exists(shortcutPath);
                }
                finally { if (shell is IDisposable d) d.Dispose(); }
            }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or System.Reflection.TargetInvocationException)
            {
                return false;
            }
        }

        public bool DeleteShortcut(string shortcutPath)
        {
            try
            {
                if (!File.Exists(shortcutPath)) return false;
                File.Delete(shortcutPath);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return false;
            }
        }
    }
}
