using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Activity;

/// <summary>The saved activity log (LOG-01).</summary>
public sealed partial class ActivityViewModel : PageViewModel
{
    private readonly IShellHost _host;
    private readonly ActivityLog _log;

    public ActivityViewModel(IShellHost host, ActivityLog log)
    {
        _host = host;
        _log = log;
    }

    public override string Title => "Activity";

    [ObservableProperty] private IReadOnlyList<string> _lines = [];

    /// <summary>Reads the file again each time the page is shown.</summary>
    public override Task OnShownAsync()
    {
        Refresh();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void Refresh() => Lines = _log.Newest();

    [RelayCommand]
    private void OpenFolder()
    {
        Directory.CreateDirectory(_log.Folder);
        _host.Launcher.OpenFolder(_log.Folder);
    }

    [RelayCommand]
    private async Task CopyAsync()
    {
        // Oldest first reads naturally when pasted.
        var ok = await _host.Dialogs.CopyTextAsync(string.Join('\n', Lines.Reverse()));
        _host.AddLog(ok ? "Activity copied." : "Could not copy the activity.");
    }
}
