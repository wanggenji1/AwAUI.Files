using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AwAUI.Files.Core.Services;

/// <summary>同名冲突策略：追加 (2) 后缀 / 覆盖 / 跳过（一次选定，全部应用）。</summary>
public enum NameCollision
{
    GenerateUnique,
    Replace,
    Skip
}

/// <summary>
/// 纯 BCL 文件操作：复制、移动、重命名、批量删除。UI 无关，可在后台线程调用。
/// 每个操作返回成功数、失败清单与跳过清单，单项失败不中断其余项。
/// 防御规则见 <see cref="PathSafety"/>（覆盖多类真实文件事故）。
/// </summary>
public static class FileOperations
{
    const int MaxUniqueAttempts = 1024;

    public sealed record Result(int Succeeded, IReadOnlyList<string> Failures,
        IReadOnlyList<string>? Skipped = null, IReadOnlyList<string>? Targets = null,
        IReadOnlyList<string>? Sources = null)
    {
        public bool AllSucceeded => Failures.Count == 0;
        public int SkippedCount => Skipped?.Count ?? 0;
        /// <summary>实际落点列表（含 " (2)" 后缀），与 SourceList 一一对应；撤销/重做据此精确寻址。</summary>
        public IReadOnlyList<string> TargetList => Targets ?? Array.Empty<string>();
        /// <summary>实际参与操作的源列表（no-op/skip 不含），与 TargetList 一一对应。</summary>
        public IReadOnlyList<string> SourceList => Sources ?? Array.Empty<string>();
    }

    /// <summary>把若干源项复制到目标目录下，同名时追加 " (2)"、" (3)" 后缀。</summary>
    public static Result Copy(IEnumerable<string> sources, string destinationDirectory) =>
        Copy(sources, destinationDirectory, NameCollision.GenerateUnique);

    public static Result Copy(IEnumerable<string> sources, string destinationDirectory, NameCollision collision) =>
        Copy(sources, destinationDirectory, collision, verify: false);

    /// <summary>复制并可选校验：verify=true 时逐项比对源与目标内容，哈希不符记为失败（设置项「复制后校验」）。</summary>
    public static Result Copy(IEnumerable<string> sources, string destinationDirectory, NameCollision collision, bool verify) =>
        Apply(sources, destinationDirectory, CopyOne, collision, moving: false, verify: verify);

    /// <summary>把若干源项移动到目标目录下，同名冲突时追加后缀。</summary>
    public static Result Move(IEnumerable<string> sources, string destinationDirectory) =>
        Move(sources, destinationDirectory, NameCollision.GenerateUnique);

    public static Result Move(IEnumerable<string> sources, string destinationDirectory, NameCollision collision) =>
        Apply(sources, destinationDirectory, MoveOne, collision, moving: true);

