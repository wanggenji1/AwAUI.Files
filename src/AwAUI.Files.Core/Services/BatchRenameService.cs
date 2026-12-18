using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 批量重命名：按"前缀 + 连续编号 + 保留原扩展名"规则给多个文件重命名。
/// 纯 BCL、UI 无关。先算好全部目标路径并做冲突/重复检测，全部合法才执行（全有或全无），
/// 避免改到一半撞名导致部分文件丢失可追溯性。
/// </summary>
public static class BatchRenameService
{
    public sealed record Plan(string Source, string Target, string NewName);
    public sealed record Result(int Renamed, IReadOnlyList<string> Errors);

    /// <summary>
    /// 生成重命名计划。prefix 为空时用原文件名；start 为起始编号（至少 0）；
    /// digits 为编号补零位数（1~6）。目标与源同名视为无变化（跳过）。
    /// </summary>
    public static Plan[] BuildPlan(IEnumerable<string> sources, string prefix, int start = 1, int digits = 2)
    {
        var list = sources.Where(s => !string.IsNullOrWhiteSpace(s) &&
            (File.Exists(s) || Directory.Exists(s)) &&
            !PathSafety.IsReparsePoint(s)).ToList();
        digits = Math.Clamp(digits, 1, 6);
        start = Math.Max(0, start);
        var plans = new List<Plan>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int index = start;
        foreach (string source in list)
        {
            string? parent = Path.GetDirectoryName(source);
            if (parent is null) continue;
            bool isDir = Directory.Exists(source);
            string ext = isDir ? "" : Path.GetExtension(source);
            string stem = isDir ? Path.GetFileName(Path.TrimEndingDirectorySeparator(source)) : Path.GetFileNameWithoutExtension(source);
            string newStem = string.IsNullOrWhiteSpace(prefix) ? stem : prefix.Trim();
            string number = index.ToString().PadLeft(digits, '0');
            string newName = newStem + number + ext;
            string target = Path.Combine(parent, newName);
            if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase)) { index++; continue; }
            if (seen.Add(target)) plans.Add(new Plan(source, target, newName));
            index++;
        }
        return plans.ToArray();
    }

    /// <summary>校验计划：目标已存在（且不是自身源）、或目标重复 → 返回错误清单。</summary>
    public static string[] Validate(Plan[] plans)
    {
        var errors = new List<string>();
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Plan plan in plans)
        {
            if (File.Exists(plan.Target) || Directory.Exists(plan.Target))
                errors.Add(plan.Target + "：目标已存在");
            if (!targets.Add(plan.Target))
                errors.Add(plan.Target + "：编号重复");
            if (!File.Exists(plan.Source) && !Directory.Exists(plan.Source))
                errors.Add(plan.Source + "：源不存在");
        }
        return errors.ToArray();
    }

    /// <summary>执行计划（调用方应先 Validate）。逐项重命名，失败计入 Errors 不中断其余。</summary>
    public static Result Apply(Plan[] plans)
    {
        var errors = new List<string>();
        int done = 0;
        foreach (Plan plan in plans)
        {
            try
            {
                if (!FileOperations.Rename(plan.Source, plan.NewName))
                    errors.Add(plan.Source + "：重命名失败");
                else
                    done++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                errors.Add(plan.Source + "：" + e.Message);
            }
        }
        return new Result(done, errors);
    }
}
