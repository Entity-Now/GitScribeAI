using GitScribeAI.Core.Models;

namespace GitScribeAI.Core.Prompts;

/// <summary>
/// 按输出语言生成可注入 Prompt 的指令块。
/// </summary>
public static class LanguageInstructions
{
    /// <summary>
    /// 选择性保留术语：关键重命名/领域概念保留原文，禁止堆砌文件路径与内部类型。
    /// </summary>
    public const string PreserveTermsBlock = """
        【术语与写法规则 — 必须遵守】
        A. 要保留的（原文 + 反引号）：
           - 对用户/业务有意义的名称：功能名、公开 API、关键参数/属性的重命名。
           - 重命名必须写成 `旧名` → `新名`（禁止翻译成中文意译）。
             正确：将 `SetPoint` 重命名为 `SetActual`
             错误：将设定点改为实际值 / 优化了参数命名
        B. 不要写进发布说明的（实现噪音）：
           - 完整源码路径、文件名（如 `RAFCS.VueCodes/src/.../Foo.vue`、`SqlSugarExtensions.cs`）
           - 内部 DTO/实体/类名堆砌（如一长串 `XxxCreateInput`、`XxxDto`、`XxxUpdateInput`）
           - 语法琐事（多余 `});`、格式化、无用户影响的小改动）
           - 命名空间、项目文件夹名
        C. 写法：
           - 用「用户能感知的结果」叙述；每条最多带 1–2 个关键标识符，不要清单式罗列类型。
           - 同一改动不要在多个分类重复出现。
        """;

    public const string ReleaseNotesStyleBlock = """
        【Release Notes 风格】
        1. 面向发布说明读者（产品/测试/协作方），不是 code review 评论。
        2. 合并同类 commit：同一功能多条摘要合并成 1 条 bullet。
        3. 禁止出现：文件路径、`.vue/.cs/.tsx` 文件名、`src/`、`Views/` 等目录。
        4. 避免「更新了某某文件中的某某属性」句式；改为「调整了…功能/交互/逻辑」。
        5. 技术说明小节若写，只 1–3 句概括主题，不要再列文件。
        """;

    public static string For(OutputLanguage language) => language switch
    {
        OutputLanguage.English => """
            【Output language】
            Write user-facing release notes in clear English.
            Keep only essential code identifiers in original spelling (never translate them).
            Category tags: Feature / Fix / Refactor / Docs / Perf / Chore / Other.
            """,
        _ => """
            【输出语言】
            面向用户的 Release Notes 使用简洁、专业的简体中文。
            仅对关键业务/API/重命名标识符保留英文原文（禁止翻译）；其余用中文说清楚「改了什么能力」。
            分类标签仍用英文：Feature / Fix / Refactor / Docs / Perf / Chore / Other。
            """
    };

    public static string Stage2Structure(OutputLanguage language) => language switch
    {
        OutputLanguage.English => """
            Structure (Markdown):
            # {version}
            ## ✨ Features
            ## 🐛 Fixes
            ## ♻️ Refactor / Perf
            ## 📦 Other (Chore / Docs / Other)
            Omit empty sections. Prefer 3–8 bullets total for a typical release; merge aggressively.
            """,
        _ => """
            结构固定为 Markdown：
            # {version}
            ## ✨ 新功能 (Features)
            ## 🐛 修复 (Fixes)
            ## ♻️ 重构与优化 (Refactor / Perf)
            ## 📦 其他 (Chore / Docs / Other)
            若某分类无内容则省略。典型版本建议总共 3–8 条 bullet，积极合并同类项。
            """
    };

    public static string Combined(OutputLanguage language) =>
        For(language).Trim()
        + "\n\n" + PreserveTermsBlock.Trim()
        + "\n\n" + ReleaseNotesStyleBlock.Trim();
}
