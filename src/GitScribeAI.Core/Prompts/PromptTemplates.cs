using GitScribeAI.Core.Analysis;
using GitScribeAI.Core.Models;

namespace GitScribeAI.Core.Prompts;

/// <summary>
/// 双层 AI 调度 + 分片/项目上下文的默认 Prompt 与占位符工具。
/// 支持 {language_instruction} / {key_terms}，强调保留技术标识符。
/// </summary>
public static class PromptTemplates
{
    public const string DefaultStage1System = """
        你是资深软件发布工程师。结合「项目上下文」从 Git Commit 与 Diff 提炼「发布说明风格」的一行摘要。
        规则：
        1. 只输出一行，格式：[Category] 摘要正文
        2. 写「用户/业务能感知的变化」，不要写实现细节清单。
        3. 禁止出现：源码路径、文件名（.cs/.vue/.tsx 等）、命名空间、项目目录。
        4. 不要罗列多个 DTO/实体/内部类名；用「产品评论」「参数绑定」等业务说法概括。
        5. 仅当存在关键重命名或公开能力名时保留原文：`旧` → `新`（如 `SetPoint` → `SetActual`）。
        6. 每条摘要最多 1–2 个反引号标识符；没有必要时可以一个都不用。
        7. 分类：Feature / Fix / Refactor / Docs / Perf / Chore / Other
        8. 遵守下方语言与术语规则。

        {language_instruction}
        """;

    public const string DefaultStage1UserTemplate = """
        ## 项目上下文
        {project_context}

        ## Commit
        - Hash: {hash}
        - Author: {author}
        - Date: {date}
        - Subject: {subject}
        - Body:
        {body}

        ## 可选关键标识符（仅在摘要中必要时引用；优先重命名）
        {key_terms}

        ## Diff
        ```
        {diff}
        ```

        请输出一行 [Category] 发布说明风格摘要。禁止写文件路径。
        """;

    public const string DefaultStage1ChunkSystem = """
        你是代码审阅助手。这是某次 commit 的 diff 分片（非完整）。
        规则：
        1. 用 1 句说明本分片改了什么能力/逻辑，面向发布说明而非 code review。
        2. 禁止写文件路径/文件名；重命名写成 `旧` → `新`。
        3. 不要猜测分片外内容。
        4. 遵守语言与术语规则。

        {language_instruction}
        """;

    public const string DefaultStage1ChunkUserTemplate = """
        ## 项目上下文
        {project_context}

        ## Commit
        - Hash: {hash}
        - Subject: {subject}

        ## 可选关键标识符
        {key_terms}

        ## Diff 分片 ({chunk_index}/{chunk_total}) · 模块提示: {chunk_label}
        ```
        {diff}
        ```

        请用 1 句概括本分片（无路径、少类型名堆砌）。
        """;

    public const string DefaultStage1MergeSystem = """
        你是资深软件发布工程师。将同一 commit 的多个分片摘要合并为一条发布说明。
        规则：
        1. 只输出一行：[Category] 摘要
        2. 合并去重；禁止文件路径；最多 1–2 个关键标识符。
        3. 重命名保留 `旧` → `新`。
        4. 遵守语言与术语规则。

        {language_instruction}
        """;

    public const string DefaultStage1MergeUserTemplate = """
        ## 项目上下文
        {project_context}

        ## Commit
        - Hash: {hash}
        - Subject: {subject}
        - Body: {body}

        ## 可选关键标识符
        {key_terms}

        ## 各分片摘要
        {chunk_summaries}

        请合并为一条 [Category] 发布说明风格摘要。
        """;

