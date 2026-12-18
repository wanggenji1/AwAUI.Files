using System;
using System.IO;
using System.Text.Json;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    static readonly object SaveLock = new();

    public static string SettingsPath
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(root)) root = AppContext.BaseDirectory;
            return Path.Combine(root, "AwAUI.Files", "settings.json");
        }
    }

    public static AppSettings Load()
    {
        string path = SettingsPath;
        if (!File.Exists(path)) return CurrentDefaults();
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 文件被占用/权限不足：返回默认值，但绝不覆盖磁盘上的真实设置。
            return CurrentDefaults();
        }

        AppSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(json, Options);
        }
        catch (JsonException)
        {
            // JSON 损坏：隔离原文件避免下次启动反复失败，再落盘一份干净默认值。
            QuarantineCorruptFile(path);
            AppSettings fallback = CurrentDefaults();
            Save(fallback);
            return fallback;
        }
        if (settings is null) return CurrentDefaults();

        // 手工编辑/旧版本可能显式写入 "favoritePaths": null。STJ 会把 null 赋给属性，
        // 覆盖属性初始化器，导致 AddRange/Clone/字典写入 NRE —— 必须在进入业务前归一化。
        NormalizeCollections(settings);
        // 旧 JSON 无 settingsVersion 字段；STJ 会保留属性初始化器给的 0，从而命中迁移。
        if (Migrate(settings)) Save(settings);
        return settings;
    }

    /// <summary>把反序列化后可能为 null 的集合属性归一化为可写空集合（纯函数式就地修正）。</summary>
    public static void NormalizeCollections(AppSettings settings)
    {
        if (settings is null) return;
        settings.FavoritePaths ??= new();
        settings.SearchQueries ??= new();
        settings.PathHistory ??= new();
        settings.SearchFolders ??= new();
        settings.RecentCommands ??= new();
        settings.FolderViews ??= new();
        settings.KeyBindings ??= new();
        settings.FileTags ??= new();
        settings.FavoriteAliases ??= new();
    }

    static AppSettings CurrentDefaults()
    {
        AppSettings settings = new();
        settings.SettingsVersion = 3;
        return settings;
    }

    /// <summary>
    /// 一次性把旧版本遗留的非默认交互配置纠正回常规文件管理器默认值。
    /// v1 曾把 singleClickOpen/checkBoxes 写成 true，导致列表前出现复选框且单击即打开；
    /// 这两个开关仍是合法配置项，迁移只纠正历史值，之后完全尊重用户在设置页的显式选择。
    /// </summary>
    public static bool Migrate(AppSettings settings)
    {
        bool changed = false;
        if (settings.SettingsVersion < 2)
        {
            settings.SingleClickOpen = false;
            settings.CheckBoxes = false;
            settings.SettingsVersion = 2;
            changed = true;
        }
        // v3：一次性纠正历史遗留的高内存配置。真机实测预热索引会把名字池整份读进托管堆
        // （+30MB 私有内存、47MB→77MB 越过 60MB 指标），GPU 渲染加载厂商驱动（+180MB）。
        // 两者默认强制关；之后完全尊重用户在设置页的显式选择。
        if (settings.SettingsVersion < 3)
        {
            settings.IndexWarmup = false;
            settings.PreferGpu = false;
            settings.SettingsVersion = 3;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// 原子保存，成功返回 true；IO/权限失败返回 false（不抛，界面操作不被打断）。
    /// 返回值为 false 时宿主应提示"本次更改仅当前会话有效"——此前静默失败让用户以为已自动保存。
    /// </summary>
    public static bool Save(AppSettings settings) => Save(settings, SettingsPath);

    /// <summary>可注入路径的保存重载，供单测制造不可写目录/占用文件验证失败返回 false。</summary>
    public static bool Save(AppSettings settings, string path)
    {
        if (settings is null || string.IsNullOrWhiteSpace(path)) return false;
        lock (SaveLock)
        {
            try
            {
                NormalizeCollections(settings);
                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                // 原子写：先写同目录临时文件再 Move 覆盖。裸 WriteAllText 中途失败会留下
                // 截断的 settings.json，下次启动只能回退默认值 = 用户全部设置丢失。
                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
                File.Move(temp, path, overwrite: true);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // 设置写盘失败不应影响界面操作，但必须让调用方知道以提示用户。
                return false;
            }
        }
    }

    static void QuarantineCorruptFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            string target = path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            File.Move(path, target, overwrite: false);
        }
        catch { /* 隔离失败也要继续用默认值启动 */ }
    }
}
