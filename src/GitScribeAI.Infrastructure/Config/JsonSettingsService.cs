using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GitScribeAI.Core.Abstractions;
using GitScribeAI.Core.Models;
using GitScribeAI.Core.Prompts;

namespace GitScribeAI.Infrastructure.Config;

/// <summary>
/// 将配置持久化为用户目录下的 appsettings.json；API Key 使用 AES-GCM 加密。
/// </summary>
public sealed class JsonSettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly object _lock = new();
    private AppSettings? _cache;

    public string FilePath { get; }

    public JsonSettingsService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GitScribeAI");
        Directory.CreateDirectory(dir);
        FilePath = Path.Combine(dir, "appsettings.json");

        // 迁移旧版 settings.json（若存在且新文件不存在）
        var legacy = Path.Combine(dir, "settings.json");
        if (!File.Exists(FilePath) && File.Exists(legacy))
        {
            try { File.Copy(legacy, FilePath); } catch { /* ignore */ }
        }
    }

    public AppSettings Load()
    {
        lock (_lock)
        {
            if (_cache is not null)
                return Clone(_cache);

            _cache = ReadFromDisk();
            return Clone(_cache);
        }
    }

    public AppSettings Reload()
    {
        lock (_lock)
        {
            _cache = ReadFromDisk();
            return Clone(_cache);
        }
    }

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_lock)
        {
            _cache = Clone(settings);
            var dto = ToDto(_cache);
            var json = JsonSerializer.Serialize(dto, JsonOptions);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json, Encoding.UTF8);
            File.Move(tmp, FilePath, overwrite: true);
        }

        return Task.CompletedTask;
    }

    private AppSettings ReadFromDisk()
    {
        if (!File.Exists(FilePath))
            return CreateDefault();

        try
        {
            var json = File.ReadAllText(FilePath, Encoding.UTF8);
            var dto = JsonSerializer.Deserialize<AppSettingsDto>(json, JsonOptions);
            return dto is null ? CreateDefault() : FromDto(dto);
        }
        catch
        {
            return CreateDefault();
        }
    }

    private static AppSettings CreateDefault() => new()
    {
        Prompts = new PromptSettings()
    };

    private static AppSettings Clone(AppSettings s) => new()
    {
        ApiBaseUrl = s.ApiBaseUrl,
        ApiKey = s.ApiKey,
        Model = s.Model,
        MaxConcurrency = s.MaxConcurrency,
        MaxDiffChars = s.MaxDiffChars,
        DefaultMaxCommits = s.DefaultMaxCommits,
        LastRepositoryPath = s.LastRepositoryPath,
        RequestTimeoutSeconds = s.RequestTimeoutSeconds,
        Temperature = s.Temperature,
        OutputLanguage = string.IsNullOrWhiteSpace(s.OutputLanguage) ? "zh" : s.OutputLanguage,
        EnableDiffChunking = s.EnableDiffChunking,
        DiffChunkSizeChars = s.DiffChunkSizeChars,
        MaxDiffChunksPerCommit = s.MaxDiffChunksPerCommit,
        EnableProjectContextScan = s.EnableProjectContextScan,
        ProjectEvidenceMaxChars = s.ProjectEvidenceMaxChars,
        Prompts = s.Prompts?.Clone() ?? new PromptSettings()
    };

    private static AppSettingsDto ToDto(AppSettings s) => new()
    {
        Ai = new AiSection
        {
            ApiBaseUrl = s.ApiBaseUrl,
            EncryptedApiKey = string.IsNullOrEmpty(s.ApiKey) ? string.Empty : Encrypt(s.ApiKey),
            Model = s.Model,
            MaxConcurrency = s.MaxConcurrency,
            MaxDiffChars = s.MaxDiffChars,
            RequestTimeoutSeconds = s.RequestTimeoutSeconds,
            Temperature = s.Temperature,
            EnableDiffChunking = s.EnableDiffChunking,
            DiffChunkSizeChars = s.DiffChunkSizeChars,
            MaxDiffChunksPerCommit = s.MaxDiffChunksPerCommit,
            OutputLanguage = string.IsNullOrWhiteSpace(s.OutputLanguage) ? "zh" : s.OutputLanguage
        },
        Git = new GitSection
        {
            DefaultMaxCommits = s.DefaultMaxCommits,
            LastRepositoryPath = s.LastRepositoryPath
        },
        Analysis = new AnalysisSection
        {
            EnableProjectContextScan = s.EnableProjectContextScan,
            ProjectEvidenceMaxChars = s.ProjectEvidenceMaxChars
        },
        Prompts = new PromptsSection
        {
            Stage1System = s.Prompts.Stage1System,
            Stage1UserTemplate = s.Prompts.Stage1UserTemplate,
            Stage2System = s.Prompts.Stage2System,
            Stage2UserTemplate = s.Prompts.Stage2UserTemplate
        }
    };

    private static AppSettings FromDto(AppSettingsDto d)
    {
        // 兼容旧扁平结构（无 ai/git 分组）
        if (d.Ai is null && !string.IsNullOrEmpty(d.EncryptedApiKeyLegacy))
        {
            return new AppSettings
            {
                ApiBaseUrl = string.IsNullOrWhiteSpace(d.ApiBaseUrlLegacy) ? "https://api.openai.com/v1" : d.ApiBaseUrlLegacy!,
                ApiKey = Decrypt(d.EncryptedApiKeyLegacy!),
                Model = string.IsNullOrWhiteSpace(d.ModelLegacy) ? "gpt-4o-mini" : d.ModelLegacy!,
                MaxConcurrency = d.MaxConcurrencyLegacy is > 0 ? d.MaxConcurrencyLegacy.Value : 3,
                MaxDiffChars = d.MaxDiffCharsLegacy is > 0 ? d.MaxDiffCharsLegacy.Value : 12_000,
                DefaultMaxCommits = d.DefaultMaxCommitsLegacy is > 0 ? d.DefaultMaxCommitsLegacy.Value : 50,
                LastRepositoryPath = d.LastRepositoryPathLegacy ?? string.Empty,
                RequestTimeoutSeconds = d.RequestTimeoutSecondsLegacy is > 0 ? d.RequestTimeoutSecondsLegacy.Value : 120,
                Temperature = d.TemperatureLegacy ?? 0.3,
                Prompts = new PromptSettings()
            };
        }

        var ai = d.Ai ?? new AiSection();
        var git = d.Git ?? new GitSection();
        var analysis = d.Analysis ?? new AnalysisSection();
        var prompts = d.Prompts ?? new PromptsSection();

        return new AppSettings
        {
            ApiBaseUrl = string.IsNullOrWhiteSpace(ai.ApiBaseUrl) ? "https://api.openai.com/v1" : ai.ApiBaseUrl,
            ApiKey = string.IsNullOrEmpty(ai.EncryptedApiKey) ? string.Empty : Decrypt(ai.EncryptedApiKey),
            Model = string.IsNullOrWhiteSpace(ai.Model) ? "gpt-4o-mini" : ai.Model,
            MaxConcurrency = ai.MaxConcurrency <= 0 ? 2 : ai.MaxConcurrency,
            MaxDiffChars = ai.MaxDiffChars <= 0 ? 8_000 : ai.MaxDiffChars,
            DefaultMaxCommits = git.DefaultMaxCommits <= 0 ? 50 : git.DefaultMaxCommits,
            LastRepositoryPath = git.LastRepositoryPath ?? string.Empty,
            RequestTimeoutSeconds = ai.RequestTimeoutSeconds <= 0 ? 120 : ai.RequestTimeoutSeconds,
            Temperature = ai.Temperature,
            OutputLanguage = string.IsNullOrWhiteSpace(ai.OutputLanguage) ? "zh" : ai.OutputLanguage,
            EnableDiffChunking = ai.EnableDiffChunking,
            DiffChunkSizeChars = ai.DiffChunkSizeChars <= 0 ? 3_200 : ai.DiffChunkSizeChars,
            MaxDiffChunksPerCommit = ai.MaxDiffChunksPerCommit <= 0 ? 6 : ai.MaxDiffChunksPerCommit,
            EnableProjectContextScan = analysis.EnableProjectContextScan,
            ProjectEvidenceMaxChars = analysis.ProjectEvidenceMaxChars <= 0 ? 12_000 : analysis.ProjectEvidenceMaxChars,
            Prompts = new PromptSettings
            {
                Stage1System = string.IsNullOrWhiteSpace(prompts.Stage1System)
                    ? PromptTemplates.DefaultStage1System
                    : prompts.Stage1System,
                Stage1UserTemplate = string.IsNullOrWhiteSpace(prompts.Stage1UserTemplate)
                    ? PromptTemplates.DefaultStage1UserTemplate
                    : prompts.Stage1UserTemplate,
                Stage2System = string.IsNullOrWhiteSpace(prompts.Stage2System)
                    ? PromptTemplates.DefaultStage2System
                    : prompts.Stage2System,
                Stage2UserTemplate = string.IsNullOrWhiteSpace(prompts.Stage2UserTemplate)
                    ? PromptTemplates.DefaultStage2UserTemplate
                    : prompts.Stage2UserTemplate
            }
        };
    }

    private static string Encrypt(string plain)
    {
        var key = DeriveKey();
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plainBytes = Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[16];

        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plainBytes, cipher, tag);

        var payload = new byte[nonce.Length + tag.Length + cipher.Length];
        Buffer.BlockCopy(nonce, 0, payload, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, payload, nonce.Length, tag.Length);
        Buffer.BlockCopy(cipher, 0, payload, nonce.Length + tag.Length, cipher.Length);
        return Convert.ToBase64String(payload);
    }

    private static string Decrypt(string encoded)
    {
        try
        {
            var payload = Convert.FromBase64String(encoded);
            if (payload.Length < 12 + 16)
                return string.Empty;

            var nonce = payload.AsSpan(0, 12);
            var tag = payload.AsSpan(12, 16);
            var cipher = payload.AsSpan(28);
            var plain = new byte[cipher.Length];

            using var aes = new AesGcm(DeriveKey(), 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static byte[] DeriveKey()
    {
        var material = string.Join('|',
            Environment.MachineName,
            Environment.UserName,
            "GitScribeAI.v1.SecretPepper");
        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    // ── DTO 与 appsettings.json 结构对齐 ──────────────────────────

    private sealed class AppSettingsDto
    {
        public AiSection? Ai { get; set; }
        public GitSection? Git { get; set; }
        public AnalysisSection? Analysis { get; set; }
        public PromptsSection? Prompts { get; set; }

        // 旧版扁平字段兼容
        [JsonPropertyName("apiBaseUrl")]
        public string? ApiBaseUrlLegacy { get; set; }

        [JsonPropertyName("encryptedApiKey")]
        public string? EncryptedApiKeyLegacy { get; set; }

        [JsonPropertyName("model")]
        public string? ModelLegacy { get; set; }

        [JsonPropertyName("maxConcurrency")]
        public int? MaxConcurrencyLegacy { get; set; }

        [JsonPropertyName("maxDiffChars")]
        public int? MaxDiffCharsLegacy { get; set; }

        [JsonPropertyName("defaultMaxCommits")]
        public int? DefaultMaxCommitsLegacy { get; set; }

        [JsonPropertyName("lastRepositoryPath")]
        public string? LastRepositoryPathLegacy { get; set; }

        [JsonPropertyName("requestTimeoutSeconds")]
        public int? RequestTimeoutSecondsLegacy { get; set; }

        [JsonPropertyName("temperature")]
        public double? TemperatureLegacy { get; set; }
    }

    private sealed class AiSection
    {
        public string ApiBaseUrl { get; set; } = "https://api.openai.com/v1";
        public string EncryptedApiKey { get; set; } = string.Empty;
        public string Model { get; set; } = "gpt-4o-mini";
        public int MaxConcurrency { get; set; } = 2;
        public int MaxDiffChars { get; set; } = 8_000;
        public int RequestTimeoutSeconds { get; set; } = 120;
        public double Temperature { get; set; } = 0.3;
        public bool EnableDiffChunking { get; set; } = true;
        public int DiffChunkSizeChars { get; set; } = 3_200;
        public int MaxDiffChunksPerCommit { get; set; } = 6;
        public string OutputLanguage { get; set; } = "zh";
    }

    private sealed class GitSection
    {
        public int DefaultMaxCommits { get; set; } = 50;
        public string LastRepositoryPath { get; set; } = string.Empty;
    }

    private sealed class AnalysisSection
    {
        public bool EnableProjectContextScan { get; set; } = true;
        public int ProjectEvidenceMaxChars { get; set; } = 12_000;
    }

    private sealed class PromptsSection
    {
        public string Stage1System { get; set; } = string.Empty;
        public string Stage1UserTemplate { get; set; } = string.Empty;
        public string Stage2System { get; set; } = string.Empty;
        public string Stage2UserTemplate { get; set; } = string.Empty;
    }
}
