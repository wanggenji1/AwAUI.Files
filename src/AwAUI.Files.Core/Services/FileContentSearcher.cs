using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace AwAUI.Files.Core.Services;

/// <summary>
/// 文本内容搜索：只对文本类扩展名读取前 MaxBytes 字节做大小写不敏感匹配。
/// 二进制/大文件跳过，异常吞掉（搜索链路不能被单个坏文件打断）。
/// </summary>
public static class FileContentSearcher
{
    public const int MaxBytes = 256 * 1024;

    static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".csv", ".json", ".xml", ".cs", ".log", ".ini", ".yaml", ".yml",
        ".cpp", ".h", ".hpp", ".java", ".js", ".ts", ".tsx", ".jsx", ".py", ".rs", ".go",
        ".rb", ".php", ".sh", ".bat", ".ps1", ".sql", ".html", ".htm", ".css", ".scss",
        ".toml", ".cfg", ".conf", ".properties", ".gradle", ".csproj", ".sln", ".slnx",
        ".props", ".targets", ".gitignore", ".dockerfile", ".rtf",
    };

    public static bool Matches(string path, string query) => Matches(path, query, default);

    /// <summary>
    /// 带取消的版本：坏盘/掉线网络盘的 Read 会长时间阻塞，必须在每轮读取前后检查取消，
    /// 否则搜索 worker 被卡死且 UI 只能用 generation 丢弃结果、无法真正终止。
    /// 取消时抛 OperationCanceledException 让调用方整批终止。
    /// </summary>
    public static bool Matches(string path, string query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        if (!TextExtensions.Contains(Path.GetExtension(path))) return false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0) return false;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            int count = (int)Math.Min(MaxBytes, info.Length);
            byte[] buffer = new byte[count];
            int read = 0;
            while (read < count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int n = stream.Read(buffer, read, count - read);
                if (n <= 0) break;
                read += n;
            }
            cancellationToken.ThrowIfCancellationRequested();
            // 按字节数硬截断会把 UTF-8 多字节字符（emoji/中文）切在中间，
            // 用替换解码器会产生 U+FFFD 并使边界处的查询漏命中。改用严格解码并回退到合法前缀。
            string text = DecodeUtf8Prefix(buffer, read);
            return text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// 严格 UTF-8 解码：若末尾是不完整的多字节序列，丢弃这些残字节再解码，
    /// 保证截断边界不产生 U+FFFD。检测到 UTF-16 BOM 时改用对应编码。
    /// </summary>
    /// <summary>严格 UTF-8 前缀解码（截断的多字节残尾丢弃），UI 文本预览复用同一口径。</summary>
    public static string DecodeUtf8Prefix(byte[] buffer, int read)
    {
        // UTF-32 BOM 必须先于 UTF-16 判断（FF FE 00 00 以 FF FE 开头，旧逻辑会误判成 UTF-16 LE）。
        if (read >= 4 && buffer[0] == 0xFF && buffer[1] == 0xFE && buffer[2] == 0x00 && buffer[3] == 0x00)
            return System.Text.Encoding.UTF32.GetString(buffer, 4, read - 4 - ((read - 4) % 4));
        if (read >= 4 && buffer[0] == 0x00 && buffer[1] == 0x00 && buffer[2] == 0xFE && buffer[3] == 0xFF)
            return new System.Text.UTF32Encoding(true, false).GetString(buffer, 4, read - 4 - ((read - 4) % 4));
        if (read >= 2 && buffer[0] == 0xFF && buffer[1] == 0xFE)
            return System.Text.Encoding.Unicode.GetString(buffer, 2, read - 2 - ((read - 2) % 2));
        if (read >= 2 && buffer[0] == 0xFE && buffer[1] == 0xFF)
            return System.Text.Encoding.BigEndianUnicode.GetString(buffer, 2, read - 2 - ((read - 2) % 2));

        // 无 BOM 的 UTF-16：奇数位 NUL 密度高（ASCII 文本场景）。不识别时按 UTF-8 解会夹 NUL 导致 ASCII 查询漏命中
        // （编码边界坑）。阈值 0.6 且至少 8 字节，避免误伤二进制。
        if (read >= 8)
        {
            int odd = 0, even = 0;
            for (int i = 0; i < read; i++)
            {
                if (buffer[i] != 0) continue;
                if ((i & 1) == 0) even++; else odd++;
            }
            int half = read / 2;
            if (odd > even && odd >= half * 0.6)
                return System.Text.Encoding.Unicode.GetString(buffer, 0, read - (read % 2));
            if (even > odd && even >= half * 0.6)
                return System.Text.Encoding.BigEndianUnicode.GetString(buffer, 0, read - (read % 2));
        }

        // 文本却含 NUL（扩展名白名单误判）：按二进制处理，避免假命中。
        for (int i = 0; i < read; i++) if (buffer[i] == 0) return string.Empty;

        int valid = read;
        while (valid > 0)
        {
            byte b = buffer[valid - 1];
            if (b < 0x80) break;
            // 从末尾往前找 UTF-8 序列起始字节（0xC0..0xF7），校验该序列是否能完整放下。
            int start = valid - 1;
            while (start > 0 && (buffer[start] & 0xC0) == 0x80) start--;
            byte lead = buffer[start];
            int need = lead >= 0xF0 ? 4 : lead >= 0xE0 ? 3 : lead >= 0xC0 ? 2 : 1;
            if (valid - start >= need && lead >= 0xC0) break;
            valid = start;
        }
        return new System.Text.UTF8Encoding(false, false).GetString(buffer, 0, valid);
    }

    /// <summary>供 UI 判断某文件是否会被内容搜索覆盖（用于提示"二进制文件不搜索内容"）。</summary>
    public static bool IsTextFile(string path) => TextExtensions.Contains(Path.GetExtension(path));
}
