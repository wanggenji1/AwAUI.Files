using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.Files.Core.Models;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 高性能持久文件索引。内存占用低、查询快，做法有三点：
///
/// 1. 列式紧凑存储（常驻内存小）：去重名字池 string[] + 每节点仅存 nameId/parent/flags/size/mtime
///    （5 个值类型列，无 per-node 字符串对象）。路径按需重建，
///    不为每个节点保存完整路径字符串——这是主要内存优势。
/// 2. distinct-name first pass（查询快）：同名文件（几万个 index.js）只打分一次，节点扫描只查表。
///    这是查询性能的核心优化。
/// 3. 查询缓存 + 逐字收窄：相同 query 直接命中 LRU 缓存；前缀扩展只在上批命中集合里查。
///
/// 查询期零大分配：nameScore/nameStamp/top-K 堆全部复用实例 scratch（UI 保证同时只有一个搜索，
/// 旧搜索由 generation + CancellationToken 取消），只对最终 top-K（≤limit）构造 FileEntry 与路径。
///
/// 设计取舍：不用 USN journal 增量（用顶层签名判过期 + Invalidate）；不做拼音；
/// 不读 MFT，因此不需要管理员权限。
/// </summary>
public sealed class FileIndex
{
    const int FormatVersion = 2;
    const int MaxIndexedItems = 2_000_000;
    const uint BitDigit = 1u << 26;
    const uint BitDot = 1u << 28;
    const uint BitUnderscore = 1u << 29;
    const uint BitDash = 1u << 30;
    const uint BitSpace = 1u << 31;
    const uint BitNonAscii = 1u << 27;

    // ---- 常驻数据：去重名字池 + 列式节点 ----
    readonly string _root;
    readonly string[] _names;      // distinct 名字池（每个名字只存一次）
    readonly uint[] _masks;        // 每个 distinct 名字的 char mask
    readonly int[] _parents;       // 每节点父 id（-1 = 顶层）
    readonly int[] _nameIds;       // 每节点 → distinct name index
    readonly byte[] _flags;        // 1=目录 2=隐藏 4=系统
    readonly long[] _sizes;
    readonly long[] _mtimes;
    long _signature;

    FileIndex(string root, string[] names, uint[] masks, int[] parents, int[] nameIds,
        byte[] flags, long[] sizes, long[] mtimes)
    {
        _root = root; _names = names; _masks = masks; _parents = parents;
        _nameIds = nameIds; _flags = flags; _sizes = sizes; _mtimes = mtimes;
        _scratch = new Scratch(names.Length);
    }

    public string Root => _root;
    public int Count => _parents.Length;

    // 分阶段诊断计时（仅在 BenchmarkProbe=true 时填，供 benchmark 报告定位瓶颈；正常查询零开销）。
    public static bool BenchmarkProbe;
    public double ProbeMaskMs, ProbeScoreMs, ProbeScanMs, ProbeBuildMs;
    /// <summary>去重名字数（用于诊断“同名只算一次”的收益）。</summary>
    public int DistinctNames => _names.Length;
    /// <summary>只读访问去重名字池（供诊断工具随机挑搜索词，不修改索引）。</summary>
    public string NameAt(int nameId) => nameId >= 0 && nameId < _names.Length ? _names[nameId] : "";

    // 路径重建的可变缓冲：每个线程一份，避免 ToEntry 并行时共享 StringBuilder 冲突。
    sealed class PathScratch
    {
        public string[] Parts = new string[64];
        public readonly System.Text.StringBuilder Builder = new(256);
    }

    // ---- 复用 scratch：查询期不分配大数组 ----
    sealed class Scratch
    {
        public readonly int[] NameScore;
        public readonly int[] NameStamp;
        public byte[] MaskPass;   // SIMD 预筛结果（每 name 一个 0/1），复用
        public int Stamp;
        public Hit[] Heap;   // 可 resize（非 readonly）
        public int HeapCount;
        public readonly PathScratch Path = new();   // 串行 ToEntry 复用
        public Scratch(int distinctCount)
        {
            NameScore = new int[distinctCount];
            NameStamp = new int[distinctCount];
            MaskPass = new byte[distinctCount];
            Heap = new Hit[1];
        }
        public void EnsureHeap(int size)
        {
            if (Heap.Length < size) Array.Resize(ref Heap, size);
        }
    }
    readonly Scratch _scratch;
    readonly object _queryLock = new();

