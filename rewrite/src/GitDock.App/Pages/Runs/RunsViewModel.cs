using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Runs;

/// <summary>Actions: the runs of the open project's repository (ACT-01, ACT-02).</summary>
public sealed partial class RunsViewModel : PageViewModel
{
    private readonly IShellHost _host;

    /// <summary>The repository the rows were read from; actions always go to this one.</summary>
    private string? _repo;

    public RunsViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Actions";

    [ObservableProperty] private IReadOnlyList<ActionRun> _rows = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    [NotifyCanExecuteChangedFor(nameof(RerunCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(FailedLinesCommand))]
    [NotifyCanExecuteChangedFor(nameof(FullLogCommand))]
    private ActionRun? _selected;

    private bool CanRefresh() => !_host.IsBusy && _host.GitHubRepoFullName != null;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync()
    {
        if (_host.GitHubRepoFullName is not { } repo) return;
        ActionRunList? list = null;
        await _host.RunJobAsync("Read runs", () =>
        {
            list = new ActionRuns(GhClient.CreateRunner()).List(repo);
            return list.Message;
        });
        if (list is not { Ok: true }) return;
        _repo = repo;
        Rows = list.Runs;
    }

    private bool CanOpen() => Selected != null;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void Open() => _host.Launcher.OpenUrl($"https://github.com/{_repo}/actions/runs/{Selected!.Id}");

    private bool CanAct() => !_host.IsBusy && Selected != null;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task RerunAsync() => ActAsync("Run again", null, (a, repo, id) => a.Rerun(repo, id));

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task CancelAsync() => ActAsync("Cancel run", "Stop this run?", (a, repo, id) => a.Cancel(repo, id));

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task DeleteAsync() => ActAsync("Delete run", "Delete this run and its log for good?",
        (a, repo, id) => a.Delete(repo, id));

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task DownloadAsync()
    {
        if (_repo is not { } repo || Selected is not { } run) return;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "GitDock Builds");
        var folder = ActionRuns.FreeFolder(root, repo, run.Number);
        RepoActionResult? result = null;
        await _host.RunJobAsync("Download files", () =>
        {
            result = new ActionRuns(GhClient.CreateRunner()).Download(repo, run.Id, folder);
            return result.Message;
        });
        if (result is { Ok: true }) _host.Launcher.OpenFolder(folder);
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task FailedLinesAsync()
    {
        if (_repo is not { } repo || Selected is not { } run) return;
        await _host.RunJobAsync("Failed log", () => new ActionRuns(GhClient.CreateRunner()).FailedLines(repo, run.Id));
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task FullLogAsync()
    {
        if (_repo is not { } repo || Selected is not { } run) return;
        RepoActionResult? result = null;
        await _host.RunJobAsync("Full log", () =>
        {
            result = new ActionRuns(GhClient.CreateRunner()).FullLog(repo, run.Id);
            return result.Ok ? "Log read." : result.Message;
        });
        if (result is { Ok: true }) _host.Dialogs.ShowText($"{run.Workflow} #{run.Number}", result.Message);
    }

    private async Task ActAsync(string title, string? question, Func<ActionRuns, string, long, RepoManageResult> action)
    {
        if (_repo is not { } repo || Selected is not { } run) return;
        if (question != null && !await _host.Dialogs.ConfirmAsync(title,
                $"{question}\n{run.Workflow} #{run.Number} in {repo}", title))
            return;
        RepoManageResult? result = null;
        await _host.RunJobAsync(title, () =>
        {
            result = action(new ActionRuns(GhClient.CreateRunner()), repo, run.Id);
            return result.Message;
        });
        if (result is { Ok: true }) await RefreshAsync();
    }

    public override void OnSessionReset()
    {
        Rows = [];
        _repo = null;
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IShellHost.GitHubRepoFullName) && _host.GitHubRepoFullName != _repo)
            OnSessionReset();
        if (e.PropertyName is not (nameof(IShellHost.IsBusy) or nameof(IShellHost.GitHubRepoFullName))) return;
        RefreshCommand.NotifyCanExecuteChanged();
        RerunCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
        FailedLinesCommand.NotifyCanExecuteChanged();
        FullLogCommand.NotifyCanExecuteChanged();
    }
}
