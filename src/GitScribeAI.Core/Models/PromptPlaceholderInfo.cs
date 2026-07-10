namespace GitScribeAI.Core.Models;

/// <summary>
/// Prompt 模板占位符说明，供设置页展示。
/// </summary>
public sealed class PromptPlaceholderInfo
{
    public required string Token { get; init; }
    public required string Description { get; init; }
    public required string Scope { get; init; }
}
