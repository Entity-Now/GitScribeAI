namespace GitScribeAI.Core.Models;

/// <summary>
/// 用户可持久化的应用配置（对应 appsettings.json）。
/// </summary>
public sealed class AppSettings
{
    /// <summary>OpenAI 兼容 API 的 Base URL，例如 https://api.openai.com/v1</summary>
    public string ApiBaseUrl { get; set; } = "https://api.openai.com/v1";

    /// <summary>API Key（内存中为明文；持久化时加密）。</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>模型名称，如 gpt-4o-mini / deepseek-chat / 本地 2B 模型名</summary>
    public string Model { get; set; } = "gpt-4o-mini";

    /// <summary>阶段一并发请求数（小模型建议 1）。</summary>
    public int MaxConcurrency { get; set; } = 2;

    /// <summary>未开启分片时，单条 Diff 最大字符数。</summary>
    public int MaxDiffChars { get; set; } = 8_000;

    /// <summary>默认最多分析 commit 数。</summary>
    public int DefaultMaxCommits { get; set; } = 50;

    /// <summary>上次打开的仓库路径。</summary>
    public string LastRepositoryPath { get; set; } = string.Empty;

    /// <summary>请求超时（秒）。</summary>
    public int RequestTimeoutSeconds { get; set; } = 120;

    /// <summary>温度参数。</summary>
    public double Temperature { get; set; } = 0.3;

    /// <summary>输出语言：zh=中文，en=English。</summary>
    public string OutputLanguage { get; set; } = "zh";

    public OutputLanguage GetOutputLanguage() => OutputLanguageExtensions.FromCode(OutputLanguage);

    // ── 小模型 / 大 Diff 分片 ──────────────────────────────────

    /// <summary>是否对超长 Diff 分片：多次分析再汇总为单条 commit 摘要。</summary>
    public bool EnableDiffChunking { get; set; } = true;

    /// <summary>每个分片的目标最大字符数（2B 模型建议 2500–4000）。</summary>
    public int DiffChunkSizeChars { get; set; } = 3_200;

    /// <summary>单条 commit 最多分片数（防止无限请求）。</summary>
    public int MaxDiffChunksPerCommit { get; set; } = 6;

    // ── 项目上下文扫描 ─────────────────────────────────────────

    /// <summary>生成前是否扫描项目并让 AI 提炼项目上下文。</summary>
    public bool EnableProjectContextScan { get; set; } = true;

    /// <summary>收集目录树/文档/清单等证据的最大字符数（建议 ≥12000）。</summary>
    public int ProjectEvidenceMaxChars { get; set; } = 12_000;

    /// <summary>可编辑的 Prompt 模板。</summary>
    public PromptSettings Prompts { get; set; } = new();
}
