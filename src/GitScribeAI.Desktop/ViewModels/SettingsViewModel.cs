using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitScribeAI.Core.Abstractions;
using GitScribeAI.Core.Models;
using GitScribeAI.Core.Prompts;

namespace GitScribeAI.Desktop.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;
    private readonly IChatCompletionService _chatService;
    private Action? _closeAction;

    public SettingsViewModel(
        ISettingsService settingsService,
        IChatCompletionService chatService)
    {
        _settingsService = settingsService;
        _chatService = chatService;
        LoadFromSettings(_settingsService.Load());

        foreach (var p in PromptTemplates.AllPlaceholders)
            Placeholders.Add(p);
    }

    /// <summary>设计器预览用。</summary>
    public SettingsViewModel()
    {
        _settingsService = null!;
        _chatService = null!;
        foreach (var p in PromptTemplates.AllPlaceholders)
            Placeholders.Add(p);
    }

    public void AttachClose(Action close) => _closeAction = close;

    public ObservableCollection<PromptPlaceholderInfo> Placeholders { get; } = [];

    public string ConfigFilePath => _settingsService?.FilePath ?? string.Empty;

    // ── AI ──────────────────────────────────────────────────────
    [ObservableProperty]
    private string _apiBaseUrl = "https://api.openai.com/v1";

    [ObservableProperty]
    private string _apiKey = string.Empty;

    [ObservableProperty]
    private string _model = "gpt-4o-mini";

    [ObservableProperty]
    private int _maxConcurrency = 3;

    [ObservableProperty]
    private int _maxDiffChars = 12_000;

    [ObservableProperty]
    private int _defaultMaxCommits = 50;

    [ObservableProperty]
    private int _requestTimeoutSeconds = 120;

    [ObservableProperty]
    private double _temperature = 0.3;

    /// <summary>zh 或 en。</summary>
    [ObservableProperty]
    private string _outputLanguageCode = "zh";

    public IReadOnlyList<LanguageOption> LanguageOptions { get; } =
    [
        new("zh", "中文 (Chinese)"),
        new("en", "English")
    ];

    public LanguageOption? SelectedLanguage
    {
        get => LanguageOptions.FirstOrDefault(x => x.Code == OutputLanguageCode) ?? LanguageOptions[0];
        set
        {
            if (value is null) return;
            OutputLanguageCode = value.Code;
            OnPropertyChanged();
        }
    }

    // ── 小模型 / 分片 / 项目上下文 ───────────────────────────────
    [ObservableProperty]
    private bool _enableDiffChunking = true;

    [ObservableProperty]
    private int _diffChunkSizeChars = 3_200;

    [ObservableProperty]
    private int _maxDiffChunksPerCommit = 6;

    [ObservableProperty]
    private bool _enableProjectContextScan = true;

    [ObservableProperty]
    private int _projectEvidenceMaxChars = 12_000;

    // ── Prompts ─────────────────────────────────────────────────
    [ObservableProperty]
    private string _stage1System = PromptTemplates.DefaultStage1System;

    [ObservableProperty]
    private string _stage1UserTemplate = PromptTemplates.DefaultStage1UserTemplate;

    [ObservableProperty]
    private string _stage2System = PromptTemplates.DefaultStage2System;

    [ObservableProperty]
    private string _stage2UserTemplate = PromptTemplates.DefaultStage2UserTemplate;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private string _testResultText = string.Empty;

    [ObservableProperty]
    private bool _isTesting;

    [ObservableProperty]
    private int _selectedTabIndex;

    public bool CanEdit => !IsTesting;

    partial void OnIsTestingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEdit));
        TestAiCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
    }

    private void LoadFromSettings(AppSettings s)
    {
        ApiBaseUrl = s.ApiBaseUrl;
        ApiKey = s.ApiKey;
        Model = s.Model;
        MaxConcurrency = s.MaxConcurrency;
        MaxDiffChars = s.MaxDiffChars;
        DefaultMaxCommits = s.DefaultMaxCommits;
        RequestTimeoutSeconds = s.RequestTimeoutSeconds;
        Temperature = s.Temperature;
        OutputLanguageCode = string.IsNullOrWhiteSpace(s.OutputLanguage) ? "zh" : s.OutputLanguage;
        OnPropertyChanged(nameof(SelectedLanguage));
        EnableDiffChunking = s.EnableDiffChunking;
        DiffChunkSizeChars = s.DiffChunkSizeChars;
        MaxDiffChunksPerCommit = s.MaxDiffChunksPerCommit;
        EnableProjectContextScan = s.EnableProjectContextScan;
        ProjectEvidenceMaxChars = s.ProjectEvidenceMaxChars;

        var p = s.Prompts ?? new PromptSettings();
        Stage1System = p.Stage1System;
        Stage1UserTemplate = p.Stage1UserTemplate;
        Stage2System = p.Stage2System;
        Stage2UserTemplate = p.Stage2UserTemplate;
    }

    private AppSettings BuildSettingsFromUi(string? lastRepoPath = null) => new()
    {
        ApiBaseUrl = ApiBaseUrl.Trim(),
        ApiKey = ApiKey,
        Model = Model.Trim(),
        MaxConcurrency = Math.Clamp(MaxConcurrency, 1, 8),
        MaxDiffChars = Math.Clamp(MaxDiffChars, 1000, 200_000),
        DefaultMaxCommits = Math.Clamp(DefaultMaxCommits, 1, 500),
        LastRepositoryPath = lastRepoPath ?? _settingsService.Load().LastRepositoryPath,
        RequestTimeoutSeconds = Math.Clamp(RequestTimeoutSeconds, 15, 600),
        Temperature = Math.Clamp(Temperature, 0, 2),
        OutputLanguage = string.IsNullOrWhiteSpace(OutputLanguageCode) ? "zh" : OutputLanguageCode.Trim().ToLowerInvariant(),
        EnableDiffChunking = EnableDiffChunking,
        DiffChunkSizeChars = Math.Clamp(DiffChunkSizeChars, 800, 20_000),
        MaxDiffChunksPerCommit = Math.Clamp(MaxDiffChunksPerCommit, 1, 20),
        EnableProjectContextScan = EnableProjectContextScan,
        ProjectEvidenceMaxChars = Math.Clamp(ProjectEvidenceMaxChars, 1000, 30_000),
        Prompts = new PromptSettings
        {
            Stage1System = Stage1System,
            Stage1UserTemplate = Stage1UserTemplate,
            Stage2System = Stage2System,
            Stage2UserTemplate = Stage2UserTemplate
        }
    };

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task SaveAsync()
    {
        try
        {
            var settings = BuildSettingsFromUi();
            await _settingsService.SaveAsync(settings).ConfigureAwait(true);
            StatusMessage = $"已保存到 {ConfigFilePath}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存失败：{ex.Message}";
        }
    }

    /// <summary>
    /// 用当前表单中的配置发一条探测消息，不强制先点保存。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task TestAiAsync()
    {
        IsTesting = true;
        TestResultText = "正在发送探测请求（ping → pong）…";
        StatusMessage = "AI 连通性测试中…";

        try
        {
            // 用表单当前值测试（未保存也可测）
            var probe = BuildSettingsFromUi();
            // 测试时用较短超时，避免长时间卡住
            if (probe.RequestTimeoutSeconds > 30)
                probe.RequestTimeoutSeconds = 30;

            var result = await _chatService.TestConnectionAsync(probe).ConfigureAwait(true);
            TestResultText = result.DisplayText;
            StatusMessage = result.Success
                ? $"测试成功（{result.Elapsed.TotalSeconds:F1}s）"
                : $"测试失败（{result.Elapsed.TotalSeconds:F1}s）";
        }
        catch (Exception ex)
        {
            TestResultText = $"❌ 测试异常\n{ex.Message}";
            StatusMessage = "测试异常";
        }
        finally
        {
            IsTesting = false;
        }
    }

    private bool CanTest() => !IsTesting;

    [RelayCommand]
    private void ResetPrompts()
    {
        Stage1System = PromptTemplates.DefaultStage1System;
        Stage1UserTemplate = PromptTemplates.DefaultStage1UserTemplate;
        Stage2System = PromptTemplates.DefaultStage2System;
        Stage2UserTemplate = PromptTemplates.DefaultStage2UserTemplate;
        StatusMessage = "Prompt 已恢复为系统默认（尚未保存，请点「保存」写入配置文件）。";
    }

    [RelayCommand]
    private void Reload()
    {
        LoadFromSettings(_settingsService.Reload());
        StatusMessage = "已从磁盘重新加载配置。";
    }

    [RelayCommand]
    private void Close() => _closeAction?.Invoke();
}

public sealed record LanguageOption(string Code, string DisplayName);
