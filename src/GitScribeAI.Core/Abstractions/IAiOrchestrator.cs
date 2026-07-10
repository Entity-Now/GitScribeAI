using GitScribeAI.Core.Models;

namespace GitScribeAI.Core.Abstractions;

/// <summary>
/// 双层 AI 调度：阶段一并行提炼 → 阶段二全局聚合。
/// </summary>
public interface IAiOrchestrator
{
    Task<ReleaseNotesResult> GenerateReleaseNotesAsync(
        ReleaseNotesRequest request,
        IProgress<GenerationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
