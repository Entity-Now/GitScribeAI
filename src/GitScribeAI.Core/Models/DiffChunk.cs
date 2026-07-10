namespace GitScribeAI.Core.Models;

/// <summary>
/// 单条 commit diff 的一个分片。
/// </summary>
public sealed class DiffChunk
{
    public required int Index { get; init; }
    public required int Total { get; init; }
    public required string Label { get; init; }
    public required string Content { get; init; }
}
