using CommunityToolkit.Mvvm.ComponentModel;
using GitScribeAI.Core.Models;

namespace GitScribeAI.Desktop.ViewModels;

public partial class TagListItemViewModel : ObservableObject
{
    public TagListItemViewModel(GitTagInfo tag)
    {
        Name = tag.Name;
        ShortHash = tag.ShortHash;
        CommitHash = tag.CommitHash;
        Message = tag.Message;
        TaggedAt = tag.TaggedAt;
        DisplayPrimary = tag.Name;
        DisplaySecondary = tag.TaggedAt is { } t
            ? $"{tag.ShortHash}  ·  {t:yyyy-MM-dd}  ·  {Truncate(tag.Message, 50)}"
            : $"{tag.ShortHash}  ·  {Truncate(tag.Message, 50)}";
    }

    public string Name { get; }
    public string ShortHash { get; }
    public string CommitHash { get; }
    public string Message { get; }
    public DateTimeOffset? TaggedAt { get; }
    public string DisplayPrimary { get; }
    public string DisplaySecondary { get; }

    private static string Truncate(string s, int max) =>
        string.IsNullOrEmpty(s) ? string.Empty : s.Length <= max ? s : s[..max] + "…";
}
