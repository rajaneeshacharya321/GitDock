using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.App.ViewModels;
using GitDock.Core;

namespace GitDock.App.Pages.Pipeline;

/// <summary>Pipeline page: where the work stands (Working to Production), plus Promote and Undo release for Leads.</summary>
public sealed partial class PipelineViewModel : PageViewModel
{
    private readonly IShellHost _host;

    public PipelineViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Pipeline";

    /// <summary>The five stages (empty until "Read the pipeline" ran).</summary>
    public ObservableCollection<StageItem> Stages { get; } = new();

    private bool HasProject => _host.GitHubRepoFullName != null;

    /// <summary>True for Leads (and admins) with a project open; Promote and Undo re-check this against GitHub.</summary>
    public bool CanLead => !_host.IsBusy && HasProject && _host.Role is { } r && RolePolicy.CanPromote(r);

    private bool CanRead() => !_host.IsBusy && HasProject;

    private bool CanPromoteNow() => CanLead;

    public override void OnSessionReset() => Stages.Clear();

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task ReadPipelineAsync()
    {
        var name = _host.GitHubRepoFullName;
        if (name == null) return;
        PipelineBoard? board = null;
        await _host.RunJobAsync("Reading the pipeline", () =>
        {
            board = new Core.Pipeline(_host.Gh).Read(name);
            return $"Read the pipeline of {name}.";
        });
        if (board == null) return;
        Stages.Clear();
        foreach (var s in board.Stages) Stages.Add(new StageItem(s));
        foreach (var note in board.Notes) _host.AddLog(note);
    }

    /// <summary>Opens a release request from staging into the main branch (asks first; nothing is merged).</summary>
    [RelayCommand(CanExecute = nameof(CanPromoteNow))]
    private async Task PromoteAsync()
    {
        var name = _host.GitHubRepoFullName;
        var login = _host.Login;
        if (name == null) return;
        if (login == null) { _host.AddLog("Check the GitHub sign-in first."); return; }
        await _host.RunJobAsync("Opening the release request", () =>
        {
            var result = new Core.Pipeline(_host.Gh).Promote(name, login, DateTime.Now,
                def => _host.Dialogs.ConfirmFromBackground("Promote to production?",
                    $"Open a release request from staging into {def}?\n\nNothing is merged yet: it still needs approval.",
                    "Yes, open it"));
            return result.Outcome switch
            {
                PromoteOutcome.Opened => $"Opened a release request from staging. {result.Url}".Trim(),
                PromoteOutcome.AlreadyOpen => $"A release request is already open: {result.Url}",
                _ => "Cancelled. Nothing was opened.",
            };
        });
    }

    /// <summary>Opens a request that reverses the newest release (asks first; nothing is deleted).</summary>
    [RelayCommand(CanExecute = nameof(CanPromoteNow))]
    private async Task UndoReleaseAsync()
    {
        var name = _host.GitHubRepoFullName;
        var login = _host.Login;
        if (name == null) return;
        if (login == null) { _host.AddLog("Check the GitHub sign-in first."); return; }
        await _host.RunJobAsync("Opening the undo request", () =>
        {
            var result = new Core.Pipeline(_host.Gh).UndoRelease(name, login,
                (release, def) => _host.Dialogs.ConfirmFromBackground("Undo the newest release?",
                    $"Undo the newest release (#{release.Number}, {release.Title})?\n\nThis opens a request that reverses that release on {def}. Nothing is deleted. It still needs the approvals your club rules ask for before it goes live.",
                    "Yes, open it"));
            return result.Outcome switch
            {
                UndoOutcome.Opened => $"Opened an undo request. {result.Url}".Trim()
                    + " Staging still holds the undone changes: fix them or take them off staging before the next promote, or they will go live again.",
                UndoOutcome.AlreadyOpen => $"An undo request is already open: {result.Url}",
                _ => "Cancelled. Nothing was opened.",
            };
        });
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(IShellHost.IsBusy) or nameof(IShellHost.AccountText)
            or nameof(IShellHost.GitHubRepoFullName))) return;
        OnPropertyChanged(nameof(CanLead));
        ReadPipelineCommand.NotifyCanExecuteChanged();
        PromoteCommand.NotifyCanExecuteChanged();
        UndoReleaseCommand.NotifyCanExecuteChanged();
    }
}