    public const string DefaultStage2System = """
        你是资深产品向技术写作。把零散 commit 摘要改写成专业、干净的 Release Notes。
        要求：
        1. 使用指定输出语言的 Markdown。
        2. {structure_instruction}
        3. **大力合并去重**：同一功能只保留 1 条 bullet；删除重复条目。
        4. **禁止**出现任何源码路径、文件名、`.vue/.cs/.tsx`、`src/`、组件文件名。
        5. **禁止**把多个 DTO/Service/方法名串成清单；用业务语言概括（可保留 1 个最关键的功能/API 名）。
        6. 关键重命名必须保留：`SetPoint` → `SetActual` 这类写法。
        7. 每条 bullet 一句完整话，说明「做了什么、对谁有用」。
        8. 琐碎语法/样式微调可合并为一条「界面与交互微调」或直接省略。
        9. 不要编造输入中没有的功能。
        10. 「技术说明」可选且不超过 2 句，仍禁止列文件。
        11. 遵守语言与术语规则。

        {language_instruction}
        """;

    public const string DefaultStage2UserTemplate = """
        ## 项目上下文
        {project_context}

        版本标签：{version}
        仓库：{repo}
        Commit 数量：{count}

        以下是阶段一摘要（可能偏实现细节）。请你**改写**为干净的发布说明：
        - 去掉文件路径与内部类型堆砌
        - 合并同类项
        - 仅保留必要的业务标识符/重命名

        {summaries}

        请输出完整 Release Notes（Markdown）。
        """;

    public const string DefaultProjectScanSystem = """
        你是产品与技术分析师。根据仓库目录结构、文档、工程清单与版本改动对比，推断项目画像。
        规则：
        1. 只依据给定材料，不要编造不存在的产品能力。
        2. 目录名非常重要：据此判断前端/后端/全栈/桌面/移动/运维。
        3. 结合「上一次基线」与「这一次改动」说明本轮变更侧重点（仍保持简短）。
        4. 项目名、模块名、技术专有名词保持原文，不要乱翻译。
        5. 输出语言遵守指令；键名（NAME/DESC/…）保持英文。
        6. 严格按下列键值格式输出（每行一项，不要其它内容）：
        NAME: <项目名>
        DESC: <一句话功能概述>
        STACK: <主要技术栈，逗号分隔>
        ARCH: <架构分层>
        MODULES: <主要模块/目录角色，逗号分隔>
        SCENE: <典型应用场景>
        AUDIENCE: <目标用户>
        CHANGE: <一句话概括：相对上一次，这一次主要改什么>

        {language_instruction}
        """;

    public const string DefaultProjectScanUserTemplate = """
        仓库路径名：{repo_name}

        下面材料包含：
        1) 多级目录树（用于判断前后端与模块）
        2) 版本改动对比（上一次基线 vs 这一次 commit 主题）
        3) README / 清单 / 配置等尽可能多的项目内容

        ## 收集到的材料
        {evidence}

        请按系统要求输出 NAME/DESC/STACK/ARCH/MODULES/SCENE/AUDIENCE/CHANGE。
        """;

    public static IReadOnlyList<PromptPlaceholderInfo> Stage1Placeholders { get; } =
    [
        new() { Token = "{project_context}", Description = "项目上下文", Scope = "阶段一 / 分片 / 汇总" },
        new() { Token = "{language_instruction}", Description = "输出语言 + 术语保留规则（运行时注入）", Scope = "各 System Prompt" },
        new() { Token = "{key_terms}", Description = "从 Diff 提取的关键标识符/重命名列表", Scope = "阶段一 / 分片 User" },
        new() { Token = "{structure_instruction}", Description = "Release Notes 章节结构（随语言变化）", Scope = "阶段二 System" },
        new() { Token = "{hash}", Description = "Commit 短哈希", Scope = "阶段一 User" },
        new() { Token = "{author}", Description = "作者姓名", Scope = "阶段一 User" },
        new() { Token = "{date}", Description = "提交时间 (ISO)", Scope = "阶段一 User" },
        new() { Token = "{subject}", Description = "Commit 标题", Scope = "阶段一 User" },
        new() { Token = "{body}", Description = "Commit 正文（可空）", Scope = "阶段一 User" },
        new() { Token = "{diff}", Description = "代码差异或当前分片内容", Scope = "阶段一 / 分片" },
        new() { Token = "{chunk_index}", Description = "当前分片序号（从 1 开始）", Scope = "分片 User" },
        new() { Token = "{chunk_total}", Description = "分片总数", Scope = "分片 User" },
        new() { Token = "{chunk_label}", Description = "分片标签（文件名等）", Scope = "分片 User" },
        new() { Token = "{chunk_summaries}", Description = "各分片摘要列表", Scope = "分片汇总 User" },
    ];

