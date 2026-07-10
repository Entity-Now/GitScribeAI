namespace GitScribeAI.Core.Models;

/// <summary>
/// Git 标签（历史版本）信息。
/// </summary>
public sealed class GitTagInfo
{
    public required string Name { get; init; }
    public required string CommitHash { get; init; }
    public required string ShortHash { get; init; }
    public string Message { get; init; } = string.Empty;
    public DateTimeOffset? TaggedAt { get; init; }

    public string DisplayText =>
        string.IsNullOrWhiteSpace(Message)
            ? $"{Name}  ({ShortHash})"
            : $"{Name}  ({ShortHash})  {Truncate(Message, 60)}";

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";
}
