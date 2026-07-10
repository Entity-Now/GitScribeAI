using CommunityToolkit.Mvvm.ComponentModel;
using GitScribeAI.Core.Models;

namespace GitScribeAI.Desktop.ViewModels;

/// <summary>
/// Since/Until 下拉列表中的单条 commit 展示项。
/// </summary>
public partial class CommitListItemViewModel : ObservableObject
{
    public CommitListItemViewModel(GitCommitInfo? commit, bool isNone = false)
    {
        IsNone = isNone;
        if (commit is null || isNone)
        {
            Hash = string.Empty;
            ShortHash = string.Empty;
            Subject = string.Empty;
            AuthorName = string.Empty;
            DisplayPrimary = isNone ? "（不限制）" : string.Empty;
            DisplaySecondary = string.Empty;
            return;
        }

        Hash = commit.Hash;
        ShortHash = commit.ShortHash;
        Subject = commit.Subject;
        AuthorName = commit.AuthorName;
        AuthoredAt = commit.AuthoredAt;
        DisplayPrimary = $"{commit.ShortHash}  {commit.Subject}";
        DisplaySecondary = $"{commit.AuthoredAt:yyyy-MM-dd HH:mm}  ·  {commit.AuthorName}";
    }

    public bool IsNone { get; }
    public string Hash { get; }
    public string ShortHash { get; }
    public string Subject { get; }
    public string AuthorName { get; }
    public DateTimeOffset AuthoredAt { get; }
    public string DisplayPrimary { get; }
    public string DisplaySecondary { get; }

    /// <summary>写入 Since/Until 的 ref 值。</summary>
    public string? RefValue => IsNone ? null : Hash;
}
