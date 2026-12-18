using System;
using System.IO;
using AwAUI.Files.Core.Services;

namespace AwAUI.Files.Core.Models;

/// <summary>
/// 一次分配、不可变的文件/目录展示模型。UI 层只读，不持有 FileSystemInfo。
/// </summary>
public sealed class FileEntry
{
    public string Name { get; }
    public string FullPath { get; }
    public bool IsDirectory { get; }
    public bool IsHidden { get; }
    /// <summary>是否带 System 属性（受保护系统文件，需 ShowHidden + ShowProtectedSystemFiles 双开关才显示）。</summary>
    public bool IsProtectedSystem { get; }
    public long Length { get; }
    public DateTimeOffset LastWriteTime { get; }
    /// <summary>创建时间（排序列/属性面板"创建日期"）。扫描失败时为 default。</summary>
    public DateTimeOffset CreationTime { get; }
    /// <summary>最近访问时间（属性面板"访问日期"）。</summary>
    public DateTimeOffset AccessTime { get; }
    public string Extension { get; }
    public string TypeText { get; }
    public string SizeText { get; }
    public string ModifiedText { get; }
    /// <summary>
    /// 回收站项的删除时间。普通文件系统项为 null；仅虚拟回收站填充。
    /// 独立于 LastWriteTime，避免用"最后修改时间"冒充"删除时间"误导排序/筛选。
    /// </summary>
    public DateTimeOffset? RecycleDate { get; }

    /// <summary>树形列表中的缩进层级（0 = 顶层）。列表展示专用，不影响扫描/排序。</summary>
    public int Depth { get; }

    /// <summary>是否在树形列表中显示展开箭头（目录且尚未判定为空）。</summary>
    public bool Expandable { get; }

    /// <summary>该目录在树形列表中是否已展开。</summary>
    public bool TreeExpanded { get; }

    public FileEntry(
        string name,
        string fullPath,
        bool isDirectory,
        bool isHidden,
        long length,
        DateTimeOffset lastWriteTime,
        string extension,
        string typeText,
        string sizeText,
        string modifiedText,
        int depth = 0,
        bool expandable = false,
        bool treeExpanded = false,
        bool isProtectedSystem = false,
        DateTimeOffset? recycleDate = null,
        DateTimeOffset creationTime = default,
        DateTimeOffset accessTime = default)
    {
        Name = name;
        FullPath = fullPath;
        IsDirectory = isDirectory;
        IsHidden = isHidden;
        Length = length;
        LastWriteTime = lastWriteTime;
        Extension = extension;
        TypeText = typeText;
        SizeText = sizeText;
        ModifiedText = modifiedText;
        Depth = depth;
        Expandable = expandable;
        TreeExpanded = treeExpanded;
        IsProtectedSystem = isProtectedSystem;
        RecycleDate = recycleDate;
        CreationTime = creationTime;
        AccessTime = accessTime;
    }

    /// <summary>为树形展示派生一行：保留全部业务字段，仅替换层级/展开标记。</summary>
    public FileEntry WithTreeState(int depth, bool expandable, bool treeExpanded) =>
        new(Name, FullPath, IsDirectory, IsHidden, Length, LastWriteTime, Extension,
            TypeText, SizeText, ModifiedText, depth, expandable, treeExpanded, IsProtectedSystem, RecycleDate,
            CreationTime, AccessTime);

    /// <summary>为展示格式（二进制单位 / 日期格式）派生一行：仅替换两个预格式化文本。</summary>
    public FileEntry WithDisplayText(string sizeText, string modifiedText) =>
        new(Name, FullPath, IsDirectory, IsHidden, Length, LastWriteTime, Extension,
            TypeText, sizeText, modifiedText, Depth, Expandable, TreeExpanded, IsProtectedSystem, RecycleDate,
            CreationTime, AccessTime);

    public static FileEntry From(FileSystemInfo info)
    {
        bool isDirectory = (info.Attributes & FileAttributes.Directory) != 0;
        long length = 0;
        if (!isDirectory)
        {
            try
            {
                length = ((FileInfo)info).Length;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        DateTimeOffset lastWrite = default;
        try
        {
            lastWrite = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        DateTimeOffset creation = default, access = default;
        try { creation = new DateTimeOffset(info.CreationTimeUtc, TimeSpan.Zero); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        try { access = new DateTimeOffset(info.LastAccessTimeUtc, TimeSpan.Zero); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        string extension = isDirectory ? string.Empty : info.Extension;
        bool isHidden = (info.Attributes & FileAttributes.Hidden) != 0;
        bool isProtectedSystem = (info.Attributes & FileAttributes.System) != 0;
        return new FileEntry(
            info.Name,
            info.FullName,
            isDirectory,
            isHidden,
            length,
            lastWrite,
            extension,
            isDirectory ? "文件夹" : (string.IsNullOrEmpty(extension) ? "文件" : extension.TrimStart('.').ToUpperInvariant() + " 文件"),
            isDirectory ? "—" : FileSizeFormatter.Format(length),
            lastWrite == default ? "—" : lastWrite.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
            isProtectedSystem: isProtectedSystem,
            creationTime: creation,
            accessTime: access);
    }
}
