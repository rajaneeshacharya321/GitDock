using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.History;

/// <summary>History &amp; Branches: status, fetch, pull, push, undo, the branch box and the tag box (HIST-01, HIST-02).</summary>
public sealed partial class HistoryViewModel : PageViewModel
{
    private readonly IShellHost _host;

    public HistoryViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "History & Branches";

    /// <summary>The local branches of the open project, for the branch list.</summary>
    public ObservableCollection<string> Branches { get; } = new();

    /// <summary>The recent commits of the current branch, newest first (the commit table).</summary>
    public ObservableCollection<CommitRow> Commits { get; } = new();

    /// <summary>The branch picked in the list (used by Switch to, Merge in and Delete).</summary>
    [ObservableProperty]
    private string? _selectedBranch;

    /// <summary>The name typed for a new branch.</summary>
    [ObservableProperty]
    private string _newBranchName = "";

    /// <summary>The tag typed for Delete tag.</summary>
    [ObservableProperty]
    private string _tagName = "";

    /// <summary>The last status or tag list that was asked for.</summary>
    [ObservableProperty]
    private string _output = "";

    public override Task OnShownAsync() => RefreshBranchesAsync();

    public override void OnSessionReset()
    {
        Branches.Clear();
        Commits.Clear();
        SelectedBranch = null;
        Output = "";
    }

    private bool CanRun() => _host.CanAct;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RefreshBranchesAsync()
    {
        Snapshot? snap = null;
        return Apply(_host.RunProjectJobAsync("Reading the branches and history", repo =>
        {
            snap = Snapshot.Read(repo, _host);
            return $"Found {snap.Branches.Count} branch(es) and {snap.Commits.Count} recent commit(s).";
        }), () => Show(snap));
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task ShowStatusAsync()
    {
        string? text = null;
        var ok = await _host.RunProjectJobAsync("Reading the status", repo =>
        {
            text = new GitBranchActions(_host.Git, repo).StatusText();
            return "Status read.";
        });
        if (ok && text != null) Output = text;
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task FetchAsync() => Act("Fetching from GitHub", a => a.Fetch());

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task PullAsync() => Act("Pulling from GitHub", a => a.Pull(), refresh: true);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task PushAsync() => Act("Sending to GitHub", a => a.Push());

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task UndoLastCommitAsync()
    {
        if (!await _host.Dialogs.ConfirmAsync("Undo the last commit?",
                "The last commit is taken back. Your file changes stay, ready to be saved again.", "Undo commit")) return;
        await Act("Undoing the last commit", a => a.UndoLastCommit(), refresh: true);
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task CheckoutAsync()
    {
        var branch = SelectedBranch ?? "";
        return Act("Switching branch", a => a.Checkout(branch), refresh: true);
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task NewBranchAsync()
    {
        var name = NewBranchName;
        var created = false;
        await Act("Creating the branch", a =>
        {
            var r = a.NewBranch(name);
            created = r.Ok;
            return r;
        }, refresh: true);
        if (created) NewBranchName = "";
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task MergeAsync()
    {
        var branch = SelectedBranch ?? "";
        if (branch.Length == 0) { _host.AddLog("Choose a branch in the list first."); return; }
        if (!await _host.Dialogs.ConfirmAsync($"Merge '{branch}' into this branch?",
                "If the two branches changed the same lines, the merge is cancelled and nothing changes.", "Merge")) return;
        await Act("Merging", a => a.Merge(branch), refresh: true);
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task DeleteBranchAsync()
    {
        var branch = SelectedBranch ?? "";
        if (branch.Length == 0) { _host.AddLog("Choose a branch in the list first."); return; }
        if (!await _host.Dialogs.ConfirmAsync($"Delete branch '{branch}'?",
                "Only the copy on this computer is deleted, and only if its work is already merged.", "Delete branch")) return;
        await Act("Deleting the branch", a => a.DeleteBranch(branch), refresh: true);
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task ShowTagsAsync()
    {
        string? text = null;
        var ok = await _host.RunProjectJobAsync("Reading the tags", repo =>
        {
            text = new GitBranchActions(_host.Git, repo).TagsText();
            return "Tags read.";
        });
        if (ok && text != null) Output = text.Length == 0 ? "This project has no tags yet." : text;
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task PushAllTagsAsync()
    {
        if (!await _host.Dialogs.ConfirmAsync("Send all tags to GitHub?",
                "Every tag of this project that GitHub does not have yet is sent.", "Send tags")) return;
        await Act("Sending the tags", a => a.PushAllTags());
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task DeleteTagAsync()
    {
        var name = TagName.Trim();
        if (!GitBranchActions.IsValidName(name)) { _host.AddLog("Type the tag name to delete."); return; }
        if (!await _host.Dialogs.ConfirmAsync($"Delete tag '{name}'?",
                "The tag is deleted on this computer and on GitHub.", "Delete tag")) return;
        var deleted = false;
        await Act("Deleting the tag", a =>
        {
            var r = a.DeleteTag(name);
            deleted = r.Ok;
            return r;
        });
        if (deleted) TagName = "";
    }

    /// <summary>Runs one <see cref="GitBranchActions"/> call as a job and logs its plain sentence. With <paramref name="refresh"/> the branch list and commit table are re-read afterwards.</summary>
    private async Task Act(string title, Func<GitBranchActions, BranchResult> action, bool refresh = false)
    {
        Snapshot? snap = null;
        var ran = await _host.RunProjectJobAsync(title, repo =>
        {
            var result = action(new GitBranchActions(_host.Git, repo));
            if (refresh) snap = Snapshot.Read(repo, _host);
            return result.Message;
        });
        if (ran && refresh) Show(snap);
    }

    private static async Task Apply(Task<bool> job, Action onDone)
    {
        if (await job) onDone();
    }

    /// <summary>Branches, current branch and recent commits, read together inside one job.</summary>
    private sealed record Snapshot(List<string> Branches, string? Current, List<CommitRow> Commits)
    {
        public static Snapshot Read(GitRepo repo, IShellHost host)
            => new(repo.LocalBranches().ToList(), repo.CurrentBranch(), new GitHistory(host.Git, repo).Recent().ToList());
    }

    private void Show(Snapshot? snap)
    {
        if (snap == null) return;
        Branches.Clear();
        foreach (var b in snap.Branches) Branches.Add(b);
        SelectedBranch = snap.Current != null && snap.Branches.Contains(snap.Current) ? snap.Current : snap.Branches.FirstOrDefault();
        Commits.Clear();
        foreach (var c in snap.Commits) Commits.Add(c);
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(IShellHost.CanAct) or nameof(IShellHost.IsBusy))) return;
        RefreshBranchesCommand.NotifyCanExecuteChanged();
        ShowStatusCommand.NotifyCanExecuteChanged();
        FetchCommand.NotifyCanExecuteChanged();
        PullCommand.NotifyCanExecuteChanged();
        PushCommand.NotifyCanExecuteChanged();
        UndoLastCommitCommand.NotifyCanExecuteChanged();
        CheckoutCommand.NotifyCanExecuteChanged();
        NewBranchCommand.NotifyCanExecuteChanged();
        MergeCommand.NotifyCanExecuteChanged();
        DeleteBranchCommand.NotifyCanExecuteChanged();
        ShowTagsCommand.NotifyCanExecuteChanged();
        PushAllTagsCommand.NotifyCanExecuteChanged();
        DeleteTagCommand.NotifyCanExecuteChanged();
    }
}
