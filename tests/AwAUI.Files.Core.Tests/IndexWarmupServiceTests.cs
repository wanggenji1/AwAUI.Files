using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.Files.Core.Services;
using Xunit;

namespace AwAUI.Files.Core.Tests;

/// <summary>启动预热：根列表纯函数 + 串行委托调用 + 单根失败不影响其它根 + 禁用不启动。</summary>
public class IndexWarmupServiceTests
{
    [Fact]
    public void WarmupRoots_ContainsHome_AndNoDuplicates()
    {
        string[] roots = IndexWarmupService.WarmupRoots();
        Assert.NotEmpty(roots);
        Assert.Contains(roots, r => r.Contains("Users", StringComparison.OrdinalIgnoreCase) || r.EndsWith(":"));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string r in roots) Assert.True(seen.Add(r), "重复根：" + r);
    }

    [Fact]
    public void Start_CallsEnsureForEveryRoot_Serially()
    {
        var calls = new List<string>();
        int active = 0, maxActive = 0;
        using var svc = new IndexWarmupService((root, _) =>
        {
            int now = Interlocked.Increment(ref active);
            Interlocked.Exchange(ref maxActive, Math.Max(Volatile.Read(ref maxActive), now));
            lock (calls) calls.Add(root);
            Thread.Sleep(10);
            Interlocked.Decrement(ref active);
        }, () => true);
        bool completed = false;
        svc.Completed += () => completed = true;
        svc.Start(delayMs: 0);
        SpinWait.SpinUntil(() => completed, TimeSpan.FromSeconds(5));
        Assert.True(completed, "预热未完成");
        Assert.Equal(IndexWarmupService.WarmupRoots().Length, calls.Count);
        Assert.Equal(1, Volatile.Read(ref maxActive)); // 串行：任意时刻只有一个根在构建
        Assert.Equal(calls.Count, svc.Done);
        Assert.Null(svc.LastError);
    }

    [Fact]
    public void OneRootFails_OthersStillProcessed_AndErrorReported()
    {
        // 不依赖本机有几个固定盘：让第一个根失败，验证其余根仍被处理 + 错误上报。
        string[] roots = IndexWarmupService.WarmupRoots();
        if (roots.Length < 2) return; // 只有一个根时无法验证"其它仍处理"，跳过（环境决定）
        var ok = new List<string>();
        int processed = 0;
        using var svc = new IndexWarmupService((root, _) =>
        {
            int n = Interlocked.Increment(ref processed);
            if (n == 1) throw new InvalidOperationException("root fail");
            lock (ok) ok.Add(root);
        }, () => true);
        bool completed = false;
        svc.Completed += () => completed = true;
        svc.Start(delayMs: 0);
        SpinWait.SpinUntil(() => completed, TimeSpan.FromSeconds(5));
        Assert.True(completed);
        Assert.Equal(roots.Length, processed);
        Assert.NotEmpty(ok);
        Assert.Contains("root fail", svc.LastError);
    }

    [Fact]
    public void Disabled_DoesNotStart()
    {
        int calls = 0;
        using var svc = new IndexWarmupService((_, _) => Interlocked.Increment(ref calls), () => false);
        svc.Start(delayMs: 0);
        Thread.Sleep(100);
        Assert.Equal(0, calls);
        Assert.False(svc.IsRunning);
    }
}
