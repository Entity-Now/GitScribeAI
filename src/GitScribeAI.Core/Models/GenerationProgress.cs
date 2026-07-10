namespace GitScribeAI.Core.Models;

/// <summary>
/// 生成过程进度回调载荷。
/// </summary>
public sealed class GenerationProgress
{
    public required string Phase { get; init; }
    public required string Message { get; init; }
    public int Current { get; init; }
    public int Total { get; init; }
    public double Percent => Total <= 0 ? 0 : Math.Clamp(100.0 * Current / Total, 0, 100);
}
