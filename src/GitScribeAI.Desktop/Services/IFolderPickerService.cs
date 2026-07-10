namespace GitScribeAI.Desktop.Services;

public interface IFolderPickerService
{
    Task<string?> PickFolderAsync(string? title = null);
}
