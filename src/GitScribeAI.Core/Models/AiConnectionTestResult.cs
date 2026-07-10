namespace GitScribeAI.Core.Models;

/// <summary>
/// AI 连通性测试结果。
/// </summary>
public sealed class AiConnectionTestResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? RequestUrl { get; init; }
    public int? HttpStatusCode { get; init; }
    public string? ReplyPreview { get; init; }
    public string? RawError { get; init; }
    public TimeSpan Elapsed { get; init; }

    public string DisplayText
    {
        get
        {
            var lines = new List<string>
            {
                Success ? "✅ AI 连通性测试成功" : "❌ AI 连通性测试失败",
                $"耗时: {Elapsed.TotalSeconds:F2}s"
            };
            if (!string.IsNullOrWhiteSpace(RequestUrl))
                lines.Add($"请求: {RequestUrl}");
            if (HttpStatusCode is { } code)
                lines.Add($"HTTP: {code}");
            if (!string.IsNullOrWhiteSpace(ReplyPreview))
                lines.Add($"回复: {ReplyPreview}");
            if (!string.IsNullOrWhiteSpace(Message))
                lines.Add(Message);
            if (!string.IsNullOrWhiteSpace(RawError))
                lines.Add($"详情: {RawError}");
            return string.Join(Environment.NewLine, lines);
        }
    }
}
