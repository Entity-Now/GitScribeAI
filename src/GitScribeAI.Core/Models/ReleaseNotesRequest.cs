namespace GitScribeAI.Core.Models;

/// <summary>
/// 一键生成 Release Notes 的请求参数。
/// </summary>
public sealed class ReleaseNotesRequest
{
    /// <summary>本地 Git 仓库根目录。</summary>
    public required string RepositoryPath { get; init; }

    /// <summary>版本号标签，写入最终 Release Notes 标题，如 v1.2.0。</summary>
    public string VersionLabel { get; init; } = "Unreleased";

    /// <summary>起始引用（commit / tag），为空表示不限制。</summary>
    public string? SinceRef { get; init; }

    /// <summary>结束引用（commit / tag），为空表示 HEAD。</summary>
    public string? UntilRef { get; init; }

    /// <summary>最多分析的 commit 数量（防过载）。</summary>
    public int MaxCommits { get; init; } = 50;

    /// <summary>是否排除 merge commit。</summary>
    public bool ExcludeMerges { get; init; } = true;

    /// <summary>拉取 diff 时的总字符上限（分片开启时 = chunkSize × maxChunks）。</summary>
    public int MaxDiffChars { get; init; } = 12_000;

    /// <summary>阶段一并发上限。</summary>
    public int MaxConcurrency { get; init; } = 3;

    public bool EnableDiffChunking { get; init; } = true;
    public int DiffChunkSizeChars { get; init; } = 3_200;
    public int MaxDiffChunksPerCommit { get; init; } = 6;

    public bool EnableProjectContextScan { get; init; } = true;
}
