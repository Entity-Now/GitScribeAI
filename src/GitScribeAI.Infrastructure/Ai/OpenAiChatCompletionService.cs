using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GitScribeAI.Core.Abstractions;
using GitScribeAI.Core.Models;

namespace GitScribeAI.Infrastructure.Ai;

/// <summary>
/// OpenAI 兼容 Chat Completions 客户端（支持自定义 BaseURL，可对接 DeepSeek / Ollama 等）。
/// </summary>
public sealed class OpenAiChatCompletionService : IChatCompletionService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISettingsService _settingsService;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public OpenAiChatCompletionService(
        IHttpClientFactory httpClientFactory,
        ISettingsService settingsService)
    {
        _httpClientFactory = httpClientFactory;
        _settingsService = settingsService;
    }

    public async Task<string> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken = default)
    {
        var settings = _settingsService.Load();
        var (content, _, _) = await SendChatAsync(settings, systemPrompt, userPrompt, cancellationToken)
            .ConfigureAwait(false);
        return content;
    }

    public async Task<AiConnectionTestResult> TestConnectionAsync(
        AppSettings? overrideSettings = null,
        CancellationToken cancellationToken = default)
    {
        var settings = overrideSettings ?? _settingsService.Load();
        var sw = Stopwatch.StartNew();
        string? requestUrl = null;

        try
        {
            if (string.IsNullOrWhiteSpace(settings.ApiBaseUrl))
            {
                return Fail(sw.Elapsed, "请先填写 API Base URL。", null, null, null);
            }

            requestUrl = BuildChatCompletionsUri(settings.ApiBaseUrl).ToString();

            // 探测用短超时：最多 30s 或用户超时
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var testTimeout = Math.Clamp(settings.RequestTimeoutSeconds, 10, 30);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(testTimeout));

            var (content, status, raw) = await SendChatAsync(
                settings,
                systemPrompt: "You are a connectivity probe. Reply with exactly one short word.",
                userPrompt: "ping — 请只回复：pong",
                timeoutCts.Token).ConfigureAwait(false);

            sw.Stop();
            return new AiConnectionTestResult
            {
                Success = true,
                Message = "模型已正常返回内容，AI 接入可用。",
                RequestUrl = requestUrl,
                HttpStatusCode = status,
                ReplyPreview = Truncate(content, 200),
                Elapsed = sw.Elapsed
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            return Fail(
                sw.Elapsed,
                $"请求超时（约 {Math.Clamp(settings.RequestTimeoutSeconds, 10, 30)}s）。请检查 Base URL 是否可达、是否需要代理，或增大超时。",
                requestUrl,
                null,
                null);
        }
        catch (HttpRequestException ex)
        {
            sw.Stop();
            return Fail(
                sw.Elapsed,
                "网络请求失败（DNS/连接/SSL/代理）。请确认 URL 可访问。",
                requestUrl,
                null,
                ex.Message);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return Fail(sw.Elapsed, ex.Message, requestUrl, null, ex.ToString());
        }
    }

    private async Task<(string Content, int StatusCode, string Raw)> SendChatAsync(
        AppSettings settings,
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(settings.ApiBaseUrl))
            throw new InvalidOperationException("请先在设置中配置 API Base URL。");

        var endpoint = BuildChatCompletionsUri(settings.ApiBaseUrl);
        var client = _httpClientFactory.CreateClient("OpenAI");
        // 每次请求使用独立 Timeout，避免改动共享状态
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(settings.RequestTimeoutSeconds, 15, 600));

        var body = new ChatCompletionRequest
        {
            Model = string.IsNullOrWhiteSpace(settings.Model) ? "gpt-4o-mini" : settings.Model.Trim(),
            Temperature = settings.Temperature,
            Messages =
            [
                new ChatMessage("system", systemPrompt),
                new ChatMessage("user", userPrompt)
            ]
        };

        var json = JsonSerializer.Serialize(body, JsonOptions);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // 本地 Ollama 等可不填 Key
        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", settings.ApiKey.Trim());
        }

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var raw = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var status = (int)response.StatusCode;

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"AI API 请求失败 HTTP {status} → {endpoint}\n{Truncate(raw, 800)}");
        }

        var content = ExtractContent(raw);
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new InvalidOperationException(
                $"AI 返回成功但无法解析 content。原始响应片段：\n{Truncate(raw, 500)}");
        }

        return (content, status, raw);
    }

    /// <summary>
    /// 规范化用户输入的 Base URL，最终得到 .../chat/completions。
    /// 兼容：带/不带 /v1、误粘贴完整 chat/completions、多余斜杠。
    /// </summary>
    internal static Uri BuildChatCompletionsUri(string baseUrl)
    {
        var url = baseUrl.Trim().TrimEnd('/');

        // 用户误填了完整 endpoint
        if (url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            return new Uri(url);

        // 去掉末尾重复的 /v1/v1
        while (url.EndsWith("/v1/v1", StringComparison.OrdinalIgnoreCase))
            url = url[..^3].TrimEnd('/');

        if (!Uri.TryCreate(url + "/", UriKind.Absolute, out var baseUri))
            throw new InvalidOperationException($"无效的 API Base URL：{baseUrl}");

        // 相对拼接 chat/completions
        return new Uri(baseUri, "chat/completions");
    }

    private static string ExtractContent(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
                return string.Empty;

            var msg = choices[0].GetProperty("message");
            if (msg.TryGetProperty("content", out var contentEl))
            {
                if (contentEl.ValueKind == JsonValueKind.String)
                    return contentEl.GetString()?.Trim() ?? string.Empty;

                // 部分模型 content 为数组分段
                if (contentEl.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (var part in contentEl.EnumerateArray())
                    {
                        if (part.ValueKind == JsonValueKind.String)
                            sb.Append(part.GetString());
                        else if (part.TryGetProperty("text", out var t))
                            sb.Append(t.GetString());
                    }
                    return sb.ToString().Trim();
                }
            }
        }
        catch
        {
            // fallthrough
        }

        return string.Empty;
    }

    private static AiConnectionTestResult Fail(
        TimeSpan elapsed,
        string message,
        string? requestUrl,
        int? status,
        string? rawError) => new()
    {
        Success = false,
        Message = message,
        RequestUrl = requestUrl,
        HttpStatusCode = status,
        RawError = rawError is null ? null : Truncate(rawError, 600),
        Elapsed = elapsed
    };

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";

    private sealed class ChatCompletionRequest
    {
        public required string Model { get; init; }
        public required List<ChatMessage> Messages { get; init; }
        public double Temperature { get; init; }
    }

    private sealed class ChatMessage
    {
        public ChatMessage(string role, string content)
        {
            Role = role;
            Content = content;
        }

        public string Role { get; }
        public string Content { get; }
    }
}
