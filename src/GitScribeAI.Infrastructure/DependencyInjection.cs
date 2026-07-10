using GitScribeAI.Core.Abstractions;
using GitScribeAI.Infrastructure.Ai;
using GitScribeAI.Infrastructure.Config;
using GitScribeAI.Infrastructure.Git;
using GitScribeAI.Infrastructure.Project;
using Microsoft.Extensions.DependencyInjection;

namespace GitScribeAI.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// 注册 Infrastructure 层服务（Git / AI / Settings / 项目上下文 / Diff 分片）。
    /// </summary>
    public static IServiceCollection AddGitScribeInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<ISettingsService, JsonSettingsService>();
        services.AddSingleton<IDiffTruncator, DiffTruncator>();
        services.AddSingleton<IDiffChunker, DiffChunker>();
        services.AddSingleton<IGitService, GitCliService>();
        services.AddSingleton<IChatCompletionService, OpenAiChatCompletionService>();
        services.AddSingleton<IProjectContextService, ProjectContextService>();
        services.AddSingleton<IAiOrchestrator, AiOrchestrator>();

        services.AddHttpClient("OpenAI")
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = true
            });

        return services;
    }
}