    readonly record struct Hit(int Score, int Node);

    sealed class Narrow
    {
        public string Query = "";
        public bool ShowHidden, ShowProtected, Recursive;
        public int[] Ids = Array.Empty<int>();
        public bool Applies(string next, bool hidden, bool protectedSystem, bool recursive) =>
            ShowHidden == hidden && ShowProtected == protectedSystem && Recursive == recursive &&
            next.TrimStart().StartsWith(Query.Trim(), StringComparison.OrdinalIgnoreCase);
    }
    Narrow? _narrow;

    // 查询缓存：同一 query + 相同开关直接返回，逐字输入则走收窄。
    sealed class CacheEntry
    {
        public string Key = "";
        public FileEntry[] Result = Array.Empty<FileEntry>();
    }
    readonly List<CacheEntry> _cache = new();
    const int MaxCache = 12;

    // 进程内常驻实例：narrowing / 缓存依赖同实例跨按键复用。
    static readonly Dictionary<string, FileIndex> Live = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>大变动后调用：丢弃常驻实例与磁盘缓存，下次查询重建。</summary>
    public static void Invalidate(string root)
    {
        try
        {
            string key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            lock (Live) { Live.Remove(key); }
            File.Delete(CachePathFor(root));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // FrozenSet（.NET 8+）：不可变哈希集，查找无锁无重哈希，比 HashSet 更省内存更快。
    static readonly FrozenSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "$recycle.bin", "system volume information", "$windows.~bt", "$windows.~ws",
        "#snapshot", "#recycle", "@eadir", "@recycle", "@recently-snapshot",
        ".@__thumb", ".snapshot", ".snapshots", "~snapshot", ".zfs",
        "node_modules", ".git", "__pycache__", ".venv", ".gradle", ".next",
        ".nuxt", ".svelte-kit", ".turbo", ".parcel-cache", ".pnpm-store", ".yarn",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    // SearchValues（.NET 8+）：.NET 11 内部用 Vector256 硬件指令做 IndexOfAny，
    // 且实例静态复用——取代 CanStore 里每次查询都 new 的 char[]。
    static readonly SearchValues<char> SpecialChars =
        SearchValues.Create("!^$\\'\\/*?:|");

    static string CacheDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AwAUI.Files", "index");

    static string CachePathFor(string root)
    {
        string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return Path.Combine(CacheDir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16] + ".idx");
    }

    public static bool HasCache(string root)
    {
        try { return File.Exists(CachePathFor(root)); }
        catch { return false; }
    }

    /// <summary>进程内常驻上限：搜索过的根索引只留最近 N 个，防止"搜过几十个目录后累积几百 MB"。</summary>
    const int MaxLiveIndexes = 4;

    /// <summary>
    /// 取索引（命中内存→加载磁盘缓存→构建）。
    /// keepInMemory=false 供启动预热用：只把磁盘缓存建好（下次搜索 Load 几百 ms），
    /// 不塞进 Live 常驻——预热多个盘否则会把 200MB+ 索引全驻留内存（真机 A/B：535MB vs 300MB）。
    /// </summary>
    public static FileIndex? TryGet(string root, CancellationToken token = default, bool keepInMemory = true)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;
        string key;
        try { key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)); }
        catch { return null; }

        lock (Live)
        {
            if (Live.TryGetValue(key, out FileIndex? live) && live.Count > 0) return live;
        }

        string cache = CachePathFor(root);
        FileIndex? index = null;
        try
        {
            if (File.Exists(cache))
            {
                index = Load(cache, root);
                if (index is not null && SignatureChanged(root, index)) index = null;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        if (index is null)
        {
            index = Build(root, token);
            index._signature = TopLevelSignature(root);
            try
            {
                Directory.CreateDirectory(CacheDir);
                Save(cache, index);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        if (keepInMemory)
        {
            lock (Live)
            {
                // 超过上限整体淘汰：索引均可从磁盘缓存秒级重建，比维护 LRU 更简单且不会泄漏。
                if (Live.Count >= MaxLiveIndexes && !Live.ContainsKey(key)) Live.Clear();
                Live[key] = index;
            }
        }
        return index;
    }

    public static FileIndex Rebuild(string root, CancellationToken token = default)
    {
        FileIndex built = Build(root, token);
        built._signature = TopLevelSignature(root);
        try
        {
            Directory.CreateDirectory(CacheDir);
            Save(CachePathFor(root), built);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return built;
    }

    static FileIndex Build(string root, CancellationToken token)
    {
        var names = new List<string>();
        var nameIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var parents = new List<int>();
        var nameIds = new List<int>();
        var flags = new List<byte>();
        var sizes = new List<long>();
        var mtimes = new List<long>();

        int NameIdOf(string name)
        {
            if (nameIndex.TryGetValue(name, out int id)) return id;
            id = names.Count; names.Add(name); nameIndex[name] = id; return id;
        }

        // (目录路径, 该目录子项的 parent id)
        var stack = new Stack<(string Dir, int Parent)>();
        stack.Push((root, -1));
        while (stack.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            (string dir, int parent) = stack.Pop();
            FileSystemInfo[] items;
            try { items = new DirectoryInfo(dir).GetFileSystemInfos(); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            foreach (FileSystemInfo info in items)
            {
                token.ThrowIfCancellationRequested();
                FileAttributes attr;
                long size = 0, mtime = 0;
                try
                {
                    attr = info.Attributes;
                    if ((attr & FileAttributes.Directory) == 0) size = ((FileInfo)info).Length;
                    mtime = info.LastWriteTimeUtc.Ticks;
                }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if ((attr & FileAttributes.ReparsePoint) != 0) continue;   // junction/链接不成环

                bool isDir = (attr & FileAttributes.Directory) != 0;
                byte f = (byte)((isDir ? 1 : 0) | ((attr & FileAttributes.Hidden) != 0 ? 2 : 0) |
                                ((attr & FileAttributes.System) != 0 ? 4 : 0));
                int nodeId = parents.Count;
                parents.Add(parent);
                nameIds.Add(NameIdOf(info.Name));
                flags.Add(f); sizes.Add(size); mtimes.Add(mtime);

                if (isDir && !SkipDirs.Contains(info.Name)) stack.Push((info.FullName, nodeId));
                if (parents.Count >= MaxIndexedItems) break;
            }
            if (parents.Count >= MaxIndexedItems) break;
        }
        return new FileIndex(root, names.ToArray(), Array.ConvertAll(names.ToArray(), n => CharMask(n)),
            parents.ToArray(), nameIds.ToArray(), flags.ToArray(), sizes.ToArray(), mtimes.ToArray());
    }

    static long TopLevelSignature(string root)
    {
        long count = 0, newest = 0;
        try
        {
            foreach (FileSystemInfo info in new DirectoryInfo(root).EnumerateFileSystemInfos())
            {
                count++;
                try { if (info.LastWriteTimeUtc.Ticks > newest) newest = info.LastWriteTimeUtc.Ticks; }
                catch { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return count * 1_000_000 + (newest % 1_000_000);
    }

    static bool SignatureChanged(string root, FileIndex index) =>
        index.Count == 0 || (index._signature != 0 && TopLevelSignature(root) != index._signature);

    static void Save(string path, FileIndex index)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var w = new BinaryWriter(fs, Encoding.UTF8);
        w.Write(0x46494C45); w.Write(FormatVersion); w.Write(index._root); w.Write(index._signature);
        w.Write(index._names.Length);
        foreach (string n in index._names) w.Write(n);
        w.Write(index._parents.Length);
        for (int i = 0; i < index._parents.Length; i++)
        {
            w.Write(index._parents[i]); w.Write(index._nameIds[i]); w.Write(index._flags[i]);
            w.Write(index._sizes[i]); w.Write(index._mtimes[i]);
        }
    }

    static FileIndex? Load(string path, string root)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var r = new BinaryReader(fs, Encoding.UTF8);
        if (r.ReadInt32() != 0x46494C45 || r.ReadInt32() != FormatVersion) return null;
        string savedRoot = r.ReadString();
        if (!string.Equals(savedRoot, root, StringComparison.OrdinalIgnoreCase)) return null;
        long signature = r.ReadInt64();
        int nameCount = r.ReadInt32();
        if (nameCount < 0 || nameCount > MaxIndexedItems) return null;
        var names = new string[nameCount];
        for (int i = 0; i < nameCount; i++) names[i] = r.ReadString();
        int count = r.ReadInt32();
        if (count < 0 || count > MaxIndexedItems) return null;
        var masks = new uint[nameCount];
        for (int i = 0; i < nameCount; i++) masks[i] = CharMask(names[i]);
        var parents = new int[count]; var nameIds = new int[count]; var flags = new byte[count];
        var sizes = new long[count]; var mtimes = new long[count];
        for (int i = 0; i < count; i++)
        {
            parents[i] = r.ReadInt32(); nameIds[i] = r.ReadInt32(); flags[i] = r.ReadByte();
            sizes[i] = r.ReadInt64(); mtimes[i] = r.ReadInt64();
        }
        return new FileIndex(root, names, masks, parents, nameIds, flags, sizes, mtimes) { _signature = signature };
    }

    /// <summary>
    /// 纯内存查询：distinct 名字只打分一次 → 节点扫描查表 → top-K 堆 → 仅为命中重建路径。
    /// </summary>
    public FileEntry[] Query(string query, int limit, bool showHidden, bool showProtectedSystem,
        bool recursive, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(query) || Count == 0) return Array.Empty<FileEntry>();
        limit = limit <= 0 ? 5000 : limit;
        string text = query.Trim();
        string key = text + "\u0001" + showHidden + "\u0001" + showProtectedSystem + "\u0001" + recursive;

        lock (_queryLock)
        {
            // LRU 缓存命中：逐字回退/重复搜索瞬时返回，零打分。
            for (int i = _cache.Count - 1; i >= 0; i--)
            {
                if (!string.Equals(_cache[i].Key, key, StringComparison.Ordinal)) continue;
                CacheEntry hit = _cache[i];
                _cache.RemoveAt(i); _cache.Add(hit);
                return hit.Result;
            }

            ReadOnlySpan<char> span = text.AsSpan();
            (uint need, bool nonAscii) = Needle(span);

            // stackalloc 切词（.NET 11 JIT 边界检查消除 + Span<Range>）：零堆分配。
            // 查询词通常 1~4 个，32 足够；超长查询按前 32 词处理（不影响真实性）。
            Span<Range> termBuf = stackalloc Range[32];
            int termCount = SplitTerms(span, termBuf);

            Narrow? narrow = _narrow;
            bool narrowing = narrow is not null && narrow.Applies(text, showHidden, showProtectedSystem, recursive);
            int[]? candidates = narrowing ? narrow!.Ids : null;
            bool canStore = CanStore(span) && (candidates is null || candidates.Length <= 50_000);

            long t0 = BenchmarkProbe ? Stopwatch.GetTimestamp() : 0;
            Scratch s = _scratch;
            s.Stamp++;
            int stamp = s.Stamp;
            bool allNodes = candidates is null;

            // ① 仅收窄查询需要 stamp 标记：全新查询所有名字都参与打分，
            //    省掉对 200 万节点的整趟随机写（原实现每个 nameId 都被标记，纯属浪费）。
            if (!allNodes)
            {
                foreach (int id in candidates!) s.NameStamp[_nameIds[id]] = stamp;
            }
            // Vector256 SIMD 批量掩码预筛（.NET 11 硬件内在函数）：一次对 8 个名字的 char mask
            // 做 AND 比较，把 pass 写入复用 byte[]；尾部不足 8 个走标量。
            // mayMatch = (mask & NonAscii)!=0 || (!nonAscii && (mask & need)==need)
            int lanes = Vector256<uint>.Count;
            int simdEnd = _masks.Length - lanes + 1;
            int mi = 0;
            if (Vector256.IsHardwareAccelerated && simdEnd > 0)
            {
                Vector256<uint> vNeed = Vector256.Create(need);
                Vector256<uint> vNonAscii = Vector256.Create(BitNonAscii);
                unsafe
                {
                    fixed (uint* masksPtr = _masks)
                    {
                        for (; mi < simdEnd; mi += lanes)
                        {
                            Vector256<uint> v = Vector256.Load(masksPtr + mi);
                            // hasNonAscii = (v & NonAscii) != 0
                            Vector256<uint> hasNa = Vector256.GreaterThan(Vector256.BitwiseAnd(v, vNonAscii), Vector256<uint>.Zero);
                            // needOk = (v & need) == need
                            Vector256<uint> needOk = Vector256.Equals(Vector256.BitwiseAnd(v, vNeed), vNeed);
                            // 含中文的查询：只有含非 ASCII 的名字可能匹配；
                            // 纯 ASCII 查询：只需 needOk——纯中文名不含查询字母，子序列匹配必然失败，
                            // 放行它们只会让几十万中文名白跑一遍 ScoreTerm。
                            Vector256<uint> pass = nonAscii ? hasNa : needOk;
                            // 每个 uint lane 的符号位 → 8 位掩码
                            uint bits = (uint)pass.ExtractMostSignificantBits();
                            for (int lane = 0; lane < lanes; lane++)
                                s.MaskPass[mi + lane] = (byte)((bits >> lane) & 1);
                        }
                    }
                }
            }
            for (; mi < _masks.Length; mi++)
                s.MaskPass[mi] = MayMatch(_masks[mi], need, nonAscii) ? (byte)1 : (byte)0;
            long t1 = BenchmarkProbe ? Stopwatch.GetTimestamp() : 0;

            // 打分循环并行化：98 万名字独立打分，各写各的 NameScore[nameId]，无冲突。
            // 小索引（<2 万名字）走串行，避免 Parallel 调度开销反超。
            byte[] maskPass = s.MaskPass;
            int[] scores = s.NameScore;
            int[] stampArr = s.NameStamp;
            string[] names = _names;
            if (_names.Length >= 20_000 && !token.IsCancellationRequested)
            {
                string[] terms = new string[termCount];
                for (int t = 0; t < termCount; t++) terms[t] = span[termBuf[t]].ToString();
                Parallel.For(0, _names.Length, new ParallelOptions
                    {
                        MaxDegreeOfParallelism = Environment.ProcessorCount,
                        CancellationToken = token,
                    },
                    nameId =>
                    {
                        if (maskPass[nameId] == 0 || (!allNodes && stampArr[nameId] != stamp))
                        {
                            scores[nameId] = 0;
                            return;
                        }
                        int total = 0;
                        for (int ti = 0; ti < terms.Length; ti++)
                        {
                            int sc = ScoreTerm(names[nameId], terms[ti]);
                            if (sc <= 0) { total = 0; break; }
                            total += sc;
                        }
                        scores[nameId] = total;
                    });
            }
            else
            {
                for (int nameId = 0; nameId < _names.Length; nameId++)
                {
                    // 未通过掩码（或收窄时未被本次标记）的名字必须清零分数：
                    // NameScore 是跨查询复用的缓冲，残留上一次查询的正分会让
                    // 节点扫描把无关文件错当成命中（陈旧分数串味）。
                    if (maskPass[nameId] == 0 || (!allNodes && stampArr[nameId] != stamp))
                    {
                        scores[nameId] = 0;
                        continue;
                    }
                    scores[nameId] = Score(names[nameId], span, termBuf[..termCount]);
                }
            }
            long t2 = BenchmarkProbe ? Stopwatch.GetTimestamp() : 0;

            // ② 节点扫描：flags/范围过滤 + 查名字分，维护 top-K 最小堆。
            int total = candidates?.Length ?? _nameIds.Length;
            s.EnsureHeap(limit);
            s.HeapCount = 0;
            var allHits = canStore ? new List<int>() : null;
            for (int k = 0; k < total; k++)
            {
                if ((k & 4095) == 0 && token.IsCancellationRequested) return Array.Empty<FileEntry>();
                int id = candidates is null ? k : candidates[k];
                byte f = _flags[id];
                if (!showHidden && (f & 2) != 0) continue;
                if ((f & 4) != 0 && (!showHidden || !showProtectedSystem)) continue;
                if (!recursive && _parents[id] >= 0) continue;
                int score = s.NameScore[_nameIds[id]];
                if (score <= 0) continue;
                allHits?.Add(id);
                PushTopK(s, new Hit(score, id), limit);
            }

            long t3 = BenchmarkProbe ? Stopwatch.GetTimestamp() : 0;

            // ③ 收窄集合 = 本次完整命中（不是截断 top-K，否则下一字漏结果）。
            _narrow = canStore && allHits is not null
                ? new Narrow { Query = text, ShowHidden = showHidden, ShowProtected = showProtectedSystem,
                               Recursive = recursive, Ids = allHits.ToArray() }
                : null;

            // ④ top-K 排序，仅为命中重建路径与 FileEntry。
            var top = new Hit[s.HeapCount];
            Array.Copy(s.Heap, top, s.HeapCount);
            Array.Sort(top, (a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score)
                : _names[_nameIds[a.Node]].Length.CompareTo(_names[_nameIds[b.Node]].Length));
            var output = new FileEntry[top.Length];
            if (top.Length >= 1000 && Environment.ProcessorCount > 1)
            {
                // 路径重建并行：每线程独立 PathScratch，避免 StringBuilder/Parts 冲突。
                Parallel.For(0, top.Length,
                    new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
                    () => new PathScratch(),
                    (i, _state, ps) => { output[i] = ToEntry(top[i].Node, ps); return ps; },
                    _ps => { });
            }
            else
            {
                PathScratch serialPs = s.Path;
                for (int i = 0; i < top.Length; i++) output[i] = ToEntry(top[i].Node, serialPs);
            }
            long t4 = BenchmarkProbe ? Stopwatch.GetTimestamp() : 0;

            if (BenchmarkProbe)
            {
                double ns = 1000.0 / Stopwatch.Frequency;
                ProbeMaskMs = (t1 - t0) * ns;
                ProbeScoreMs = (t2 - t1) * ns;
                ProbeScanMs = (t3 - t2) * ns;
                ProbeBuildMs = (t4 - t3) * ns;
            }

            _cache.Add(new CacheEntry { Key = key, Result = output });
            if (_cache.Count > MaxCache) _cache.RemoveAt(0);
            return output;
        }
    }

    static void PushTopK(Scratch s, Hit hit, int limit)
    {
        if (s.HeapCount < limit)
        {
            int i = s.HeapCount++;
            s.Heap[i] = hit;
            while (i > 0)
            {
                int p = (i - 1) / 2;
                if (s.Heap[p].Score <= s.Heap[i].Score) break;
                (s.Heap[p], s.Heap[i]) = (s.Heap[i], s.Heap[p]);
                i = p;
            }
        }
        else if (s.HeapCount > 0 && hit.Score > s.Heap[0].Score)
        {
            s.Heap[0] = hit;
            int i = 0;
            while (true)
            {
                int l = i * 2 + 1, r = l + 1, smallest = i;
                if (l < s.HeapCount && s.Heap[l].Score < s.Heap[smallest].Score) smallest = l;
                if (r < s.HeapCount && s.Heap[r].Score < s.Heap[smallest].Score) smallest = r;
                if (smallest == i) break;
                (s.Heap[i], s.Heap[smallest]) = (s.Heap[smallest], s.Heap[i]);
                i = smallest;
            }
        }
    }

    /// <summary>沿 parent 链重建路径——只对 top-K 命中调用。段缓冲与 StringBuilder 均复用，零中间分配。</summary>
    FileEntry ToEntry(int nodeId, PathScratch ps)
    {
        // 从叶向根数深度，倒序填入复用数组。
        int depth = 0;
        for (int id = nodeId; id >= 0; id = _parents[id])
        {
            if (depth == ps.Parts.Length) Array.Resize(ref ps.Parts, ps.Parts.Length * 2);
            ps.Parts[depth++] = _names[_nameIds[id]];
        }
        var sb = ps.Builder;
        sb.Clear();
        sb.Append(_root);
        // 根已带尾分隔符（如 C:\）时避免拼出双分隔符。
        int rootLen = sb.Length;
        bool rootEndsSep = rootLen > 0 && sb[rootLen - 1] == Path.DirectorySeparatorChar;
        for (int i = depth - 1; i >= 0; i--)
        {
            if (!rootEndsSep || i != depth - 1) sb.Append(Path.DirectorySeparatorChar);
            sb.Append(ps.Parts[i]);
        }
        string full = sb.ToString();
        byte f = _flags[nodeId];
        long size = _sizes[nodeId];
        bool isDir = (f & 1) != 0;
        string name = _names[_nameIds[nodeId]];
        string ext = isDir ? "" : Path.GetExtension(name);
        var mtime = new DateTimeOffset(_mtimes[nodeId], TimeSpan.Zero);
        return new FileEntry(name, full, isDir, (f & 2) != 0, size, mtime, ext,
            isDir ? "文件夹" : (ext.Length == 0 ? "文件" : ext.TrimStart('.').ToUpperInvariant() + " 文件"),
            isDir ? "—" : FileSizeFormatter.Format(size), "—", isProtectedSystem: (f & 4) != 0);
    }

    static bool CanStore(ReadOnlySpan<char> text)
    {
        if (text.IndexOfAny(SpecialChars) >= 0) return false;   // SearchValues + SIMD，零分配
        // 手写 span 切词，取代 string.Split（后者每查询分配 string[] + N 个 string）。
        while (!text.IsEmpty)
        {
            int i = 0;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            if (i > start)
            {
                ReadOnlySpan<char> term = text[start..i];
                bool ascii = true;
                foreach (char c in term) if (c > 127) { ascii = false; break; }
                if (ascii && term.Length < 3) return false;
            }
            text = i < text.Length ? text[(i + 1)..] : default;
        }
        return true;
    }

    static uint CharBit(char c)
    {
        c = char.ToLowerInvariant(c);
        if (c >= 'a' && c <= 'z') return 1u << (c - 'a');
        if (c >= '0' && c <= '9') return BitDigit;
        return c switch
        {
            '.' => BitDot, '_' => BitUnderscore, '-' => BitDash, ' ' => BitSpace,
            _ => c > 127 ? BitNonAscii : 0u,
        };
    }

    static uint CharMask(string name)
    {
        uint mask = 0;
        foreach (char c in name) mask |= CharBit(c);
        return mask;
    }

    /// <summary>span 切词到调用方提供的 Range 缓冲（stackalloc），零分配。</summary>
    static int SplitTerms(ReadOnlySpan<char> text, Span<Range> dest)
    {
        int count = 0;
        while (!text.IsEmpty && count < dest.Length)
        {
            int i = 0;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length) break;
            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            dest[count++] = new Range(start, i);
            text = text[i..];
        }
        return count;
    }

    static (uint Need, bool NonAscii) Needle(ReadOnlySpan<char> query)
    {
        uint need = 0; bool nonAscii = false;
        foreach (char c in query)
        {
            if (c > 127) nonAscii = true; else need |= CharBit(c);
        }
        return (need, nonAscii);
    }

    static bool MayMatch(uint mask, uint need, bool nonAscii) =>
        nonAscii ? (mask & BitNonAscii) != 0 : (mask & need) == need;

    static int Score(ReadOnlySpan<char> name, ReadOnlySpan<char> query, ReadOnlySpan<Range> terms)
    {
        int total = 0;
        foreach (Range r in terms)
        {
            int s = ScoreTerm(name, query[r]);
            if (s <= 0) return 0;
            total += s;
        }
        return total;
    }

    static int ScoreTerm(ReadOnlySpan<char> name, ReadOnlySpan<char> term)
    {
        int direct = name.IndexOf(term, StringComparison.OrdinalIgnoreCase);   // span SIMD 加速
        if (direct >= 0) return 100_000 - direct * 16 - name.Length;
        int ni = 0, ti = 0, gaps = 0, streak = 0, best = 0;
        while (ni < name.Length && ti < term.Length)
        {
            if (char.ToLowerInvariant(name[ni]) == char.ToLowerInvariant(term[ti]))
            { ti++; streak++; if (streak > best) best = streak; }
            else if (streak > 0) { gaps++; streak = 0; }
            ni++;
        }
        return ti < term.Length ? 0 : 40_000 - gaps * 24 - (name.Length - term.Length) * 4 + best * 8;
    }
}
