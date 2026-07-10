namespace GitScribeAI.Core.Models;

/// <summary>
/// 单条 Git Commit 的结构化信息。
/// </summary>
public sealed class GitCommitInfo
{
    public required string Hash { get; init; }
    public required string ShortHash { get; init; }
    public required string AuthorName { get; init; }
    public required string AuthorEmail { get; init; }
    public required DateTimeOffset AuthoredAt { get; init; }
    public required string Subject { get; init; }
    public string Body { get; init; } = string.Empty;

    /// <summary>
    /// 该 commit 相对父提交的完整 diff 文本（可能已被截断）。
    /// </summary>
    public string Diff { get; set; } = string.Empty;

    public bool DiffTruncated { get; set; }
}
