using GitScribeAI.Core.Models;

namespace GitScribeAI.Core.Abstractions;

/// <summary>
/// 与本地 Git 仓库交互：提取 commit 历史、标签与 diff。
/// </summary>
public interface IGitService
{
    Task<bool> IsGitRepositoryAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// 轻量 commit 列表（不含 diff），供 Since/Until 可视化选择与项目上下文改动对比。
    /// </summary>
    Task<IReadOnlyList<GitCommitInfo>> ListCommitsAsync(
        string repositoryPath,
        int maxCount = 200,
        bool excludeMerges = true,
        string? sinceRef = null,
        string? untilRef = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取仓库标签（历史版本），按时间从新到旧。
    /// </summary>
    Task<IReadOnlyList<GitTagInfo>> ListTagsAsync(
        string repositoryPath,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 按请求参数读取 commit 列表（含 diff），用于 AI 分析。
    /// </summary>
    Task<IReadOnlyList<GitCommitInfo>> GetCommitsAsync(
        ReleaseNotesRequest request,
        IProgress<GenerationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