    public static IReadOnlyList<PromptPlaceholderInfo> Stage2Placeholders { get; } =
    [
        new() { Token = "{project_context}", Description = "项目上下文", Scope = "阶段二 User" },
        new() { Token = "{language_instruction}", Description = "输出语言 + 术语保留规则", Scope = "阶段二 System" },
        new() { Token = "{structure_instruction}", Description = "章节结构说明", Scope = "阶段二 System" },
        new() { Token = "{version}", Description = "当前要生成的版本号", Scope = "阶段二 System / User" },
        new() { Token = "{repo}", Description = "仓库文件夹名", Scope = "阶段二 User" },
        new() { Token = "{count}", Description = "Commit 数量", Scope = "阶段二 User" },
        new() { Token = "{summaries}", Description = "阶段一全部摘要列表", Scope = "阶段二 User" },
    ];

    public static IReadOnlyList<PromptPlaceholderInfo> AllPlaceholders { get; } =
        Stage1Placeholders.Concat(Stage2Placeholders)
            .GroupBy(p => p.Token)
            .Select(g => g.First())
            .ToList();

    public static string ApplyLanguage(string template, OutputLanguage language)
    {
        var langBlock = LanguageInstructions.Combined(language);
        var structure = LanguageInstructions.Stage2Structure(language)
            .Replace("{version}", "{version}", StringComparison.Ordinal);

        var t = template;
        if (!t.Contains("{language_instruction}", StringComparison.Ordinal))
            t = t.TrimEnd() + "\n\n{language_instruction}\n";

        return t
            .Replace("{language_instruction}", langBlock, StringComparison.Ordinal)
            .Replace("{structure_instruction}", structure, StringComparison.Ordinal);
    }

    public static string ApplyStage1User(
        string template,
        GitCommitInfo commit,
        string projectContext,
        string? keyTerms = null)
    {
        var terms = string.IsNullOrWhiteSpace(keyTerms)
            ? DiffTermExtractor.BuildTermsHint(commit.Diff)
            : keyTerms;
        if (string.IsNullOrWhiteSpace(terms))
            terms = "（无高价值重命名；请用业务语言概括，不要罗列文件/DTO）";

        var t = EnsurePlaceholder(template, "{project_context}", "## 项目上下文\n{project_context}\n\n");
        t = EnsurePlaceholder(t, "{key_terms}", "## 关键标识符\n{key_terms}\n\n");
        return t
            .Replace("{project_context}", projectContext, StringComparison.Ordinal)
            .Replace("{key_terms}", terms, StringComparison.Ordinal)
            .Replace("{hash}", commit.ShortHash, StringComparison.Ordinal)
            .Replace("{author}", commit.AuthorName, StringComparison.Ordinal)
            .Replace("{date}", commit.AuthoredAt.ToString("u"), StringComparison.Ordinal)
            .Replace("{subject}", commit.Subject, StringComparison.Ordinal)
            .Replace("{body}", string.IsNullOrWhiteSpace(commit.Body) ? "(empty)" : commit.Body, StringComparison.Ordinal)
            .Replace("{diff}", string.IsNullOrWhiteSpace(commit.Diff) ? "(no diff)" : commit.Diff, StringComparison.Ordinal);
    }

