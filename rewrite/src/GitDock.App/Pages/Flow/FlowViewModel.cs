using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.App.ViewModels;
using GitDock.Core;

namespace GitDock.App.Pages.Flow;

/// <summary>Simple flow: start a task, get the latest, tick files, save, send to GitHub, send for review.</summary>
public sealed partial class FlowViewModel : PageViewModel
{
    private readonly IShellHost _host;
    private bool _loading;

    public FlowViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
        LoadChanges();
    }

    public override string Title => "Simple flow";

    /// <summary>Changed files, each with a checkbox for "part of the next save".</summary>
    public ObservableCollection<ChangeItem> Changes { get; } = new();

    /// <summary>The name typed for a new task (optional).</summary>
    [ObservableProperty]
    private string _taskName = "";

    /// <summary>The message typed for a save.</summary>
    [ObservableProperty]
    private string _commitMessage = "";

    /// <summary>The title typed for a review request (empty: the branch name is used).</summary>
    [ObservableProperty]
    private string _reviewTitle = "";

    private bool CanRun() => _host.CanAct;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task StartTaskAsync()
    {
        var typed = TaskName;
        var started = false;
        await _host.RunProjectJobAsync("Starting the task", repo =>
        {
            var actions = new GitActions(_host.Git, repo);
            actions.Fetch(out _); // offline is fine: it then starts from what the computer knows
            var branch = actions.StartTask(typed, repo.BaseBranch(), DateTime.Now);
            started = true;
            return $"Started task branch '{branch}'.";
        });
        if (started) TaskName = "";
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task GetLatestAsync() => _host.RunProjectJobAsync("Getting the latest", repo =>
    {
        var actions = new GitActions(_host.Git, repo);
        if (!actions.Fetch(out var why)) return "Could not reach GitHub: " + why;
        return actions.GetLatest(repo.BaseBranch()).Message;
    });

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task CommitAllAsync()
    {
        var message = CommitMessage.Trim();
        if (message.Length == 0) { _host.AddLog("Type a message for the commit first."); return; }
        var saved = false;
        await _host.RunProjectJobAsync("Saving the changes", repo =>
        {
            var id = new GitActions(_host.Git, repo).CommitAll(message);
            if (id == null) return "Nothing to save.";
            saved = true;
            return $"Saved as {id[..Math.Min(7, id.Length)]}: {message}";
        });
        if (saved) CommitMessage = "";
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task CommitCheckedAsync()
    {
        var message = CommitMessage.Trim();
        if (message.Length == 0) { _host.AddLog("Type a message for the commit first."); return; }
        var saved = false;
        await _host.RunProjectJobAsync("Saving the checked files", repo =>
        {
            var id = new GitActions(_host.Git, repo).CommitStaged(message);
            if (id == null) return "No file is checked, so nothing was saved.";
            saved = true;
            return $"Saved as {id[..Math.Min(7, id.Length)]}: {message}";
        });
        if (saved) CommitMessage = "";
    }

    /// <summary>Sends the current branch to GitHub. Refuses shared branches (main, staging, ...).</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task PushAsync() => _host.RunProjectJobAsync("Sending to GitHub", repo =>
    {
        var branch = repo.CurrentBranch();
        if (branch == null) return "There is no branch to send.";
        if (TaskRules.IsSharedBranch(branch, repo.BaseBranch()))
            return $"'{branch}' is a shared branch, so it is not sent directly. Start a task first.";
        new GitActions(_host.Git, repo).Push(branch);
        return $"Sent '{branch}' to GitHub.";
    });

    /// <summary>Sends the task branch to GitHub and opens a review request into the base branch (once).</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task SendForReviewAsync()
    {
        var typedTitle = ReviewTitle;
        return _host.RunProjectJobAsync("Sending for review", repo =>
        {
            var branch = repo.CurrentBranch();
            if (branch == null) return "There is no branch to send.";
            var baseBranch = repo.BaseBranch();
            if (TaskRules.IsSharedBranch(branch, baseBranch))
                return $"'{branch}' is a shared branch. Start a task first, then send that for review.";
            var name = repo.GitHubRepo();
            if (name == null) return "This project has no GitHub origin.";

            new GitActions(_host.Git, repo).Push(branch);
            var existing = _host.Gh.FindOpenPullRequest(name, branch);
            if (existing != null) return $"Sent '{branch}'. Review request #{existing.Number} already exists: {existing.Url}";

            var title = string.IsNullOrWhiteSpace(typedTitle) ? branch : typedTitle.Trim();
            var url = _host.Gh.CreatePullRequest(name, branch, baseBranch, title, "Sent from GitDock.");
            return $"Sent '{branch}' for review into '{baseBranch}'. {url}".Trim();
        });
    }

    private void LoadChanges()
    {
        _loading = true;
        try
        {
            Changes.Clear();
            foreach (var e in _host.ChangedFiles)
                Changes.Add(new ChangeItem(e.Path, $"{e.Index}{e.WorkTree}", e.IsStaged, OnStageToggled));
        }
        finally { _loading = false; }
    }

    private void OnStageToggled(ChangeItem item, bool staged)
    {
        if (_loading) return;
        _ = _host.RunProjectJobAsync(staged ? "Collecting" : "Taking out", repo =>
        {
            var actions = new GitActions(_host.Git, repo);
            if (staged) actions.Stage(item.Path); else actions.Unstage(item.Path);
            return $"{(staged ? "Collected" : "Took out")} {item.Path}.";
        });
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IShellHost.ChangedFiles)) LoadChanges();
        if (e.PropertyName is not (nameof(IShellHost.CanAct) or nameof(IShellHost.IsBusy))) return;
        StartTaskCommand.NotifyCanExecuteChanged();
        GetLatestCommand.NotifyCanExecuteChanged();
        CommitAllCommand.NotifyCanExecuteChanged();
        CommitCheckedCommand.NotifyCanExecuteChanged();
        PushCommand.NotifyCanExecuteChanged();
        SendForReviewCommand.NotifyCanExecuteChanged();
    }
}
