namespace GitScribeAI.Core.Models;

/// <summary>
/// 项目上下文扫描请求：结构材料 + 本次版本改动范围。
/// </summary>
public sealed class ProjectScanRequest
{
    public required string RepositoryPath { get; init; }

    /// <summary>收集证据的总字符预算。</summary>
    public int EvidenceMaxChars { get; init; } = 12_000;

    /// <summary>当前要生成的版本号。</summary>
    public string? VersionLabel { get; init; }

    /// <summary>范围起点（上一次版本/commit，不含）。</summary>
    public string? SinceRef { get; init; }

    /// <summary>范围终点（本次终点）。</summary>
    public string? UntilRef { get; init; }

    /// <summary>本次范围内的 commit 标题列表（可选，由编排器传入）。</summary>
    public IReadOnlyList<string>? CurrentCommitSubjects { get; init; }

    /// <summary>是否强制重新扫描（忽略静态项目画像缓存）。</summary>
    public bool ForceRefresh { get; init; }
}
