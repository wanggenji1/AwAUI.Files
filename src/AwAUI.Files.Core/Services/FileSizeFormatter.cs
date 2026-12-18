using System;
using System.Globalization;

namespace AwAUI.Files.Core.Services;

public static class FileSizeFormatter
{
    private const long Kilobyte = 1024L;
    private const long Megabyte = Kilobyte * 1024L;
    private const long Gigabyte = Megabyte * 1024L;
    private const long Terabyte = Gigabyte * 1024L;

    /// <summary>默认（二进制、传统 KB 后缀）格式，保持既有调用口径完全不变。</summary>
    public static string Format(long bytes) => LegacyFormat(bytes);

    /// <summary>
    /// 按单位制格式化。binary=true 用 1024 进制 + KiB/MiB/GiB/TiB（设置项“二进制单位”开启）；
    /// binary=false 用 1000 进制 + KB/MB/GB/TB（十进制单位）。
    /// </summary>
    public static string Format(long bytes, bool binary)
    {
        // 与 LegacyFormat 对齐：负长度（特殊文件/异常调用方）统一显示 "—"，不出现 "-1 B"。
        if (bytes < 0) return "—";
        return binary ? BinaryFormat(bytes) : DecimalFormat(bytes);
    }

    static string LegacyFormat(long bytes)
    {
        if (bytes < 0) return "—";
        if (bytes < Kilobyte) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        if (bytes < Megabyte) return Scale(bytes, Kilobyte) + " KB";
        if (bytes < Gigabyte) return Scale(bytes, Megabyte) + " MB";
        if (bytes < Terabyte) return Scale(bytes, Gigabyte) + " GB";
        return Scale(bytes, Terabyte) + " TB";
    }

    static string BinaryFormat(long bytes)
    {
        if (bytes < Kilobyte) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        if (bytes < Megabyte) return Scale(bytes, Kilobyte) + " KiB";
        if (bytes < Gigabyte) return Scale(bytes, Megabyte) + " MiB";
        if (bytes < Terabyte) return Scale(bytes, Gigabyte) + " GiB";
        return Scale(bytes, Terabyte) + " TiB";
    }

    static string DecimalFormat(long bytes)
    {
        const long k = 1000L, m = k * k, g = m * k, t = g * k;
        if (bytes < k) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        if (bytes < m) return Scale(bytes, k) + " KB";
        if (bytes < g) return Scale(bytes, m) + " MB";
        if (bytes < t) return Scale(bytes, g) + " GB";
        return Scale(bytes, t) + " TB";
    }

    private static string Scale(long bytes, long unit) =>
        (bytes / (double)unit).ToString("0.#", CultureInfo.InvariantCulture);
}
