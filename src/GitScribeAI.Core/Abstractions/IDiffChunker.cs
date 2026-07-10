using GitScribeAI.Core.Models;

namespace GitScribeAI.Core.Abstractions;

/// <summary>
/// 将超长 Diff 拆成适合小模型上下文的分片。
/// </summary>
public interface IDiffChunker
{
    /// <summary>
    /// 按文件边界优先拆分，必要时再按字符切块。
    /// </summary>
    IReadOnlyList<DiffChunk> Split(string diff, int chunkSizeChars, int maxChunks);
}
