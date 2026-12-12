using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Gists;

/// <summary>The signed-in person's gists (GIST-01).</summary>
public sealed partial class GistsViewModel : PageViewModel
{
    private readonly IShellHost _host;

    public GistsViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Gists";

    [ObservableProperty] private IReadOnlyList<GistRow> _rows = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloneCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveDescriptionCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private GistRow? _selected;

    /// <summary>The description box of the picked gist.</summary>
    [ObservableProperty] private string _description = "";

    // New gist form
    [ObservableProperty] private string _newDescription = "";
    [ObservableProperty] private string _newFileName = "notes.txt";
    [ObservableProperty] private string _newContent = "";
    [ObservableProperty] private bool _newPublic;

    private bool CanRead() => !_host.IsBusy;

    private bool CanPick() => !_host.IsBusy && Selected != null;

    partial void OnSelectedChanged(GistRow? value) => Description = value?.Description ?? "";

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task RefreshAsync()
    {
        GistList? list = null;
        await _host.RunJobAsync("Read gists", () =>
        {
            list = new GistActions(GhClient.CreateRunner()).List();
            return list.Message;
        });
        if (list is not { Ok: true }) return;
        Rows = list.Rows;
        Selected = null;
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private void Open()
    {
        if (Selected is { Url.Length: > 0 } row) _host.Launcher.OpenUrl(row.Url);
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task CreateAsync()
    {
        var (description, name, content, isPublic) = (NewDescription, NewFileName, NewContent, NewPublic);
        if (await ActAsync("Create gist", a => a.Create(description, name, content, isPublic)) is not { Ok: true }) return;
        NewDescription = "";
        NewContent = "";
        NewPublic = false;
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task CloneAsync()
    {
        if (Selected is not { } row) return;
        if (await _host.Dialogs.PickFolderAsync("Where to save the gist") is not { } parent) return;
        await ActAsync("Clone gist", a => a.Clone(row.Id, parent));
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task SaveDescriptionAsync()
    {
        if (Selected is not { } row) return;
        var text = Description;
        if (await ActAsync("Save description", a => a.SetDescription(row.Id, text)) is { Ok: true }) await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task DeleteAsync()
    {
        if (Selected is not { } row) return;
        if (!await _host.Dialogs.ConfirmAsync("Delete gist", $"Delete the gist \"{row.Line}\" for good? This cannot be undone.", "Delete")) return;
        if (await ActAsync("Delete gist", a => a.Delete(row.Id)) is { Ok: true }) await RefreshAsync();
    }

    private async Task<RepoManageResult?> ActAsync(string title, Func<GistActions, RepoManageResult> act)
    {
        RepoManageResult? result = null;
        await _host.RunJobAsync(title, () =>
        {
            result = act(new GistActions(GhClient.CreateRunner()));
            return result.Message;
        });
        return result;
    }

    public override void OnSessionReset()
    {
        Rows = [];
        Selected = null;
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IShellHost.IsBusy)) return;
        RefreshCommand.NotifyCanExecuteChanged();
        CreateCommand.NotifyCanExecuteChanged();
        OpenCommand.NotifyCanExecuteChanged();
        CloneCommand.NotifyCanExecuteChanged();
        SaveDescriptionCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }
}
