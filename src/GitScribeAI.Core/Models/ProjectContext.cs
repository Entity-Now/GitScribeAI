namespace GitScribeAI.Core.Models;

/// <summary>
/// 仓库级项目上下文：结构扫描 + 改动对比，注入后续 Prompt。
/// </summary>
public sealed class ProjectContext
{
    public string ProjectName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string TechStack { get; init; } = string.Empty;
    public string Scenarios { get; init; } = string.Empty;
    public string Audience { get; init; } = string.Empty;

    /// <summary>架构分层提示：前端/后端/全栈/移动端/工具等。</summary>
    public string Architecture { get; init; } = string.Empty;

    /// <summary>主要模块/目录角色说明。</summary>
    public string Modules { get; init; } = string.Empty;

    /// <summary>目录树摘要（名称结构，利于区分前后端）。</summary>
    public string DirectoryTree { get; init; } = string.Empty;

    /// <summary>上一次基线（Since / 上一 Tag）。</summary>
    public string PreviousBaseline { get; init; } = string.Empty;

    /// <summary>本次改动范围与主题（Until / 版本 / commit 列表）。</summary>
    public string CurrentChange { get; init; } = string.Empty;

    /// <summary>本地收集的证据摘要，供 UI 调试。</summary>
    public string EvidencePreview { get; init; } = string.Empty;

    public bool UsedAi { get; init; }

    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(ProjectName)
        && string.IsNullOrWhiteSpace(Description)
        && string.IsNullOrWhiteSpace(TechStack)
        && string.IsNullOrWhiteSpace(DirectoryTree);

    /// <summary>写入 Prompt 的文本块（适合小模型，尽量信息密度高）。</summary>
    public string ToPromptBlock()
    {
        if (IsEmpty && string.IsNullOrWhiteSpace(CurrentChange))
            return "(项目上下文未知)";

        return $"""
            - 项目名称: {OrDash(ProjectName)}
            - 功能概述: {OrDash(Description)}
            - 技术栈: {OrDash(TechStack)}
            - 架构分层: {OrDash(Architecture)}
            - 主要模块: {OrDash(Modules)}
            - 应用场景: {OrDash(Scenarios)}
            - 目标用户: {OrDash(Audience)}
            - 目录结构:
            {Indent(OrDash(DirectoryTree))}
            - 上一次(基线): {OrDash(PreviousBaseline)}
            - 这一次(改动): {OrDash(CurrentChange)}
            """.Trim();
    }

    private static string OrDash(string s) =>
        string.IsNullOrWhiteSpace(s) ? "—" : s.Trim();

    private static string Indent(string s)
    {
        if (string.IsNullOrWhiteSpace(s) || s == "—")
            return "  —";
        return string.Join('\n', s.Split('\n').Select(l => "  " + l));
    }
}
