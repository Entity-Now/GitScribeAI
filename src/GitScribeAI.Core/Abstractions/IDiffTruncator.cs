namespace GitScribeAI.Core.Abstractions;

/// <summary>
/// Diff 上下文防护：Token/字符超限时智能截断。
/// </summary>
public interface IDiffTruncator
{
    /// <summary>
    /// 将 diff 截断到 maxChars 以内，优先保留变更行及上下文。
    /// </summary>
    /// <returns>截断后的文本，以及是否发生了截断。</returns>
    (string Text, bool Truncated) Truncate(string diff, int maxChars);
}
