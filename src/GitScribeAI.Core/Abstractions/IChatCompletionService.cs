using GitScribeAI.Core.Models;

namespace GitScribeAI.Core.Abstractions;

/// <summary>
/// OpenAI 兼容的 Chat Completion 抽象，可横向扩展 DeepSeek / Azure / Ollama。
/// </summary>
public interface IChatCompletionService
{
    Task<string> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 使用指定配置（或当前已保存配置）发送一条探测消息，验证 AI 是否可回复。
    /// </summary>
    /// <param name="overrideSettings">非空时优先使用该配置（便于设置页「未保存先测」）。</param>
    Task<AiConnectionTestResult> TestConnectionAsync(
        AppSettings? overrideSettings = null,
        CancellationToken cancellationToken = default);
}
