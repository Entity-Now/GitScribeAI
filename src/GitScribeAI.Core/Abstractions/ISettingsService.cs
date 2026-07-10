using GitScribeAI.Core.Models;

namespace GitScribeAI.Core.Abstractions;

/// <summary>
/// 应用配置的加载/保存；对应 appsettings.json。
/// </summary>
public interface ISettingsService
{
    /// <summary>配置文件完整路径。</summary>
    string FilePath { get; }

    AppSettings Load();

    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);

    /// <summary>强制从磁盘重新加载并刷新缓存。</summary>
    AppSettings Reload();
}
