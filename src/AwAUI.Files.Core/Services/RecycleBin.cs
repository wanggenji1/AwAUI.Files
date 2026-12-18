using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// Windows 回收站删除（SHFileOperationW，FO_DELETE + FOF_ALLOWUNDO）。
/// 非 Windows 平台直接返回 false，调用方回退到永久删除。
/// </summary>
public static class RecycleBin
{
    public static bool IsSupported => OperatingSystem.IsWindows();

    const int FO_DELETE = 3;
    const int FOF_ALLOWUNDO = 0x40;
    const int FOF_NOCONFIRMATION = 0x10;
    const int FOF_SILENT = 0x4;
    const int FOF_NOERRORUI = 0x400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public int wFunc;
        public string pFrom;
        public string pTo;
        public int fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int SHFileOperationW(ref SHFILEOPSTRUCT lpFileOp);

    /// <summary>路径是否位于回收站内部（回收站项不可再次回收 / 不可作为粘贴目标）。</summary>
    public static bool IsUnderRecycleBin(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        static bool ContainsTrashMarker(string s) =>
            s.IndexOf("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) >= 0
            || s.IndexOf("RECYCLER", StringComparison.OrdinalIgnoreCase) >= 0;
        // Shell 虚拟路径 ::{GUID} 不能过 Path.GetFullPath（会被规范化破坏），先直接判定。
        if (path.StartsWith("::{", StringComparison.Ordinal) || ContainsTrashMarker(path)) return true;
        try
        {
            return ContainsTrashMarker(Path.GetFullPath(path));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// 把路径移到回收站。全部成功返回 true；任一失败或部分失败返回 false。
    /// 已在回收站内的项目、文件系统根一律跳过。
    /// </summary>
    public static bool MoveToRecycleBin(IEnumerable<string> paths)
    {
        if (!IsSupported) return false;
        var valid = new List<string>();
        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (IsUnderRecycleBin(path) || PathSafety.IsFileSystemRoot(path)) continue;
            if (File.Exists(path) || Directory.Exists(path)) valid.Add(Path.GetFullPath(path));
        }
        if (valid.Count == 0) return true;

        // SHFileOperationW 的 pFrom 是双 NUL 结尾的多字符串。
        string from = string.Join("\0", valid) + "\0\0";
        var op = new SHFILEOPSTRUCT
        {
            hwnd = IntPtr.Zero,
            wFunc = FO_DELETE,
            pFrom = from,
            pTo = null!,
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
            fAnyOperationsAborted = false,
            hNameMappings = IntPtr.Zero,
            lpszProgressTitle = null!,
        };
        try
        {
            int result = SHFileOperationW(ref op);
            return result == 0 && !op.fAnyOperationsAborted;
        }
        catch (DllNotFoundException) { return false; }
        catch (EntryPointNotFoundException) { return false; }
    }

    /// <summary>
    /// 还原回收站中的项目（Shell.Application COM NameSpace(10).ParseName + InvokeVerb("undelete")）。
    /// paths 是回收站枚举返回的 Shell 路径（$Recycle.Bin 下的 SID 路径）。
    /// </summary>
    public static bool Restore(IEnumerable<string> paths)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            Type? shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return false;
            object shell = Activator.CreateInstance(shellType)!;
            object bin = shellType.InvokeMember("NameSpace",
                System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { 10 })!;
            bool any = false, all = true;
            foreach (string path in paths)
            {
                if (string.IsNullOrWhiteSpace(path)) continue;
                any = true;
                object? item = bin.GetType().InvokeMember("ParseName",
                    System.Reflection.BindingFlags.InvokeMethod, null, bin, new object[] { path });
                if (item is null) { all = false; continue; }
                try
                {
                    item.GetType().InvokeMember("InvokeVerb",
                        System.Reflection.BindingFlags.InvokeMethod, null, item, new object[] { "undelete" });
                }
                catch { all = false; }
            }
            return any && all;
        }
        catch { return false; }
    }

    const System.Reflection.BindingFlags Get = System.Reflection.BindingFlags.GetProperty;
    const System.Reflection.BindingFlags Invoke = System.Reflection.BindingFlags.InvokeMethod;

    /// <summary>
    /// 按原始路径反查回收站 Shell 项名（ParseName 参数）。撤销删除时用：SHFileOperation
    /// 的 hNameMappings 在跨进程/多步操作后不可靠，改为枚举回收站并按“原位置”列匹配。
    /// 不同语言/版本列索引不同——扫描列头找“original location / 原位置”列。
    /// 找不到返回空数组；非 Windows 返回空数组。
    /// </summary>
    public static string[] FindShellNamesByOriginal(IEnumerable<string> originalPaths)
    {
        if (!IsSupported) return Array.Empty<string>();
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in originalPaths)
            if (!string.IsNullOrWhiteSpace(path)) wanted.Add(PathSafety.NormalizeKey(path));
        if (wanted.Count == 0) return Array.Empty<string>();

        try
        {
            Type? shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return Array.Empty<string>();
            object shell = Activator.CreateInstance(shellType)!;
            object folder = shellType.InvokeMember("NameSpace", Invoke, null, shell, new object[] { 10 })!;
            object? items = folder.GetType().InvokeMember("Items", Get, null, folder, null);
            if (items is null) return Array.Empty<string>();
            int count = Convert.ToInt32(items.GetType().InvokeMember("Count", Get, null, items, null));
            int originalColumn = FindOriginalLocationColumn(folder);
            if (originalColumn < 0) return Array.Empty<string>();

            var found = new List<string>();
            for (int i = 0; i < count; i++)
            {
                object item = items.GetType().InvokeMember("Item", Invoke, null, items, new object[] { i })!;
                string? original = Convert.ToString(folder.GetType().InvokeMember(
                    "GetDetailsOf", Invoke, null, folder, new object[] { item, originalColumn }));
                if (string.IsNullOrWhiteSpace(original)) continue;
                if (!wanted.Contains(PathSafety.NormalizeKey(original))) continue;
                string? shellName = Convert.ToString(item.GetType().InvokeMember("Name", Get, null, item, null));
                if (!string.IsNullOrWhiteSpace(shellName)) found.Add(shellName);
            }
            return found.ToArray();
        }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>扫描 Shell 列头定位“原位置”列；不同语言/版本索引不同，禁止硬编码。</summary>
    static int FindOriginalLocationColumn(object folder)
    {
        try
        {
            for (int i = 0; i < 320; i++)
            {
                object? header = folder.GetType().InvokeMember(
                    "GetDetailsOf", Invoke, null, folder, new object?[] { null, i });
                string text = Convert.ToString(header) ?? "";
                if (text.IndexOf("original location", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    text.IndexOf("原位置", StringComparison.Ordinal) >= 0 ||
                    text.IndexOf("原始位置", StringComparison.Ordinal) >= 0)
                    return i;
            }
        }
        catch { }
        return -1;
    }

    const uint SHERB_NOCONFIRMATION = 0x1;
    const uint SHERB_NOPROGRESSUI = 0x2;
    const uint SHERB_NOSOUND = 0x4;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    /// <summary>清空回收站（SHEmptyRecycleBinW）。返回 true 表示成功。</summary>
    public static bool Clear()
    {
        if (!IsSupported) return false;
        try
        {
            return SHEmptyRecycleBinW(IntPtr.Zero, null,
                SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND) == 0;
        }
        catch (DllNotFoundException) { return false; }
        catch (EntryPointNotFoundException) { return false; }
    }
}
