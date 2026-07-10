namespace GitScribeAI.Core.Models;

/// <summary>
/// 阶段一：单条 Commit 经 AI 提炼后的标准化摘要。
/// </summary>
public sealed class CommitSummary
{
    public required string CommitHash { get; init; }
    public required string ShortHash { get; init; }
    public required string OriginalSubject { get; init; }
    public required string Summary { get; init; }
    public string Category { get; init; } = "Other";
    public bool IsError { get; init; }
    public string? ErrorMessage { get; init; }
}
