namespace GitScribeAI.Core.Models;

/// <summary>
/// 最终生成结果。
/// </summary>
public sealed class ReleaseNotesResult
{
    public required string Markdown { get; init; }
    public required IReadOnlyList<CommitSummary> CommitSummaries { get; init; }
    public required IReadOnlyList<GitCommitInfo> Commits { get; init; }
    public TimeSpan Elapsed { get; init; }
    public ProjectContext? ProjectContext { get; init; }
}
