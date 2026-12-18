using System;
using System.IO;

namespace AwAUI.Files.Core.Services;

/// <summary>文件属性编辑纯函数：读取/设置“只读 / 隐藏”两个可写标志。</summary>
public static class FileAttributesEditor
{
    public sealed record Flags(bool ReadOnly, bool Hidden);

    /// <summary>读取现有属性；路径不存在返回 null。</summary>
    public static Flags? Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path))) return null;
        try
        {
            FileAttributes attr = File.GetAttributes(path);
            return new Flags((attr & FileAttributes.ReadOnly) != 0, (attr & FileAttributes.Hidden) != 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// 按给定标志设置属性，保留其它位；成功返回 true。
    /// allowProtectedSystem=false 时拒绝修改带 System 属性的受保护文件
    /// （ShowProtectedSystemFiles 关闭时不允许绕过保护改属性）。
    /// </summary>
    public static bool Set(string path, bool readOnly, bool hidden, bool allowProtectedSystem = true)
    {
        if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path))) return false;
        try
        {
            FileAttributes attr = File.GetAttributes(path);
            if (!allowProtectedSystem && (attr & FileAttributes.System) != 0) return false;
            attr &= ~(FileAttributes.ReadOnly | FileAttributes.Hidden);
            if (readOnly) attr |= FileAttributes.ReadOnly;
            if (hidden) attr |= FileAttributes.Hidden;
            File.SetAttributes(path, attr);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }
}
