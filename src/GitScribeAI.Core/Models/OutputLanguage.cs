namespace GitScribeAI.Core.Models;

/// <summary>
/// Release Notes / 摘要输出语言。
/// </summary>
public enum OutputLanguage
{
    /// <summary>简体中文（技术标识符仍保持原文）。</summary>
    Chinese = 0,

    /// <summary>English.</summary>
    English = 1
}

public static class OutputLanguageExtensions
{
    public static string ToCode(this OutputLanguage lang) => lang switch
    {
        OutputLanguage.English => "en",
        _ => "zh"
    };

    public static OutputLanguage FromCode(string? code) =>
        string.Equals(code, "en", StringComparison.OrdinalIgnoreCase)
        || string.Equals(code, "english", StringComparison.OrdinalIgnoreCase)
            ? OutputLanguage.English
            : OutputLanguage.Chinese;

    public static string DisplayName(this OutputLanguage lang) => lang switch
    {
        OutputLanguage.English => "English",
        _ => "中文"
    };
}
