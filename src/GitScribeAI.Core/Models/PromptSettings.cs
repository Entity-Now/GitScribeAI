using GitScribeAI.Core.Prompts;

namespace GitScribeAI.Core.Models;

/// <summary>
/// 可用户自定义的双层 Prompt 模板。
/// </summary>
public sealed class PromptSettings
{
    public string Stage1System { get; set; } = PromptTemplates.DefaultStage1System;
    public string Stage1UserTemplate { get; set; } = PromptTemplates.DefaultStage1UserTemplate;
    public string Stage2System { get; set; } = PromptTemplates.DefaultStage2System;
    public string Stage2UserTemplate { get; set; } = PromptTemplates.DefaultStage2UserTemplate;

    public PromptSettings Clone() => new()
    {
        Stage1System = Stage1System,
        Stage1UserTemplate = Stage1UserTemplate,
        Stage2System = Stage2System,
        Stage2UserTemplate = Stage2UserTemplate
    };

    public void ResetToDefaults()
    {
        Stage1System = PromptTemplates.DefaultStage1System;
        Stage1UserTemplate = PromptTemplates.DefaultStage1UserTemplate;
        Stage2System = PromptTemplates.DefaultStage2System;
        Stage2UserTemplate = PromptTemplates.DefaultStage2UserTemplate;
    }
}
