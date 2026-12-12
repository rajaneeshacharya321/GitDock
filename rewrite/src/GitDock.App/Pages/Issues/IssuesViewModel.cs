using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Issues;

/// <summary>Issues and pull requests of the open project's repository (ISS-01).</summary>
public sealed partial class IssuesViewModel : PageViewModel
{
    private readonly IShellHost _host;

    /// <summary>The repository and kind the rows were read from; actions on a picked row go to these.</summary>
    private string? _repo;

    private IssueKind _rowsKind;

    public IssuesViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Issues & pull requests";

    public IReadOnlyList<string> Kinds { get; } = ["Issues", "Pull requests"];

    public IReadOnlyList<string> States => IssueActions.States;

    [ObservableProperty] private int _kindIndex;

    [ObservableProperty] private string _state = "open";

    [ObservableProperty] private IReadOnlyList<IssueRow> _rows = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyLinkCommand))]
    private IssueRow? _selected;

    private IssueKind Kind => KindIndex == 1 ? IssueKind.PullRequest : IssueKind.Issue;

    private bool CanRead() => !_host.IsBusy && _host.GitHubRepoFullName != null;

    private bool CanPick() => !_host.IsBusy && Selected != null && _repo != null;

    partial void OnKindIndexChanged(int value) => _ = RefreshIfShownAsync();

    partial void OnStateChanged(string value) => _ = RefreshIfShownAsync();

    /// <summary>A change of the drop-downs reads the list again, but only after the person has read it once.</summary>
    private async Task RefreshIfShownAsync()
    {
        if (_repo == null || !CanRead()) return;
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task RefreshAsync()
    {
        if (_host.GitHubRepoFullName is not { } repo) return;
        var (kind, state) = (Kind, State);
        IssueList? list = null;
        await _host.RunJobAsync(kind == IssueKind.PullRequest ? "Read pull requests" : "Read issues", () =>
        {
            list = new IssueActions(GhClient.CreateRunner()).List(repo, kind, state);
            return list.Message;
        });
        if (list is not { Ok: true }) return;
        _repo = repo;
        _rowsKind = kind;
        Rows = list.Rows;
        Selected = null;
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private void Open()
    {
        if (_host.GitHubRepoFullName is not { } repo) return;
        _host.Launcher.OpenUrl(Selected is { } row && _repo == repo
            ? IssueActions.Link(repo, _rowsKind, row.Number)
            : IssueActions.Link(repo, Kind, null));
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task CopyLinkAsync()
    {
        if (_repo is not { } repo || Selected is not { } row) return;
        var ok = await _host.Dialogs.CopyTextAsync(IssueActions.Link(repo, _rowsKind, row.Number));
        _host.AddLog(ok ? "Link copied." : "Could not copy the link.");
    }

    public override void OnSessionReset()
    {
        Rows = [];
        Selected = null;
        _repo = null;
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IShellHost.GitHubRepoFullName) && _host.GitHubRepoFullName != _repo)
            OnSessionReset();
        if (e.PropertyName is not (nameof(IShellHost.IsBusy) or nameof(IShellHost.GitHubRepoFullName))) return;
        RefreshCommand.NotifyCanExecuteChanged();
        OpenCommand.NotifyCanExecuteChanged();
        CopyLinkCommand.NotifyCanExecuteChanged();
    }
}
