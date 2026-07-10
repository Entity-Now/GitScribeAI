using GitScribeAI.Core.Models;

namespace GitScribeAI.Core.Abstractions;

/// <summary>
/// 扫描仓库结构 / 文档 / 改动范围，提炼项目上下文。
/// </summary>
public interface IProjectContextService
{
    Task<ProjectContext> AnalyzeAsync(
        ProjectScanRequest request,
        IProgress<GenerationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
