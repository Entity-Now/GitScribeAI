using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using GitScribeAI.Desktop.ViewModels;
using GitScribeAI.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace GitScribeAI.Desktop.Services;

public sealed class AvaloniaDialogService : IDialogService
{
    private readonly IServiceProvider _services;

    public AvaloniaDialogService(IServiceProvider services)
    {
        _services = services;
    }

    public async Task ShowSettingsAsync()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        var owner = desktop.MainWindow;
        var vm = _services.GetRequiredService<SettingsViewModel>();
        var window = new SettingsWindow
        {
            DataContext = vm
        };

        if (owner is not null)
            await window.ShowDialog(owner).ConfigureAwait(true);
        else
            window.Show();
    }
}
