using System.Text;
using GitScribeAI.Core.Abstractions;

namespace GitScribeAI.Infrastructure.Git;

/// <summary>
/// 上下文防护：超长 Diff 仅保留变更行及上下 3 行上下文，再按字符上限截断。
/// </summary>
public sealed class DiffTruncator : IDiffTruncator
{
    private const int ContextLines = 3;

    public (string Text, bool Truncated) Truncate(string diff, int maxChars)
    {
        if (string.IsNullOrEmpty(diff))
            return (string.Empty, false);

        if (maxChars <= 0)
            return ("(diff omitted: maxChars <= 0)", true);

        // 先做变更行采样压缩
        var sampled = SampleChangedHunks(diff);
        var truncated = !string.Equals(sampled, diff, StringComparison.Ordinal);

        if (sampled.Length <= maxChars)
            return (sampled, truncated);

        // 硬截断，保留头尾
        var headLen = (int)(maxChars * 0.7);
        var tailLen = maxChars - headLen - 80;
        if (tailLen < 0)
        {
            return (sampled[..maxChars] + "\n…(truncated)…", true);
        }

        var sb = new StringBuilder(maxChars + 32);
        sb.Append(sampled.AsSpan(0, headLen));
        sb.AppendLine();
        sb.AppendLine("…(diff truncated for token protection)…");
        sb.Append(sampled.AsSpan(sampled.Length - tailLen));
        return (sb.ToString(), true);
    }

    private static string SampleChangedHunks(string diff)
    {
        var lines = diff.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length <= 200)
            return diff;

        // 标记变更行（+/- 且非文件头）
        var interesting = new bool[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("diff --git", StringComparison.Ordinal) ||
                line.StartsWith("index ", StringComparison.Ordinal) ||
                line.StartsWith("--- ", StringComparison.Ordinal) ||
                line.StartsWith("+++ ", StringComparison.Ordinal) ||
                line.StartsWith("@@", StringComparison.Ordinal))
            {
                interesting[i] = true;
                continue;
            }

            if ((line.StartsWith('+') || line.StartsWith('-')) &&
                !line.StartsWith("+++", StringComparison.Ordinal) &&
                !line.StartsWith("---", StringComparison.Ordinal))
            {
                interesting[i] = true;
            }
        }

        var keep = new bool[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            if (!interesting[i])
                continue;

            var start = Math.Max(0, i - ContextLines);
            var end = Math.Min(lines.Length - 1, i + ContextLines);
            for (var j = start; j <= end; j++)
                keep[j] = true;
        }

        var sb = new StringBuilder(diff.Length / 2);
        var lastKept = -2;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!keep[i])
                continue;

            if (lastKept >= 0 && i - lastKept > 1)
                sb.AppendLine("…");

            sb.AppendLine(lines[i]);
            lastKept = i;
        }

        return sb.ToString().TrimEnd();
    }
}
