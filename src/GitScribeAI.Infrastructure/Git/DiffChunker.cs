using System.Text;
using GitScribeAI.Core.Abstractions;
using GitScribeAI.Core.Models;

namespace GitScribeAI.Infrastructure.Git;

/// <summary>
/// 优先按 <c>diff --git</c> 文件边界拆分，单文件过大再按行切块。
/// </summary>
public sealed class DiffChunker : IDiffChunker
{
    public IReadOnlyList<DiffChunk> Split(string diff, int chunkSizeChars, int maxChunks)
    {
        chunkSizeChars = Math.Clamp(chunkSizeChars, 500, 50_000);
        maxChunks = Math.Clamp(maxChunks, 1, 30);

        if (string.IsNullOrWhiteSpace(diff))
        {
            return
            [
                new DiffChunk { Index = 0, Total = 1, Label = "(empty)", Content = "(no diff)" }
            ];
        }

        // 未超限：单片
        if (diff.Length <= chunkSizeChars)
        {
            return
            [
                new DiffChunk
                {
                    Index = 0,
                    Total = 1,
                    Label = DetectSingleLabel(diff),
                    Content = diff
                }
            ];
        }

        var fileBlocks = SplitByFile(diff);
        var pieces = new List<(string Label, string Content)>();

        foreach (var (label, content) in fileBlocks)
        {
            if (content.Length <= chunkSizeChars)
            {
                pieces.Add((label, content));
            }
            else
            {
                // 大文件按行切
                foreach (var part in SplitByLines(content, chunkSizeChars))
                    pieces.Add((label, part));
            }
        }

        // 合并过小相邻片，尽量接近 chunkSize
        pieces = CoalesceSmallPieces(pieces, chunkSizeChars);

        if (pieces.Count > maxChunks)
        {
            // 超出上限：保留前 maxChunks-1 片，剩余合并并截断
            var head = pieces.Take(maxChunks - 1).ToList();
            var tail = pieces.Skip(maxChunks - 1).ToList();
            var merged = string.Join("\n", tail.Select(t => t.Content));
            if (merged.Length > chunkSizeChars)
                merged = merged[..chunkSizeChars] + "\n…(remaining files truncated)…";
            head.Add(($"and {tail.Count} more files", merged));
            pieces = head;
        }

        var total = pieces.Count;
        return pieces.Select((p, i) => new DiffChunk
        {
            Index = i,
            Total = total,
            Label = p.Label,
            Content = p.Content
        }).ToList();
    }

    private static List<(string Label, string Content)> SplitByFile(string diff)
    {
        var lines = diff.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var blocks = new List<(string Label, string Content)>();
        var currentLabel = "patch";
        var sb = new StringBuilder();

        void Flush()
        {
            if (sb.Length == 0) return;
            blocks.Add((currentLabel, sb.ToString().TrimEnd()));
            sb.Clear();
        }

        foreach (var line in lines)
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                Flush();
                currentLabel = ParseGitPath(line);
            }

            sb.AppendLine(line);
        }

        Flush();
        return blocks.Count > 0 ? blocks : [("patch", diff)];
    }

    private static string ParseGitPath(string diffGitLine)
    {
        // diff --git a/path b/path
        var parts = diffGitLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 4)
        {
            var b = parts[3];
            return b.StartsWith("b/", StringComparison.Ordinal) ? b[2..] : b;
        }
        return "file";
    }

    private static IEnumerable<string> SplitByLines(string content, int chunkSize)
    {
        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            if (sb.Length > 0 && sb.Length + line.Length + 1 > chunkSize)
            {
                yield return sb.ToString().TrimEnd();
                sb.Clear();
            }

            sb.AppendLine(line);

            // 单行超长硬切
            if (sb.Length > chunkSize * 2)
            {
                var s = sb.ToString();
                yield return s[..Math.Min(chunkSize, s.Length)];
                sb.Clear();
            }
        }

        if (sb.Length > 0)
            yield return sb.ToString().TrimEnd();
    }

    private static List<(string Label, string Content)> CoalesceSmallPieces(
        List<(string Label, string Content)> pieces,
        int chunkSize)
    {
        if (pieces.Count <= 1) return pieces;

        var result = new List<(string Label, string Content)>();
        string? accLabel = null;
        var acc = new StringBuilder();

        void FlushAcc()
        {
            if (acc.Length == 0) return;
            result.Add((accLabel ?? "files", acc.ToString().TrimEnd()));
            acc.Clear();
            accLabel = null;
        }

        foreach (var (label, content) in pieces)
        {
            if (acc.Length == 0)
            {
                accLabel = label;
                acc.Append(content);
                continue;
            }

            if (acc.Length + content.Length + 2 <= chunkSize)
            {
                acc.AppendLine();
                acc.Append(content);
                if (accLabel != label)
                    accLabel = $"{accLabel}, {label}";
            }
            else
            {
                FlushAcc();
                accLabel = label;
                acc.Append(content);
            }
        }

        FlushAcc();
        return result;
    }

    private static string DetectSingleLabel(string diff)
    {
        var idx = diff.IndexOf("diff --git ", StringComparison.Ordinal);
        if (idx < 0) return "diff";
        var end = diff.IndexOf('\n', idx);
        var line = end < 0 ? diff[idx..] : diff[idx..end];
        return ParseGitPath(line);
    }
}