    public static string ApplyStage1ChunkUser(
        string template,
        GitCommitInfo commit,
        DiffChunk chunk,
        string projectContext,
        string? keyTerms = null)
    {
        var terms = string.IsNullOrWhiteSpace(keyTerms)
            ? DiffTermExtractor.BuildTermsHint(chunk.Content)
            : keyTerms;
        if (string.IsNullOrWhiteSpace(terms))
            terms = "(无自动提取标识符)";

        var t = EnsurePlaceholder(template, "{key_terms}", "## 关键标识符\n{key_terms}\n\n");
        return t
            .Replace("{project_context}", projectContext, StringComparison.Ordinal)
            .Replace("{key_terms}", terms, StringComparison.Ordinal)
            .Replace("{hash}", commit.ShortHash, StringComparison.Ordinal)
            .Replace("{subject}", commit.Subject, StringComparison.Ordinal)
            .Replace("{chunk_index}", (chunk.Index + 1).ToString(), StringComparison.Ordinal)
            .Replace("{chunk_total}", chunk.Total.ToString(), StringComparison.Ordinal)
            .Replace("{chunk_label}", chunk.Label, StringComparison.Ordinal)
            .Replace("{diff}", chunk.Content, StringComparison.Ordinal);
    }

    public static string ApplyStage1MergeUser(
        string template,
        GitCommitInfo commit,
        IReadOnlyList<string> chunkSummaries,
        string projectContext,
        string? keyTerms = null)
    {
        var terms = string.IsNullOrWhiteSpace(keyTerms)
            ? DiffTermExtractor.BuildTermsHint(commit.Diff)
            : keyTerms;
        if (string.IsNullOrWhiteSpace(terms))
            terms = "(无自动提取标识符)";

        var lines = chunkSummaries.Select((s, i) => $"{i + 1}. {s}");
        var t = EnsurePlaceholder(template, "{key_terms}", "## 关键标识符\n{key_terms}\n\n");
        return t
            .Replace("{project_context}", projectContext, StringComparison.Ordinal)
            .Replace("{key_terms}", terms, StringComparison.Ordinal)
            .Replace("{hash}", commit.ShortHash, StringComparison.Ordinal)
            .Replace("{subject}", commit.Subject, StringComparison.Ordinal)
            .Replace("{body}", string.IsNullOrWhiteSpace(commit.Body) ? "(empty)" : commit.Body, StringComparison.Ordinal)
            .Replace("{chunk_summaries}", string.Join(Environment.NewLine, lines), StringComparison.Ordinal);
    }

    public static string ApplyStage2System(string template, string version, OutputLanguage language)
    {
        var t = ApplyLanguage(template, language);
        return t.Replace("{version}", version, StringComparison.Ordinal);
    }

    public static string ApplyStage2User(
        string template,
        string version,
        string repo,
        IReadOnlyList<CommitSummary> summaries,
        string projectContext)
    {
        var lines = summaries.Select((s, i) =>
            $"{i + 1}. [{s.ShortHash}] {(s.IsError ? $"(分析失败) {s.OriginalSubject}" : s.Summary)}");

        var t = EnsurePlaceholder(template, "{project_context}", "## 项目上下文\n{project_context}\n\n");
        return t
            .Replace("{project_context}", projectContext, StringComparison.Ordinal)
            .Replace("{version}", version, StringComparison.Ordinal)
            .Replace("{repo}", repo, StringComparison.Ordinal)
            .Replace("{count}", summaries.Count.ToString(), StringComparison.Ordinal)
            .Replace("{summaries}", string.Join(Environment.NewLine, lines), StringComparison.Ordinal);
    }

    private static string EnsurePlaceholder(string template, string token, string prefixIfMissing) =>
        template.Contains(token, StringComparison.Ordinal)
            ? template
            : prefixIfMissing + template;

    public static string ApplyProjectScanUser(string template, string repoName, string evidence) =>
        template
            .Replace("{repo_name}", repoName, StringComparison.Ordinal)
            .Replace("{evidence}", evidence, StringComparison.Ordinal);

    public static string ApplyProjectScanSystem(string template, OutputLanguage language) =>
        ApplyLanguage(template, language);
}
