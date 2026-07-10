using System.Diagnostics;
using System.Text.RegularExpressions;
using GitScribeAI.Core.Abstractions;
using GitScribeAI.Core.Models;
using GitScribeAI.Core.Prompts;

namespace GitScribeAI.Infrastructure.Ai;

/// <summary>
/// 编排：项目上下文扫描 → Map（含大 Diff 分片多次分析）→ Reduce 生成 Release Notes。
/// </summary>
public sealed partial class AiOrchestrator : IAiOrchestrator
{
    private readonly IGitService _gitService;
    private readonly IChatCompletionService _chat;
    private readonly ISettingsService _settingsService;
    private readonly IDiffChunker _diffChunker;
    private readonly IProjectContextService _projectContext;

    public AiOrchestrator(
        IGitService gitService,
        IChatCompletionService chat,
        ISettingsService settingsService,
        IDiffChunker diffChunker,
        IProjectContextService projectContext)
    {
        _gitService = gitService;
        _chat = chat;
        _settingsService = settingsService;
        _diffChunker = diffChunker;
        _projectContext = projectContext;
    }

    public async Task<ReleaseNotesResult> GenerateReleaseNotesAsync(
        ReleaseNotesRequest request,
        IProgress<GenerationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var settings = _settingsService.Load();
        var prompts = settings.Prompts ?? new PromptSettings();
        var language = settings.GetOutputLanguage();

        var enableChunking = request.EnableDiffChunking;
        var chunkSize = request.DiffChunkSizeChars > 0
            ? request.DiffChunkSizeChars
            : settings.DiffChunkSizeChars;
        var maxChunks = request.MaxDiffChunksPerCommit > 0
            ? request.MaxDiffChunksPerCommit
            : settings.MaxDiffChunksPerCommit;

        // 分片开启时放宽总 diff 拉取上限，由分片器控制单次喂给模型的体量
        var maxDiffPull = enableChunking
            ? Math.Clamp(chunkSize * maxChunks, chunkSize, 200_000)
            : (request.MaxDiffChars > 0 ? request.MaxDiffChars : settings.MaxDiffChars);

        var effectiveRequest = new ReleaseNotesRequest
        {
            RepositoryPath = request.RepositoryPath,
            VersionLabel = request.VersionLabel,
            SinceRef = request.SinceRef,
            UntilRef = request.UntilRef,
            MaxCommits = request.MaxCommits > 0 ? request.MaxCommits : settings.DefaultMaxCommits,
            ExcludeMerges = request.ExcludeMerges,
            MaxDiffChars = maxDiffPull,
            MaxConcurrency = request.MaxConcurrency > 0 ? request.MaxConcurrency : settings.MaxConcurrency,
            EnableDiffChunking = enableChunking,
            DiffChunkSizeChars = chunkSize,
            MaxDiffChunksPerCommit = maxChunks,
            EnableProjectContextScan = request.EnableProjectContextScan
        };

        // ── Phase 0: Git（先取 commit，便于项目上下文知道「这一次改了什么」）──
        var commits = await _gitService.GetCommitsAsync(effectiveRequest, progress, cancellationToken)
            .ConfigureAwait(false);

        // ── Phase -1: 项目上下文（目录树 + 尽量多材料 + 上次/本次对比）──
        ProjectContext? projectCtx = null;
        var projectBlock = "(项目上下文未启用)";
        if (effectiveRequest.EnableProjectContextScan && settings.EnableProjectContextScan)
        {
            var subjects = commits.Select(c => c.Subject).ToList();
            projectCtx = await _projectContext.AnalyzeAsync(
                    new ProjectScanRequest
                    {
                        RepositoryPath = effectiveRequest.RepositoryPath,
                        EvidenceMaxChars = settings.ProjectEvidenceMaxChars > 0
                            ? settings.ProjectEvidenceMaxChars
                            : 12_000,
                        VersionLabel = effectiveRequest.VersionLabel,
                        SinceRef = effectiveRequest.SinceRef,
                        UntilRef = effectiveRequest.UntilRef,
                        CurrentCommitSubjects = subjects
                    },
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);
            projectBlock = projectCtx.ToPromptBlock();
        }

        if (commits.Count == 0)
        {
            return new ReleaseNotesResult
            {
                Markdown = $"# {effectiveRequest.VersionLabel}\n\n_No commits found in the selected range._\n",
                CommitSummaries = [],
                Commits = commits,
                Elapsed = sw.Elapsed,
                ProjectContext = projectCtx
            };
        }

        // ── Phase 1: Map ─────────────────────────────────────────
        var concurrency = Math.Clamp(effectiveRequest.MaxConcurrency, 1, 8);
        using var gate = new SemaphoreSlim(concurrency, concurrency);
        var completed = 0;
        var inFlight = 0;
        var summarySlots = new CommitSummary[commits.Count];

        var stage1System = PromptTemplates.ApplyLanguage(
            string.IsNullOrWhiteSpace(prompts.Stage1System)
                ? PromptTemplates.DefaultStage1System
                : prompts.Stage1System,
            language);
        var stage1User = string.IsNullOrWhiteSpace(prompts.Stage1UserTemplate)
            ? PromptTemplates.DefaultStage1UserTemplate
            : prompts.Stage1UserTemplate;
        var stage1ChunkSystem = PromptTemplates.ApplyLanguage(
            PromptTemplates.DefaultStage1ChunkSystem, language);
        var stage1MergeSystem = PromptTemplates.ApplyLanguage(
            PromptTemplates.DefaultStage1MergeSystem, language);

        progress?.Report(new GenerationProgress
        {
            Phase = "AI-Map",
            Message = $"阶段一：分析 {commits.Count} 条 commit（语言={language.DisplayName()}，并发 {concurrency}"
                      + (enableChunking ? $"，分片≤{chunkSize}字×{maxChunks}" : "")
                      + "）…",
            Current = 0,
            Total = commits.Count
        });

        var projectBlockLocal = projectBlock;
        var tasks = commits.Select(async (commit, index) =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            var flying = Interlocked.Increment(ref inFlight);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                progress?.Report(new GenerationProgress
                {
                    Phase = "AI-Map",
                    Message = $"阶段一：分析 {commit.ShortHash}（进行中 {flying}，完成 {Volatile.Read(ref completed)}/{commits.Count}）…",
                    Current = Volatile.Read(ref completed),
                    Total = commits.Count
                });

                var summary = await AnalyzeSingleCommitAsync(
                        commit,
                        stage1System,
                        stage1User,
                        stage1ChunkSystem,
                        stage1MergeSystem,
                        projectBlockLocal,
                        enableChunking,
                        chunkSize,
                        maxChunks,
                        progress,
                        cancellationToken)
                    .ConfigureAwait(false);
                summarySlots[index] = summary;
            }
            finally
            {
                Interlocked.Decrement(ref inFlight);
                gate.Release();
                var done = Interlocked.Increment(ref completed);
                progress?.Report(new GenerationProgress
                {
                    Phase = "AI-Map",
                    Message = $"阶段一：已完成 {done}/{commits.Count} — {commit.ShortHash}"
                              + (summarySlots[index]?.IsError == true
                                  ? $" ⚠ {Truncate(summarySlots[index]!.ErrorMessage, 80)}"
                                  : string.Empty),
                    Current = done,
                    Total = commits.Count
                });
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        var summaries = summarySlots.Where(s => s is not null).Cast<CommitSummary>().ToList();

        // ── Phase 2: Reduce ──────────────────────────────────────
        progress?.Report(new GenerationProgress
        {
            Phase = "AI-Reduce",
            Message = "阶段二：聚合生成 Release Notes…",
            Current = 0,
            Total = 1
        });

        string markdown;
        try
        {
            var stage2SystemTpl = string.IsNullOrWhiteSpace(prompts.Stage2System)
                ? PromptTemplates.DefaultStage2System
                : prompts.Stage2System;
            var stage2UserTpl = string.IsNullOrWhiteSpace(prompts.Stage2UserTemplate)
                ? PromptTemplates.DefaultStage2UserTemplate
                : prompts.Stage2UserTemplate;

            var system = PromptTemplates.ApplyStage2System(
                stage2SystemTpl, effectiveRequest.VersionLabel, language);
            var repoName = Path.GetFileName(
                effectiveRequest.RepositoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var user = PromptTemplates.ApplyStage2User(
                stage2UserTpl,
                effectiveRequest.VersionLabel,
                repoName,
                summaries,
                projectBlockLocal);

            markdown = await _chat.CompleteAsync(system, user, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            markdown = BuildFallbackMarkdown(effectiveRequest.VersionLabel, summaries, language);
            markdown += language == OutputLanguage.English
                ? $"\n\n> ⚠️ Stage-2 AI failed; fallback local summary: {ex.Message}\n"
                : $"\n\n> ⚠️ 阶段二 AI 调用失败，已降级为本地汇总：{ex.Message}\n";
        }

        // 在结果前附上项目上下文小注（便于用户确认）
        if (projectCtx is not null && !projectCtx.IsEmpty)
        {
            var label = language == OutputLanguage.English ? "Project" : "项目";
            markdown = $"> **{label}**：{projectCtx.ProjectName}"
                       + (string.IsNullOrWhiteSpace(projectCtx.Description) ? "" : $" — {projectCtx.Description}")
                       + "\n\n"
                       + markdown;
        }

        progress?.Report(new GenerationProgress
        {
            Phase = "Done",
            Message = "生成完成",
            Current = 1,
            Total = 1
        });

        sw.Stop();
        return new ReleaseNotesResult
        {
            Markdown = markdown.Trim() + Environment.NewLine,
            CommitSummaries = summaries,
            Commits = commits,
            Elapsed = sw.Elapsed,
            ProjectContext = projectCtx
        };
    }

    private async Task<CommitSummary> AnalyzeSingleCommitAsync(
        GitCommitInfo commit,
        string stage1System,
        string stage1UserTemplate,
        string stage1ChunkSystem,
        string stage1MergeSystem,
        string projectContext,
        bool enableChunking,
        int chunkSize,
        int maxChunks,
        IProgress<GenerationProgress>? progress,
        CancellationToken cancellationToken)
    {
        try
        {
            var diff = commit.Diff ?? string.Empty;
            var needChunk = enableChunking && diff.Length > chunkSize;
            // 整 commit 的关键名词，分片/汇总共用，避免丢重命名
            var keyTerms = GitScribeAI.Core.Analysis.DiffTermExtractor.BuildTermsHint(diff);

            if (!needChunk)
            {
                var user = PromptTemplates.ApplyStage1User(
                    stage1UserTemplate, commit, projectContext, keyTerms);
                var text = await _chat.CompleteAsync(stage1System, user, cancellationToken)
                    .ConfigureAwait(false);
                return ToSummary(commit, text);
            }

            // ── 分片：多次分析 → 汇总 ────────────────────────────
            var chunks = _diffChunker.Split(diff, chunkSize, maxChunks);
            var chunkSummaries = new List<string>(chunks.Count);

            for (var i = 0; i < chunks.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var chunk = chunks[i];

                progress?.Report(new GenerationProgress
                {
                    Phase = "AI-Map",
                    Message = $"分片分析 {commit.ShortHash} [{chunk.Index + 1}/{chunk.Total}] {chunk.Label}",
                    Current = 0,
                    Total = 1
                });

                // 分片自身提取 + 全局关键名词合并
                var chunkTerms = GitScribeAI.Core.Analysis.DiffTermExtractor.BuildTermsHint(chunk.Content);
                var termsForChunk = string.IsNullOrWhiteSpace(keyTerms)
                    ? chunkTerms
                    : (string.IsNullOrWhiteSpace(chunkTerms) ? keyTerms : keyTerms + "\n" + chunkTerms);

                var chunkUser = PromptTemplates.ApplyStage1ChunkUser(
                    PromptTemplates.DefaultStage1ChunkUserTemplate,
                    commit,
                    chunk,
                    projectContext,
                    termsForChunk);

                try
                {
                    var part = await _chat.CompleteAsync(
                            stage1ChunkSystem,
                            chunkUser,
                            cancellationToken)
                        .ConfigureAwait(false);
                    chunkSummaries.Add(part.Trim());
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    chunkSummaries.Add($"(分片 {i + 1} 失败: {Truncate(ex.Message, 60)})");
                }
            }

            var mergeUser = PromptTemplates.ApplyStage1MergeUser(
                PromptTemplates.DefaultStage1MergeUserTemplate,
                commit,
                chunkSummaries,
                projectContext,
                keyTerms);

            var merged = await _chat.CompleteAsync(
                    stage1MergeSystem,
                    mergeUser,
                    cancellationToken)
                .ConfigureAwait(false);

            return ToSummary(commit, merged);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new CommitSummary
            {
                CommitHash = commit.Hash,
                ShortHash = commit.ShortHash,
                OriginalSubject = commit.Subject,
                Summary = $"[Other] {commit.Subject}",
                Category = "Other",
                IsError = true,
                ErrorMessage = ex.Message
            };
        }
    }

    private static CommitSummary ToSummary(GitCommitInfo commit, string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? text.Trim();
        var (category, summary) = ParseCategoryLine(line);
        return new CommitSummary
        {
            CommitHash = commit.Hash,
            ShortHash = commit.ShortHash,
            OriginalSubject = commit.Subject,
            Summary = summary,
            Category = category
        };
    }

    private static (string Category, string Summary) ParseCategoryLine(string line)
    {
        var m = CategoryRegex().Match(line);
        if (m.Success)
        {
            var cat = NormalizeCategory(m.Groups[1].Value);
            var rest = m.Groups[2].Value.Trim();
            return (cat, $"[{cat}] {rest}");
        }

        return ("Other", line.Trim());
    }

    private static string NormalizeCategory(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "feature" or "feat" => "Feature",
        "fix" or "bug" or "bugfix" => "Fix",
        "refactor" => "Refactor",
        "docs" or "doc" => "Docs",
        "perf" or "performance" => "Perf",
        "chore" => "Chore",
        _ => "Other"
    };

    private static string BuildFallbackMarkdown(
        string version,
        IReadOnlyList<CommitSummary> summaries,
        OutputLanguage language)
    {
        var groups = summaries
            .GroupBy(s => s.Category)
            .OrderBy(g => CategoryOrder(g.Key));

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# {version}");
        sb.AppendLine();

        foreach (var g in groups)
        {
            sb.AppendLine($"## {CategoryTitle(g.Key, language)}");
            sb.AppendLine();
            foreach (var item in g)
                sb.AppendLine($"- {item.Summary} (`{item.ShortHash}`)");
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static int CategoryOrder(string c) => c switch
    {
        "Feature" => 0,
        "Fix" => 1,
        "Refactor" or "Perf" => 2,
        _ => 3
    };

    private static string CategoryTitle(string c, OutputLanguage language)
    {
        if (language == OutputLanguage.English)
        {
            return c switch
            {
                "Feature" => "✨ Features",
                "Fix" => "🐛 Fixes",
                "Refactor" => "♻️ Refactor",
                "Perf" => "⚡ Perf",
                "Docs" => "📚 Docs",
                "Chore" => "📦 Chore",
                _ => "📦 Other"
            };
        }

        return c switch
        {
            "Feature" => "✨ 新功能 (Features)",
            "Fix" => "🐛 修复 (Fixes)",
            "Refactor" => "♻️ 重构 (Refactor)",
            "Perf" => "⚡ 性能 (Perf)",
            "Docs" => "📚 文档 (Docs)",
            "Chore" => "📦 杂项 (Chore)",
            _ => "📦 其他 (Other)"
        };
    }

    private static string? Truncate(string? s, int max) =>
        string.IsNullOrEmpty(s) ? s : s.Length <= max ? s : s[..max] + "…";

    [GeneratedRegex(@"^\s*\[?\s*(Feature|Fix|Refactor|Docs|Perf|Chore|Other|feat|fix|bugfix|perf|docs|chore)\s*\]?\s*[:：\-]?\s*(.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CategoryRegex();
}
