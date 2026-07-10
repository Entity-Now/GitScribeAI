using System.Text;
using GitScribeAI.Core.Abstractions;
using GitScribeAI.Core.Models;
using GitScribeAI.Core.Prompts;

namespace GitScribeAI.Infrastructure.Project;

/// <summary>
/// 深度扫描仓库：多级目录树、清单/文档/配置、Git 改动基线，再交给 AI 提炼项目画像。
/// </summary>
public sealed class ProjectContextService : IProjectContextService
{
    private static readonly HashSet<string> SkipDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".svn", ".hg", ".vs", ".idea", ".vscode",
        "node_modules", "bower_components", "jspm_packages",
        "bin", "obj", "dist", "build", "out", "target", "coverage",
        "__pycache__", ".pytest_cache", ".mypy_cache", ".tox",
        "vendor", "packages", ".nuget", "TestResults", "DerivedData",
        ".next", ".nuxt", ".output", ".cache", ".parcel-cache",
        "Pods", "Carthage", "venv", ".venv", "env"
    };

    private static readonly string[] ReadmeNames =
    [
        "README.md", "README.MD", "Readme.md", "README.txt", "README",
        "README.zh-CN.md", "README.zh.md", "README_CN.md", "readme.md"
    ];

    private static readonly string[] DocCandidates =
    [
        "CHANGELOG.md", "CHANGELOG", "HISTORY.md", "RELEASES.md",
        "docs/README.md", "doc/README.md", "Doc/README.md",
        "docs/intro.md", "docs/index.md", "CONTRIBUTING.md", "ARCHITECTURE.md",
        "docs/ARCHITECTURE.md", "AGENTS.md", "CLAUDE.md"
    ];

    private static readonly string[] ManifestPatterns =
    [
        "*.sln", "*.slnx", "*.csproj", "*.fsproj", "*.vbproj",
        "package.json", "package-lock.json", "pnpm-workspace.yaml", "yarn.lock",
        "Cargo.toml", "go.mod", "pyproject.toml", "requirements.txt", "Pipfile",
        "pom.xml", "build.gradle", "build.gradle.kts", "settings.gradle",
        "composer.json", "Gemfile", "pubspec.yaml", "Package.swift",
        "CMakeLists.txt", "Makefile", "Directory.Build.props",
        "global.json", "nuget.config", "tsconfig.json", "angular.json",
        "next.config.js", "next.config.mjs", "vite.config.ts", "vite.config.js",
        "docker-compose.yml", "docker-compose.yaml", "Dockerfile",
        ".github/workflows/*.yml", ".github/workflows/*.yaml"
    ];

    private static readonly (string Token, string Label)[] FrontendHints =
    [
        ("frontend", "前端"), ("client", "前端/客户端"), ("web", "Web 前端"),
        ("ui", "UI"), ("views", "前端视图"), ("components", "前端组件"),
        ("pages", "前端页面"), ("wwwroot", "静态前端"), ("public", "静态资源"),
        ("react", "React"), ("vue", "Vue"), ("angular", "Angular"),
        ("avalonia", "桌面 UI"), ("wpf", "桌面 UI"), ("winforms", "桌面 UI")
    ];

    private static readonly (string Token, string Label)[] BackendHints =
    [
        ("backend", "后端"), ("server", "服务端"), ("api", "API"),
        ("services", "服务层"), ("controllers", "控制器"), ("endpoints", "接口"),
        ("grpc", "gRPC"), ("graphql", "GraphQL"), ("domain", "领域层"),
        ("infrastructure", "基础设施层"), ("repository", "数据访问")
    ];

    private readonly IChatCompletionService _chat;
    private readonly IGitService _git;
    private readonly ISettingsService _settings;
    private readonly Dictionary<string, ProjectContext> _staticCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _cacheLock = new();

    public ProjectContextService(
        IChatCompletionService chat,
        IGitService git,
        ISettingsService settings)
    {
        _chat = chat;
        _git = git;
        _settings = settings;
    }

    public async Task<ProjectContext> AnalyzeAsync(
        ProjectScanRequest request,
        IProgress<GenerationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RepositoryPath);

        var root = Path.GetFullPath(request.RepositoryPath);
        var maxChars = Math.Clamp(request.EvidenceMaxChars, 2000, 50_000);
        var repoName = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        progress?.Report(new GenerationProgress
        {
            Phase = "Project",
            Message = "扫描目录树与项目材料…",
            Current = 0,
            Total = 3
        });

        // 1) 目录树（优先，信息密度高）
        var directoryTree = BuildDirectoryTree(root, maxDepth: 3, maxEntries: 180);
        var archHints = InferArchitectureFromTree(directoryTree);

        // 2) 文档 / 清单 / 配置（尽量多收集，按预算分配）
        var fileEvidence = CollectFileEvidence(root, maxChars);

        // 3) 改动对比：上一次 vs 这一次
        progress?.Report(new GenerationProgress
        {
            Phase = "Project",
            Message = "整理版本改动对比（上一次 / 这一次）…",
            Current = 1,
            Total = 3
        });

        var (previousBaseline, currentChange, changeEvidence) = await BuildChangeContextAsync(
                root, request, cancellationToken)
            .ConfigureAwait(false);

        var evidence = ComposeEvidence(
            directoryTree,
            archHints,
            fileEvidence,
            changeEvidence,
            maxChars);

        var heuristic = HeuristicFromEvidence(repoName, evidence, directoryTree, archHints);
        heuristic = new ProjectContext
        {
            ProjectName = heuristic.ProjectName,
            Description = heuristic.Description,
            TechStack = heuristic.TechStack,
            Scenarios = heuristic.Scenarios,
            Audience = heuristic.Audience,
            Architecture = string.IsNullOrWhiteSpace(heuristic.Architecture) ? archHints : heuristic.Architecture,
            Modules = heuristic.Modules,
            DirectoryTree = Truncate(directoryTree, 1500),
            PreviousBaseline = previousBaseline,
            CurrentChange = currentChange,
            EvidencePreview = Truncate(evidence, 600),
            UsedAi = false
        };

        // 静态项目画像可缓存；改动段始终用最新
        ProjectContext? cachedStatic = null;
        if (!request.ForceRefresh)
        {
            lock (_cacheLock)
                _staticCache.TryGetValue(root, out cachedStatic);
        }

        progress?.Report(new GenerationProgress
        {
            Phase = "Project",
            Message = cachedStatic is null ? "AI 提炼项目上下文…" : "合并缓存项目画像与本次改动…",
            Current = 2,
            Total = 3
        });

        ProjectContext result;
        if (cachedStatic is not null)
        {
            result = MergeStaticWithChange(cachedStatic, heuristic, previousBaseline, currentChange, directoryTree, evidence);
        }
        else
        {
            try
            {
                var user = PromptTemplates.ApplyProjectScanUser(
                    PromptTemplates.DefaultProjectScanUserTemplate,
                    repoName,
                    evidence);

                var language = _settings.Load().GetOutputLanguage();
                var system = PromptTemplates.ApplyProjectScanSystem(
                    PromptTemplates.DefaultProjectScanSystem, language);

                var raw = await _chat.CompleteAsync(system, user, cancellationToken)
                    .ConfigureAwait(false);

                result = ParseAiProjectProfile(raw, heuristic, evidence, directoryTree, previousBaseline, currentChange);

                lock (_cacheLock)
                    _staticCache[root] = StripChangeFields(result);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result = new ProjectContext
                {
                    ProjectName = heuristic.ProjectName,
                    Description = string.IsNullOrWhiteSpace(heuristic.Description)
                        ? $"（启发式；AI 扫描失败：{Truncate(ex.Message, 80)}）"
                        : heuristic.Description,
                    TechStack = heuristic.TechStack,
                    Scenarios = heuristic.Scenarios,
                    Audience = heuristic.Audience,
                    Architecture = heuristic.Architecture,
                    Modules = heuristic.Modules,
                    DirectoryTree = heuristic.DirectoryTree,
                    PreviousBaseline = previousBaseline,
                    CurrentChange = currentChange,
                    EvidencePreview = Truncate(evidence, 600),
                    UsedAi = false
                };
            }
        }

        progress?.Report(new GenerationProgress
        {
            Phase = "Project",
            Message = $"项目上下文就绪：{result.ProjectName} · {result.Architecture}",
            Current = 3,
            Total = 3
        });

        return result;
    }

    // ── 目录树 ──────────────────────────────────────────────────

    private static string BuildDirectoryTree(string root, int maxDepth, int maxEntries)
    {
        var sb = new StringBuilder();
        var count = 0;

        void Walk(string dir, int depth, string prefix)
        {
            if (count >= maxEntries || depth > maxDepth)
                return;

            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(dir)
                    .OrderBy(p => Directory.Exists(p) ? 0 : 1)
                    .ThenBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                return;
            }

            foreach (var path in entries)
            {
                if (count >= maxEntries)
                {
                    sb.AppendLine($"{prefix}…");
                    return;
                }

                var name = Path.GetFileName(path);
                if (string.IsNullOrEmpty(name) || name.StartsWith('.'))
                {
                    // 仍保留少数有用点目录
                    if (name is not (".github" or ".gitlab" or ".config"))
                        continue;
                }

                var isDir = Directory.Exists(path);
                if (isDir && SkipDirNames.Contains(name))
                    continue;

                if (isDir)
                {
                    sb.AppendLine($"{prefix}{name}/");
                    count++;
                    if (depth < maxDepth)
                        Walk(path, depth + 1, prefix + "  ");
                }
                else
                {
                    // 顶层/浅层重要文件名也列出
                    if (depth <= 1 || IsInterestingFile(name))
                    {
                        sb.AppendLine($"{prefix}{name}");
                        count++;
                    }
                }
            }
        }

        sb.AppendLine($"{Path.GetFileName(root)}/");
        count++;
        Walk(root, 1, "  ");
        return sb.ToString().TrimEnd();
    }

    private static bool IsInterestingFile(string name)
    {
        var n = name.ToLowerInvariant();
        return n is "readme.md" or "dockerfile" or "docker-compose.yml" or "docker-compose.yaml"
               or "package.json" or "go.mod" or "cargo.toml" or "pyproject.toml"
               or "makefile" or "cmakelists.txt"
               || n.EndsWith(".sln") || n.EndsWith(".slnx") || n.EndsWith(".csproj")
               || n.EndsWith(".fsproj") || n.StartsWith("directory.build");
    }

    private static string InferArchitectureFromTree(string tree)
    {
        var t = tree.ToLowerInvariant();
        var labels = new List<string>();

        foreach (var (token, label) in FrontendHints)
        {
            if (t.Contains(token, StringComparison.Ordinal) && !labels.Contains(label))
                labels.Add(label);
        }

        foreach (var (token, label) in BackendHints)
        {
            if (t.Contains(token, StringComparison.Ordinal) && !labels.Contains(label))
                labels.Add(label);
        }

        if (t.Contains("android", StringComparison.Ordinal) || t.Contains("ios", StringComparison.Ordinal)
            || t.Contains("flutter", StringComparison.Ordinal) || t.Contains("mobile", StringComparison.Ordinal))
            labels.Add("移动端");

        if (t.Contains("desktop", StringComparison.Ordinal) || t.Contains("avalonia", StringComparison.Ordinal)
            || t.Contains("wpf", StringComparison.Ordinal))
            labels.Add("桌面端");

        if (t.Contains("docker", StringComparison.Ordinal) || t.Contains(".github", StringComparison.Ordinal)
            || t.Contains("k8s", StringComparison.Ordinal) || t.Contains("deploy", StringComparison.Ordinal))
            labels.Add("运维/部署");

        if (labels.Count == 0)
            return "未明确分层（根据目录未命中常见前后端命名）";

        var hasFe = labels.Any(l => l.Contains("前端", StringComparison.Ordinal) || l.Contains("UI", StringComparison.Ordinal) || l.Contains("Web", StringComparison.Ordinal));
        var hasBe = labels.Any(l => l.Contains("后端", StringComparison.Ordinal) || l.Contains("API", StringComparison.Ordinal) || l.Contains("服务", StringComparison.Ordinal));

        var summary = hasFe && hasBe ? "前后端分离/全栈倾向" :
            hasFe ? "偏前端/客户端" :
            hasBe ? "偏后端/服务" : "混合/工具型";

        return $"{summary}；目录线索: {string.Join(", ", labels.Take(8))}";
    }

    // ── 文件证据 ────────────────────────────────────────────────

    private static string CollectFileEvidence(string root, int totalBudget)
    {
        // 给文件内容约 65% 预算（其余给目录树和改动对比）
        var budget = Math.Max(2000, (int)(totalBudget * 0.65));
        var sb = new StringBuilder();
        var used = 0;

        void Add(string title, string? body, int maxPiece)
        {
            if (string.IsNullOrWhiteSpace(body) || used >= budget) return;
            var room = budget - used;
            if (room < 80) return;
            var piece = Truncate(body.Trim(), Math.Min(maxPiece, room - 40));
            sb.AppendLine($"### {title}");
            sb.AppendLine(piece);
            sb.AppendLine();
            used += piece.Length + title.Length + 8;
        }

        // README（尽量完整）
        foreach (var name in ReadmeNames)
        {
            var path = Path.Combine(root, name);
            if (!File.Exists(path)) continue;
            try
            {
                Add($"README ({name})", SafeRead(path), 4000);
                break;
            }
            catch { /* ignore */ }
        }

        // 文档
        foreach (var rel in DocCandidates)
        {
            if (used >= budget) break;
            var path = Path.Combine(root, rel);
            if (!File.Exists(path)) continue;
            try { Add(rel, SafeRead(path), 2200); } catch { /* ignore */ }
        }

        // 清单 / 配置（递归浅层）
        foreach (var pattern in ManifestPatterns)
        {
            if (used >= budget) break;
            foreach (var file in EnumerateFilesSafe(root, pattern).Take(8))
            {
                if (used >= budget) break;
                try
                {
                    var rel = Path.GetRelativePath(root, file);
                    Add(rel, SafeRead(file), 1600);
                }
                catch { /* ignore */ }
            }
        }

        // 额外：各子目录的 README（常见 monorepo）
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(root).Take(20))
            {
                if (used >= budget) break;
                var name = Path.GetFileName(sub);
                if (SkipDirNames.Contains(name!) || name!.StartsWith('.'))
                    continue;

                foreach (var rn in ReadmeNames.Take(3))
                {
                    var p = Path.Combine(sub, rn);
                    if (!File.Exists(p)) continue;
                    try
                    {
                        Add($"{name}/{rn}", SafeRead(p), 1200);
                        break;
                    }
                    catch { /* ignore */ }
                }
            }
        }
        catch { /* ignore */ }

        return sb.Length == 0 ? "(未找到 README/清单/文档)" : sb.ToString();
    }

    private static IEnumerable<string> EnumerateFilesSafe(string root, string pattern)
    {
        try
        {
            // 支持 .github/workflows/*.yml
            if (pattern.Contains('/', StringComparison.Ordinal) || pattern.Contains('\\', StringComparison.Ordinal))
            {
                var dirPart = Path.GetDirectoryName(pattern) ?? "";
                var filePart = Path.GetFileName(pattern);
                var dir = Path.Combine(root, dirPart);
                if (!Directory.Exists(dir))
                    return [];
                return Directory.EnumerateFiles(dir, filePart, SearchOption.TopDirectoryOnly);
            }

            // 顶层 + 一级子目录
            var list = new List<string>();
            list.AddRange(Directory.EnumerateFiles(root, pattern, SearchOption.TopDirectoryOnly));
            foreach (var sub in Directory.EnumerateDirectories(root).Take(30))
            {
                var n = Path.GetFileName(sub);
                if (SkipDirNames.Contains(n!) || (n!.StartsWith('.') && n is not (".github" or ".config")))
                    continue;
                try
                {
                    list.AddRange(Directory.EnumerateFiles(sub, pattern, SearchOption.TopDirectoryOnly));
                }
                catch { /* ignore */ }
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return [];
        }
    }

    private static string SafeRead(string path)
    {
        // 跳过过大文件
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > 512_000)
            return info.Exists ? $"(文件过大已跳过: {info.Length} bytes)" : "";
        return File.ReadAllText(path);
    }

    // ── 改动对比 ────────────────────────────────────────────────

    private async Task<(string Previous, string Current, string Evidence)> BuildChangeContextAsync(
        string root,
        ProjectScanRequest request,
        CancellationToken ct)
    {
        var prevParts = new List<string>();
        var currParts = new List<string>();
        var evidence = new StringBuilder();

        evidence.AppendLine("### 版本改动对比");
        evidence.AppendLine($"目标版本(本次要写的): {request.VersionLabel ?? "Unreleased"}");
        evidence.AppendLine($"Since(上一次基线,不含): {request.SinceRef ?? "(未指定=不限制)"}");
        evidence.AppendLine($"Until(本次终点): {request.UntilRef ?? "HEAD"}");
        evidence.AppendLine();

        // 标签列表
        try
        {
            var tags = await _git.ListTagsAsync(root, ct).ConfigureAwait(false);
            if (tags.Count > 0)
            {
                evidence.AppendLine("#### 历史标签(新→旧,最多12)");
                foreach (var t in tags.Take(12))
                {
                    evidence.AppendLine(
                        $"- {t.Name} @ {t.ShortHash}"
                        + (t.TaggedAt is { } dt ? $" ({dt:yyyy-MM-dd})" : "")
                        + (string.IsNullOrWhiteSpace(t.Message) ? "" : $" — {Truncate(t.Message, 60)}"));
                }
                evidence.AppendLine();

                // 推断“上一次”
                if (!string.IsNullOrWhiteSpace(request.SinceRef))
                {
                    var sinceTag = tags.FirstOrDefault(t =>
                        t.Name.Equals(request.SinceRef, StringComparison.OrdinalIgnoreCase)
                        || t.CommitHash.StartsWith(request.SinceRef!, StringComparison.OrdinalIgnoreCase)
                        || t.ShortHash.Equals(request.SinceRef, StringComparison.OrdinalIgnoreCase));
                    prevParts.Add(sinceTag is null
                        ? $"Since={Shorten(request.SinceRef!)}"
                        : $"上一版本标签 {sinceTag.Name} ({sinceTag.ShortHash})");
                }
                else if (tags.Count > 0)
                {
                    // 未指定 Since 时，把最新 tag 当作参考基线提示
                    var latest = tags[0];
                    prevParts.Add($"仓库最新标签(参考) {latest.Name} ({latest.ShortHash})");
                }
            }
            else
            {
                evidence.AppendLine("#### 历史标签: (无)");
                evidence.AppendLine();
                if (!string.IsNullOrWhiteSpace(request.SinceRef))
                    prevParts.Add($"Since={Shorten(request.SinceRef!)}");
                else
                    prevParts.Add("无标签且未指定 Since");
            }
        }
        catch (Exception ex)
        {
            evidence.AppendLine($"(读取标签失败: {Truncate(ex.Message, 80)})");
            if (!string.IsNullOrWhiteSpace(request.SinceRef))
                prevParts.Add($"Since={Shorten(request.SinceRef!)}");
        }

        // 本次 commit 主题
        currParts.Add($"目标版本={request.VersionLabel ?? "Unreleased"}");
        if (!string.IsNullOrWhiteSpace(request.UntilRef))
            currParts.Add($"Until={Shorten(request.UntilRef!)}");
        else
            currParts.Add("Until=HEAD");

        IReadOnlyList<string> subjects = request.CurrentCommitSubjects ?? [];
        if (subjects.Count == 0)
        {
            try
            {
                var list = await _git.ListCommitsAsync(
                        root,
                        maxCount: 40,
                        excludeMerges: true,
                        sinceRef: request.SinceRef,
                        untilRef: request.UntilRef,
                        cancellationToken: ct)
                    .ConfigureAwait(false);
                subjects = list.Select(c => c.Subject).ToList();
            }
            catch
            {
                // ignore
            }
        }

        if (subjects.Count > 0)
        {
            evidence.AppendLine($"#### 本次范围内的 Commit 主题 ({subjects.Count} 条, 最多列 25)");
            var i = 0;
            foreach (var s in subjects.Take(25))
            {
                i++;
                evidence.AppendLine($"{i}. {Truncate(s, 120)}");
            }
            evidence.AppendLine();
            currParts.Add($"包含 {subjects.Count} 条 commit；主题摘要: "
                          + string.Join(" | ", subjects.Take(8).Select(s => Truncate(s, 40))));
        }
        else
        {
            evidence.AppendLine("#### 本次 Commit 主题: (暂无/未能列出)");
            evidence.AppendLine();
            currParts.Add("commit 列表为空或未获取");
        }

        var previous = string.Join("；", prevParts);
        var current = string.Join("；", currParts);
        return (previous, current, evidence.ToString());
    }

    // ── 组装证据 ────────────────────────────────────────────────

    private static string ComposeEvidence(
        string directoryTree,
        string archHints,
        string fileEvidence,
        string changeEvidence,
        int maxChars)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## 目录结构（名称树，用于判断前后端/模块）");
        sb.AppendLine(directoryTree);
        sb.AppendLine();
        sb.AppendLine("## 架构线索（基于目录名启发式）");
        sb.AppendLine(archHints);
        sb.AppendLine();
        sb.AppendLine("## 版本改动对比（上一次 vs 这一次）");
        sb.AppendLine(changeEvidence);
        sb.AppendLine();
        sb.AppendLine("## 文档与工程清单");
        sb.AppendLine(fileEvidence);

        return Truncate(sb.ToString(), maxChars);
    }

    private static ProjectContext HeuristicFromEvidence(
        string repoName,
        string evidence,
        string tree,
        string archHints)
    {
        var stack = new List<string>();
        var modules = new List<string>();
        var ev = evidence + "\n" + tree;

        void Hit(string token, string label)
        {
            if (ev.Contains(token, StringComparison.OrdinalIgnoreCase) && !stack.Contains(label))
                stack.Add(label);
        }

        Hit("Avalonia", "Avalonia");
        Hit("Microsoft.NET", ".NET");
        Hit("TargetFramework", ".NET");
        Hit("package.json", "Node.js");
        Hit("\"react\"", "React");
        Hit("vue", "Vue");
        Hit("angular", "Angular");
        Hit("Cargo.toml", "Rust");
        Hit("go.mod", "Go");
        Hit("pyproject.toml", "Python");
        Hit("Django", "Django");
        Hit("Spring", "Java/Spring");
        Hit("Flutter", "Flutter");
        Hit("Unity", "Unity");
        Hit("Docker", "Docker");

        // 从目录树抽一级模块名
        foreach (var line in tree.Split('\n'))
        {
            var t = line.Trim();
            if (t.EndsWith('/') && !t.Contains(' ', StringComparison.Ordinal))
            {
                var name = t.TrimEnd('/');
                if (name.Length is > 1 and < 40 && !modules.Contains(name))
                    modules.Add(name);
            }
            if (modules.Count >= 12) break;
        }

        return new ProjectContext
        {
            ProjectName = repoName,
            Description = string.Empty,
            TechStack = stack.Count > 0 ? string.Join(", ", stack) : string.Empty,
            Architecture = archHints,
            Modules = string.Join(", ", modules.Take(12)),
            Scenarios = string.Empty,
            Audience = string.Empty,
            DirectoryTree = Truncate(tree, 1500),
            EvidencePreview = Truncate(evidence, 600),
            UsedAi = false
        };
    }

    private static ProjectContext ParseAiProjectProfile(
        string raw,
        ProjectContext fallback,
        string evidence,
        string directoryTree,
        string previousBaseline,
        string currentChange)
    {
        static string Pick(string text, string key)
        {
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var idx = line.IndexOf(':');
                if (idx <= 0) continue;
                var k = line[..idx].Trim().TrimStart('#').Trim();
                var v = line[(idx + 1)..].Trim().Trim('`', '"', '\'');
                if (k.Equals(key, StringComparison.OrdinalIgnoreCase))
                    return v;
            }
            return string.Empty;
        }

        return new ProjectContext
        {
            ProjectName = FirstNonEmpty(Pick(raw, "NAME"), fallback.ProjectName),
            Description = FirstNonEmpty(Pick(raw, "DESC"), fallback.Description),
            TechStack = FirstNonEmpty(Pick(raw, "STACK"), fallback.TechStack),
            Architecture = FirstNonEmpty(Pick(raw, "ARCH"), fallback.Architecture),
            Modules = FirstNonEmpty(Pick(raw, "MODULES"), fallback.Modules),
            Scenarios = FirstNonEmpty(Pick(raw, "SCENE"), fallback.Scenarios),
            Audience = FirstNonEmpty(Pick(raw, "AUDIENCE"), fallback.Audience),
            DirectoryTree = Truncate(directoryTree, 1500),
            PreviousBaseline = previousBaseline,
            CurrentChange = FirstNonEmpty(Pick(raw, "CHANGE"), currentChange),
            EvidencePreview = Truncate(evidence, 600),
            UsedAi = true
        };
    }

    private static ProjectContext MergeStaticWithChange(
        ProjectContext cached,
        ProjectContext heuristic,
        string previousBaseline,
        string currentChange,
        string directoryTree,
        string evidence) => new()
    {
        ProjectName = cached.ProjectName,
        Description = cached.Description,
        TechStack = cached.TechStack,
        Architecture = string.IsNullOrWhiteSpace(cached.Architecture) ? heuristic.Architecture : cached.Architecture,
        Modules = string.IsNullOrWhiteSpace(cached.Modules) ? heuristic.Modules : cached.Modules,
        Scenarios = cached.Scenarios,
        Audience = cached.Audience,
        DirectoryTree = Truncate(directoryTree, 1500),
        PreviousBaseline = previousBaseline,
        CurrentChange = currentChange,
        EvidencePreview = Truncate(evidence, 600),
        UsedAi = cached.UsedAi
    };

    private static ProjectContext StripChangeFields(ProjectContext c) => new()
    {
        ProjectName = c.ProjectName,
        Description = c.Description,
        TechStack = c.TechStack,
        Architecture = c.Architecture,
        Modules = c.Modules,
        Scenarios = c.Scenarios,
        Audience = c.Audience,
        DirectoryTree = c.DirectoryTree,
        PreviousBaseline = string.Empty,
        CurrentChange = string.Empty,
        EvidencePreview = c.EvidencePreview,
        UsedAi = c.UsedAi
    };

    private static string FirstNonEmpty(string a, string b) =>
        string.IsNullOrWhiteSpace(a) ? b : a;

    private static string Shorten(string s) =>
        s.Length >= 40 && s.All(Uri.IsHexDigit) ? s[..7] : s;

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";
}