    /// <summary>在目录下新建文件夹，返回实际创建的完整路径；名称非法或冲突返回 null。</summary>
    public static string? CreateFolder(string parentDirectory, string name)
    {
        if (!PathSafety.IsValidFileName(name)) return null;
        try
        {
            string target = UniquePath(Path.Combine(parentDirectory, name.Trim()));
            Directory.CreateDirectory(target);
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>在目录下新建空文件，返回实际创建的完整路径；名称非法或冲突返回 null。</summary>
    public static string? CreateFile(string parentDirectory, string name)
    {
        if (!PathSafety.IsValidFileName(name)) return null;
        try
        {
            string target = UniquePath(Path.Combine(parentDirectory, name.Trim()));
            using (File.Create(target)) { }
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>批量删除；目录递归删除。盘符根 / UNC 共享根一律拒绝。</summary>
    public static Result Delete(IEnumerable<string> paths)
    {
        int ok = 0;
        var failures = new List<string>();
        foreach (string path in paths)
        {
            try
            {
                if (PathSafety.IsFileSystemRoot(path)) { failures.Add(path); continue; }
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else if (File.Exists(path)) File.Delete(path);
                else { failures.Add(path); continue; }
                ok++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failures.Add(path);
            }
        }
        return new Result(ok, failures);
    }

    /// <summary>
    /// 重命名同一目录下的文件或目录。仅大小写变化走临时名中转，
    /// 避免大小写不敏感文件系统把它当成"同名"而失败。
    /// </summary>
    public static bool Rename(string path, string newName)
    {
        if (!PathSafety.IsValidFileName(newName)) return false;
        try
        {
            string? parent = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(parent)) return false;
            if (PathSafety.IsFileSystemRoot(path)) return false;
            string target = Path.Combine(parent, newName.Trim());
            bool sourceExists = File.Exists(path) || Directory.Exists(path);
            if (!sourceExists) return false;

            if (string.Equals(PathSafety.NormalizeKey(path), PathSafety.NormalizeKey(target), StringComparison.Ordinal))
            {
                if (string.Equals(path, target, StringComparison.Ordinal)) return true;
                return RenameCaseOnly(path, target, parent);
            }

            if (Exists(target)) return false;
            if (Directory.Exists(path)) Directory.Move(path, target);
            else File.Move(path, target);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// 隐藏扩展名场景：新名若没有扩展名，补回原扩展名。
    /// 用户看不到扩展名时输入纯名字，不能把 .txt 弄丢。新名已带扩展名则原样返回。
    /// </summary>
    public static string PreserveExtension(string newName, string originalExtension)
    {
        string name = newName.Trim();
        if (string.IsNullOrEmpty(originalExtension) || !originalExtension.StartsWith('.')) return name;
        if (Path.GetExtension(name).Length > 0) return name;
        return name + originalExtension;
    }

    static bool RenameCaseOnly(string path, string target, string parent)
    {
        string temp = Path.Combine(parent, "." + Guid.NewGuid().ToString("N") + ".awrename");
        bool wasDir = Directory.Exists(path);
        try
        {
            if (wasDir) Directory.Move(path, temp);
            else File.Move(path, temp);
            try
            {
                if (wasDir) Directory.Move(temp, target);
                else File.Move(temp, target);
                return true;
            }
            catch
            {
                if (Directory.Exists(temp)) Directory.Move(temp, path);
                else File.Move(temp, path);
                return false;
            }
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    static Result Apply(IEnumerable<string> sources, string destinationDirectory,
        Action<string, string> action, NameCollision collision, bool moving, bool verify = false)
    {
        int ok = 0;
        var failures = new List<string>();
        var skipped = new List<string>();
        var appliedSources = new List<string>();
        var targets = new List<string>();
        // 禁止粘贴进回收站。
        if (RecycleBin.IsUnderRecycleBin(destinationDirectory))
            return new Result(0, new List<string>(sources));
        try
        {
            Directory.CreateDirectory(destinationDirectory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Result(0, new List<string>(sources));
        }

        foreach (string source in sources)
        {
            if (!File.Exists(source) && !Directory.Exists(source))
            {
                failures.Add(source);
                continue;
            }
            try
            {
                string fullSource = Path.GetFullPath(source);
                string fullDest = Path.GetFullPath(destinationDirectory);

                // 目录移动/复制到自身或子目录会递归套娃，一律拒绝。
                if (Directory.Exists(fullSource) && PathSafety.IsWithin(fullDest, fullSource))
                {
                    failures.Add(source);
                    continue;
                }

                string name = Path.GetFileName(fullSource.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                string desired = Path.Combine(fullDest, name);
                // 源已在目标目录内（原地操作）→ 视作成功 no-op，不生成 " (2)" 副本。
                if (string.Equals(PathSafety.NormalizeKey(desired), PathSafety.NormalizeKey(fullSource), StringComparison.Ordinal))
                {
                    ok++;
                    continue;
                }

                ReplacementPlan? plan = ResolveTarget(desired, collision);
                if (plan is null) { skipped.Add(source); continue; }
                try
                {
                    action(source, plan.Value.Target);
                    if (verify && !FileIntegrity.CopyMatches(source, plan.Value.Target))
                        throw new IOException("复制校验失败：源与目标内容不一致 " + name);
                    CommitReplacement(plan.Value);
                    appliedSources.Add(source);
                    targets.Add(plan.Value.Target);
                    ok++;
                }
                catch
                {
                    RollbackReplacement(plan.Value);
                    throw;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                failures.Add(source);
            }
        }
        return new Result(ok, failures, skipped, targets, appliedSources);
    }

    /// <summary>一次落点的计划：Target 为最终路径，Backup 为 Replace 时旧目标的临时备份（其它策略为 null）。</summary>
    readonly record struct ReplacementPlan(string Target, string? Backup);

    /// <summary>
    /// 返回实际落点计划；null 表示按 Skip 策略跳过。
    /// 中断写入可能留下损坏副本：Replace 绝不先删旧目标——
    /// 先把它改名成同目录临时备份，待新内容写入成功后再删备份；失败则回滚恢复旧目标。
    /// </summary>
    static ReplacementPlan? ResolveTarget(string desired, NameCollision collision)
    {
        if (!Exists(desired)) return new ReplacementPlan(desired, null);
        switch (collision)
        {
            case NameCollision.Skip: return null;
            case NameCollision.Replace:
                string? parent = Path.GetDirectoryName(desired);
                if (string.IsNullOrEmpty(parent)) throw new IOException("无法确定目标父目录：" + desired);
                string backup = Path.Combine(parent, "." + Guid.NewGuid().ToString("N") + ".awbak");
                if (Directory.Exists(desired)) Directory.Move(desired, backup);
                else File.Move(desired, backup);
                return new ReplacementPlan(desired, backup);
            default: return new ReplacementPlan(UniquePath(desired), null);
        }
    }

    /// <summary>新内容写入成功后删除 Replace 备份；删除失败不影响主操作成功（旧目标已被替换）。</summary>
    static void CommitReplacement(ReplacementPlan plan)
    {
        if (plan.Backup is null) return;
        try
        {
            if (Directory.Exists(plan.Backup)) Directory.Delete(plan.Backup, recursive: true);
            else if (File.Exists(plan.Backup)) File.Delete(plan.Backup);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>写入失败时清理半成品并把旧目标备份移回原位，保证 Replace 不丢数据。</summary>
    static void RollbackReplacement(ReplacementPlan plan)
    {
        if (plan.Backup is null) return;
        try
        {
            if (Directory.Exists(plan.Target)) Directory.Delete(plan.Target, recursive: true);
            else if (File.Exists(plan.Target)) File.Delete(plan.Target);
            if (Directory.Exists(plan.Backup)) Directory.Move(plan.Backup, plan.Target);
            else File.Move(plan.Backup, plan.Target);
        }
        catch { /* 回滚本身失败不能再抛，交由失败清单告知用户 */ }
    }

    /// <summary>大小写不敏感的存在判断（跨平台一致；Windows 上 File.Exists 已不区分大小写）。</summary>
    static bool Exists(string path)
    {
        if (File.Exists(path) || Directory.Exists(path)) return true;
        string? parent = Path.GetDirectoryName(path);
        string name = Path.GetFileName(path);
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) return false;
        foreach (string entry in Directory.EnumerateFileSystemEntries(parent))
            if (string.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static string UniquePath(string desired)
    {
        if (!Exists(desired)) return desired;
        string? parent = Path.GetDirectoryName(desired);
        string stem = Path.GetFileNameWithoutExtension(desired);
        string ext = Path.GetExtension(desired);
        parent ??= string.Empty;
        // ZIP/资源管理器拖入的短名会绕过 GenerateUniqueName，
        // 这里显式封顶 1024 次，避免死循环。
        for (int i = 2; i <= MaxUniqueAttempts; i++)
        {
            string candidate = Path.Combine(parent, stem + " (" + i + ")" + ext);
            if (!Exists(candidate)) return candidate;
        }
        throw new IOException("无法生成唯一名称：已尝试 " + MaxUniqueAttempts + " 次");
    }

    static void CopyOne(string source, string target)
    {
        // 源本身就是 junction/符号链接时拒绝复制，避免把链接目标整棵树带进来。
        if (PathSafety.IsReparsePoint(source)) throw new IOException("跳过符号链接/junction：" + source);
        if (Directory.Exists(source)) CopyDirectory(source, target, new HashSet<string>(StringComparer.Ordinal));
        else File.Copy(source, target);
    }

    /// <summary>进度回调抛异常不得中断整批操作（自定义 IProgress 可能抛，UI 的 Progress&lt;T&gt; 概率低但存在）。</summary>
    static void ReportSafe(IProgress<Progress>? progress, Progress value)
    {
        if (progress is null) return;
        try { progress.Report(value); }
        catch { }
    }

    static void MoveOne(string source, string target)
    {
        if (Directory.Exists(source)) Directory.Move(source, target);
        else File.Move(source, target);
    }

    /// <summary>递归复制；跳过 reparse point 且用规范化 key 去重，避免 junction 成环。</summary>
    static void CopyDirectory(string source, string target, HashSet<string> visited)
    {
        string key = PathSafety.NormalizeKey(source);
        if (!visited.Add(key)) return;
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
        {
            if (PathSafety.IsReparsePoint(file)) continue;
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }
        foreach (string dir in Directory.GetDirectories(source))
        {
            if (PathSafety.IsReparsePoint(dir)) continue;
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)), visited);
        }
    }

    /// <summary>复制进度快照：已完成项数 / 总数 / 当前项名称。</summary>
    public sealed record Progress(int Done, int Total, string Current);

    /// <summary>
    /// 后台批量复制，逐项上报进度并支持取消。单项失败不中断其余项。
    /// 与同步 <see cref="Copy"/> 语义一致（同名追加后缀）。
    /// </summary>
    public static Task<Result> CopyAsync(IEnumerable<string> sources, string destinationDirectory,
        IProgress<Progress>? progress = null, CancellationToken cancellationToken = default) =>
        CopyAsync(sources, destinationDirectory, NameCollision.GenerateUnique, progress, cancellationToken);

    public static Task<Result> CopyAsync(IEnumerable<string> sources, string destinationDirectory,
        NameCollision collision, IProgress<Progress>? progress = null, CancellationToken cancellationToken = default) =>
        CopyAsync(sources, destinationDirectory, collision, verify: false, progress, cancellationToken);

    /// <summary>后台复制并可选逐项校验内容（设置项「复制后校验」）。</summary>
    public static Task<Result> CopyAsync(IEnumerable<string> sources, string destinationDirectory,
        NameCollision collision, bool verify, IProgress<Progress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => ApplyProgress(sources, destinationDirectory, CopyOne, collision, progress, cancellationToken, verify), cancellationToken);

    /// <summary>后台批量移动，逐项上报进度并支持取消。</summary>
    public static Task<Result> MoveAsync(IEnumerable<string> sources, string destinationDirectory,
        IProgress<Progress>? progress = null, CancellationToken cancellationToken = default) =>
        MoveAsync(sources, destinationDirectory, NameCollision.GenerateUnique, progress, cancellationToken);

    public static Task<Result> MoveAsync(IEnumerable<string> sources, string destinationDirectory,
        NameCollision collision, IProgress<Progress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => ApplyProgress(sources, destinationDirectory, MoveOne, collision, progress, cancellationToken), cancellationToken);

    /// <summary>后台批量删除，逐项上报进度并支持取消。盘符根 / UNC 共享根一律拒绝。</summary>
    public static Task<Result> DeleteAsync(IEnumerable<string> paths,
        IProgress<Progress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var list = new List<string>(paths);
            int ok = 0;
            var failures = new List<string>();
            for (int i = 0; i < list.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string path = list[i];
                ReportSafe(progress, new Progress(i, list.Count, Path.GetFileName(path)));
                try
                {
                    if (PathSafety.IsFileSystemRoot(path)) { failures.Add(path); continue; }
                    if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                    else if (File.Exists(path)) File.Delete(path);
                    else { failures.Add(path); continue; }
                    ok++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    failures.Add(path);
                }
            }
            ReportSafe(progress, new Progress(list.Count, list.Count, ""));
            return new Result(ok, failures);
        }, cancellationToken);

    static Result ApplyProgress(IEnumerable<string> sources, string destinationDirectory,
        Action<string, string> action, NameCollision collision, IProgress<Progress>? progress, CancellationToken cancellationToken, bool verify = false)
    {
        var list = new List<string>(sources);
        int ok = 0;
        var failures = new List<string>();
        var skipped = new List<string>();
        var appliedSources = new List<string>();
        var targets = new List<string>();
        if (RecycleBin.IsUnderRecycleBin(destinationDirectory))
            return new Result(0, list);
        try
        {
            Directory.CreateDirectory(destinationDirectory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Result(0, list);
        }

        for (int i = 0; i < list.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string source = list[i];
            ReportSafe(progress, new Progress(i, list.Count, Path.GetFileName(source.TrimEnd('\\', '/'))));
            if (!File.Exists(source) && !Directory.Exists(source))
            {
                failures.Add(source);
                continue;
            }
            try
            {
                string fullSource = Path.GetFullPath(source);
                string fullDest = Path.GetFullPath(destinationDirectory);
                if (Directory.Exists(fullSource) && PathSafety.IsWithin(fullDest, fullSource))
                {
                    failures.Add(source);
                    continue;
                }
                string name = Path.GetFileName(fullSource.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                string desired = Path.Combine(fullDest, name);
                if (string.Equals(PathSafety.NormalizeKey(desired), PathSafety.NormalizeKey(fullSource), StringComparison.Ordinal))
                {
                    ok++;
                    continue;
                }
                ReplacementPlan? plan = ResolveTarget(desired, collision);
                if (plan is null) { skipped.Add(source); continue; }
                try
                {
                    action(source, plan.Value.Target);
                    if (verify && !FileIntegrity.CopyMatches(source, plan.Value.Target))
                        throw new IOException("复制校验失败：源与目标内容不一致 " + name);
                    CommitReplacement(plan.Value);
                    appliedSources.Add(source);
                    targets.Add(plan.Value.Target);
                    ok++;
                }
                catch
                {
                    RollbackReplacement(plan.Value);
                    throw;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                failures.Add(source);
            }
        }
        ReportSafe(progress, new Progress(list.Count, list.Count, ""));
        return new Result(ok, failures, skipped, targets, appliedSources);
    }
}
