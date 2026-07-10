using System.Collections.ObjectModel;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitScribeAI.Core.Abstractions;
using GitScribeAI.Core.Models;
using GitScribeAI.Desktop.Services;

namespace GitScribeAI.Desktop.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly IAiOrchestrator _orchestrator;
    private readonly IGitService _gitService;
    private readonly ISettingsService _settingsService;
    private readonly IFolderPickerService _folderPicker;
    private readonly IDialogService _dialogService;
    private CancellationTokenSource? _cts;

    public MainViewModel(
        IAiOrchestrator orchestrator,
        IGitService gitService,
        ISettingsService settingsService,
        IFolderPickerService folderPicker,
        IDialogService dialogService)
    {
        _orchestrator = orchestrator;
        _gitService = gitService;
        _settingsService = settingsService;
        _folderPicker = folderPicker;
        _dialogService = dialogService;

        // 哨兵项：不限制
        NoneCommitItem = new CommitListItemViewModel(null, isNone: true);
        CommitChoices.Add(NoneCommitItem);
        SelectedSinceCommit = NoneCommitItem;
        SelectedUntilCommit = NoneCommitItem;

        var settings = _settingsService.Load();
        RepositoryPath = settings.LastRepositoryPath;
        MaxCommits = settings.DefaultMaxCommits;
        CustomVersionLabel = "v1.0.0";
        UseCustomVersion = true;

        if (!string.IsNullOrWhiteSpace(RepositoryPath))
            _ = RefreshRepoMetadataAsync();
    }

    public MainViewModel()
    {
        _orchestrator = null!;
        _gitService = null!;
        _settingsService = null!;
        _folderPicker = null!;
        _dialogService = null!;
        NoneCommitItem = new CommitListItemViewModel(null, isNone: true);
        StatusMessage = "Design-time";
        CustomVersionLabel = "v1.0.0";
        UseCustomVersion = true;
    }

    public CommitListItemViewModel NoneCommitItem { get; }

    // ── 仓库 ────────────────────────────────────────────────────
    [ObservableProperty]
    private string _repositoryPath = string.Empty;

    [ObservableProperty]
    private int _maxCommits = 50;

    [ObservableProperty]
    private bool _excludeMerges = true;

    [ObservableProperty]
    private bool _isLoadingRepoMeta;

    // ── 版本标签（当前要生成的版本号）──────────────────────────
    /// <summary>true = 使用自定义版本号；false = 从历史 Tag 选择。</summary>
    [ObservableProperty]
    private bool _useCustomVersion = true;

    [ObservableProperty]
    private string _customVersionLabel = "v1.0.0";

    [ObservableProperty]
    private TagListItemViewModel? _selectedHistoryTag;

    public ObservableCollection<TagListItemViewModel> HistoryTags { get; } = [];

    /// <summary>最终写入 Release Notes 标题的版本字符串。</summary>
    public string EffectiveVersionLabel
    {
        get
        {
            if (UseCustomVersion)
                return string.IsNullOrWhiteSpace(CustomVersionLabel) ? "Unreleased" : CustomVersionLabel.Trim();

            return SelectedHistoryTag?.Name is { Length: > 0 } name ? name : "Unreleased";
        }
    }

    public bool IsHistoryTagMode
    {
        get => !UseCustomVersion;
        set
        {
            if (value)
                UseCustomVersion = false;
        }
    }

    // ── Since / Until 可视化选择 ────────────────────────────────
    public ObservableCollection<CommitListItemViewModel> CommitChoices { get; } = [];

    [ObservableProperty]
    private CommitListItemViewModel? _selectedSinceCommit;

    [ObservableProperty]
    private CommitListItemViewModel? _selectedUntilCommit;

    public string? SinceRef => SelectedSinceCommit?.RefValue;
    public string? UntilRef => SelectedUntilCommit?.RefValue;

    // ── 运行状态 ────────────────────────────────────────────────
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "就绪。选择 Git 仓库后可刷新提交/标签列表，再生成 Release Notes。";

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _releaseNotesMarkdown = string.Empty;

    [ObservableProperty]
    private string _projectContextText = string.Empty;

    public ObservableCollection<CommitSummaryItemViewModel> CommitItems { get; } = [];

    public bool CanInteract => !IsBusy && !IsLoadingRepoMeta;

    partial void OnIsBusyChanged(bool value) => NotifyInteractionChanged();
    partial void OnIsLoadingRepoMetaChanged(bool value) => NotifyInteractionChanged();

    partial void OnUseCustomVersionChanged(bool value)
    {
        OnPropertyChanged(nameof(IsHistoryTagMode));
        OnPropertyChanged(nameof(EffectiveVersionLabel));
    }

    partial void OnCustomVersionLabelChanged(string value) =>
        OnPropertyChanged(nameof(EffectiveVersionLabel));

    partial void OnSelectedHistoryTagChanged(TagListItemViewModel? value) =>
        OnPropertyChanged(nameof(EffectiveVersionLabel));

    private void NotifyInteractionChanged()
    {
        OnPropertyChanged(nameof(CanInteract));
        GenerateCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        BrowseFolderCommand.NotifyCanExecuteChanged();
        RefreshRepoCommand.NotifyCanExecuteChanged();
        OpenSettingsCommand.NotifyCanExecuteChanged();
        CopyResultCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private async Task BrowseFolderAsync()
    {
        var path = await _folderPicker.PickFolderAsync("选择 Git 仓库根目录").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
            return;

        RepositoryPath = path;
        await PersistLastRepoPathAsync().ConfigureAwait(true);
        await RefreshRepoMetadataAsync().ConfigureAwait(true);
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private async Task RefreshRepoAsync() => await RefreshRepoMetadataAsync().ConfigureAwait(true);

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private async Task OpenSettingsAsync()
    {
        await _dialogService.ShowSettingsAsync().ConfigureAwait(true);
        // 设置关闭后刷新默认 MaxCommits 等非敏感项
        var s = _settingsService.Reload();
        MaxCommits = s.DefaultMaxCommits;
        StatusMessage = "设置已更新（从 appsettings.json 重新加载）。";
    }

    private async Task RefreshRepoMetadataAsync()
    {
        if (string.IsNullOrWhiteSpace(RepositoryPath))
        {
            StatusMessage = "请先选择仓库路径。";
            return;
        }

        IsLoadingRepoMeta = true;
        StatusMessage = "正在加载提交历史与版本标签…";

        try
        {
            var isRepo = await _gitService.IsGitRepositoryAsync(RepositoryPath).ConfigureAwait(true);
            if (!isRepo)
            {
                StatusMessage = "所选路径不是有效的 Git 仓库。";
                CommitChoices.Clear();
                CommitChoices.Add(NoneCommitItem);
                SelectedSinceCommit = NoneCommitItem;
                SelectedUntilCommit = NoneCommitItem;
                HistoryTags.Clear();
                return;
            }

            var prevSince = SelectedSinceCommit?.Hash;
            var prevUntil = SelectedUntilCommit?.Hash;
            var prevTag = SelectedHistoryTag?.Name;

            var commitsTask = _gitService.ListCommitsAsync(
                RepositoryPath.Trim(),
                maxCount: 300,
                excludeMerges: ExcludeMerges);

            var tagsTask = _gitService.ListTagsAsync(RepositoryPath.Trim());

            await Task.WhenAll(commitsTask, tagsTask).ConfigureAwait(true);

            var commits = await commitsTask.ConfigureAwait(true);
            var tags = await tagsTask.ConfigureAwait(true);

            CommitChoices.Clear();
            CommitChoices.Add(NoneCommitItem);
            foreach (var c in commits)
                CommitChoices.Add(new CommitListItemViewModel(c));

            SelectedSinceCommit = FindCommit(prevSince) ?? NoneCommitItem;
            SelectedUntilCommit = FindCommit(prevUntil) ?? NoneCommitItem;

            HistoryTags.Clear();
            foreach (var t in tags)
                HistoryTags.Add(new TagListItemViewModel(t));

            if (prevTag is not null)
                SelectedHistoryTag = HistoryTags.FirstOrDefault(x => x.Name == prevTag);

            // 若没有选中历史标签且列表非空，默认选最新
            if (SelectedHistoryTag is null && HistoryTags.Count > 0 && !UseCustomVersion)
                SelectedHistoryTag = HistoryTags[0];

            StatusMessage = $"已加载 {commits.Count} 条提交、{tags.Count} 个历史版本标签。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"加载仓库信息失败：{ex.Message}";
        }
        finally
        {
            IsLoadingRepoMeta = false;
        }
    }

    private CommitListItemViewModel? FindCommit(string? hash)
    {
        if (string.IsNullOrEmpty(hash))
            return null;
        return CommitChoices.FirstOrDefault(c => !c.IsNone && c.Hash == hash);
    }

    [RelayCommand(CanExecute = nameof(CanGenerate))]
    private async Task GenerateAsync()
    {
        if (string.IsNullOrWhiteSpace(RepositoryPath))
        {
            StatusMessage = "请先选择仓库路径。";
            return;
        }

        // 确保 AI 设置最新
        _settingsService.Reload();
        var settings = _settingsService.Load();

        // 记住仓库路径
        settings.LastRepositoryPath = RepositoryPath.Trim();
        await _settingsService.SaveAsync(settings).ConfigureAwait(true);

        IsBusy = true;
        ProgressPercent = 0;
        ReleaseNotesMarkdown = string.Empty;
        CommitItems.Clear();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        try
        {
            var isRepo = await _gitService.IsGitRepositoryAsync(RepositoryPath, token).ConfigureAwait(true);
            if (!isRepo)
            {
                StatusMessage = "所选路径不是有效的 Git 仓库。";
                return;
            }

            // 若 Since 时间晚于 Until，按提交时间先交换（列表新→旧时容易选反）
            NormalizeSinceUntilByDate();

            var request = new ReleaseNotesRequest
            {
                RepositoryPath = RepositoryPath.Trim(),
                VersionLabel = EffectiveVersionLabel,
                SinceRef = SinceRef,
                UntilRef = UntilRef,
                MaxCommits = Math.Clamp(MaxCommits, 1, 500),
                ExcludeMerges = ExcludeMerges,
                MaxDiffChars = settings.MaxDiffChars,
                MaxConcurrency = settings.MaxConcurrency,
                EnableDiffChunking = settings.EnableDiffChunking,
                DiffChunkSizeChars = settings.DiffChunkSizeChars,
                MaxDiffChunksPerCommit = settings.MaxDiffChunksPerCommit,
                EnableProjectContextScan = settings.EnableProjectContextScan
            };

            var progress = new Progress<GenerationProgress>(p =>
            {
                ProgressPercent = p.Percent;
                StatusMessage = $"[{p.Phase}] {p.Message}";
            });

            ProjectContextText = string.Empty;
            StatusMessage = $"开始生成版本 {EffectiveVersionLabel} 的 Release Notes…";
            var result = await _orchestrator
                .GenerateReleaseNotesAsync(request, progress, token)
                .ConfigureAwait(true);

            ReleaseNotesMarkdown = result.Markdown;
            if (result.ProjectContext is { } ctx && !ctx.IsEmpty)
            {
                ProjectContextText = ctx.ToPromptBlock()
                                     + (ctx.UsedAi ? "\n(来源: AI 扫描)" : "\n(来源: 启发式)");
            }
            else
            {
                ProjectContextText = "（未生成项目上下文）";
            }

            foreach (var s in result.CommitSummaries)
            {
                CommitItems.Add(new CommitSummaryItemViewModel
                {
                    ShortHash = s.ShortHash,
                    Category = s.Category,
                    Summary = s.IsError ? $"(失败) {s.OriginalSubject}" : s.Summary,
                    IsError = s.IsError
                });
            }

            StatusMessage = $"完成：版本 {EffectiveVersionLabel}，分析 {result.Commits.Count} 条 commit，耗时 {result.Elapsed.TotalSeconds:F1}s。";
            ProgressPercent = 100;
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "已取消。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"生成失败：{ex.Message}";
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            IsBusy = false;
        }
    }

    private bool CanGenerate() => !IsBusy && !IsLoadingRepoMeta;

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel()
    {
        _cts?.Cancel();
        StatusMessage = "正在取消…";
    }

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private async Task CopyResultAsync()
    {
        if (string.IsNullOrWhiteSpace(ReleaseNotesMarkdown))
            return;

        var clipboard = Avalonia.Application.Current?.ApplicationLifetime is
            IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow?.Clipboard
            : null;

        if (clipboard is null)
        {
            StatusMessage = "无法访问剪贴板。";
            return;
        }

        await clipboard.SetTextAsync(ReleaseNotesMarkdown).ConfigureAwait(true);
        StatusMessage = "Release Notes 已复制到剪贴板。";
    }

    private bool CanCopy() => !IsBusy && !string.IsNullOrWhiteSpace(ReleaseNotesMarkdown);

    partial void OnReleaseNotesMarkdownChanged(string value) =>
        CopyResultCommand.NotifyCanExecuteChanged();

    private async Task PersistLastRepoPathAsync()
    {
        try
        {
            var s = _settingsService.Load();
            s.LastRepositoryPath = RepositoryPath.Trim();
            await _settingsService.SaveAsync(s).ConfigureAwait(true);
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>
    /// Git 要求 Since 是较旧端点、Until 是较新端点。
    /// 列表按新→旧展示，用户容易选反，这里按 AuthoredAt 预纠正。
    /// </summary>
    private void NormalizeSinceUntilByDate()
    {
        var since = SelectedSinceCommit;
        var until = SelectedUntilCommit;
        if (since is null || until is null || since.IsNone || until.IsNone)
            return;

        if (since.Hash == until.Hash)
            return;

        // AuthoredAt 更大 = 更新
        if (since.AuthoredAt > until.AuthoredAt)
        {
            SelectedSinceCommit = until;
            SelectedUntilCommit = since;
            StatusMessage = "已自动交换 Since/Until：起点应为较旧提交，终点应为较新提交。";
        }
    }
}

public partial class CommitSummaryItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _shortHash = string.Empty;

    [ObservableProperty]
    private string _category = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private bool _isError;
}
