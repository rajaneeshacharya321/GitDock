using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.App.ViewModels;
using GitDock.Core;

namespace GitDock.App.Pages.Inbox;

/// <summary>Review inbox: open requests, read their changes, approve, ask for changes or comment.</summary>
public sealed partial class InboxViewModel : PageViewModel
{
    private readonly IShellHost _host;

    public InboxViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Review inbox";

    /// <summary>Open review requests of the GitHub project, one line each.</summary>
    public ObservableCollection<PullRequestItem> PullRequests { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReadChangesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestChangesCommand))]
    [NotifyCanExecuteChangedFor(nameof(CommentCommand))]
    private PullRequestItem? _selectedPullRequest;

    /// <summary>The note typed for "Request changes" or "Comment".</summary>
    [ObservableProperty]
    private string _reviewNote = "";

    private bool HasProject => _host.GitHubRepoFullName != null;

    private bool CanList() => !_host.IsBusy && HasProject;

    private bool CanRead() => !_host.IsBusy && HasProject && SelectedPullRequest != null;

    private bool CanReview() => CanRead() && _host.Role is { } r && RolePolicy.CanApproveWork(r);

    private bool CanCommentNow() => CanRead() && _host.Login != null;

    public override void OnSessionReset()
    {
        PullRequests.Clear();
        SelectedPullRequest = null;
    }

    [RelayCommand(CanExecute = nameof(CanList))]
    private async Task ShowRequestsAsync()
    {
        var name = _host.GitHubRepoFullName;
        if (name == null) return;
        IReadOnlyList<PullRequestInfo>? found = null;
        await _host.RunJobAsync("Listing review requests", () =>
        {
            found = _host.Gh.ListPullRequests(name);
            return $"{found.Count} open review request(s).";
        });
        if (found == null) return;
        PullRequests.Clear();
        foreach (var p in found) PullRequests.Add(new PullRequestItem(p));
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task ReadChangesAsync()
    {
        var pr = SelectedPullRequest;
        var name = _host.GitHubRepoFullName;
        if (pr == null || name == null) return;
        string? text = null;
        await _host.RunJobAsync("Reading the changes", () =>
        {
            text = _host.Gh.GetPullRequestDiff(name, pr.Info.Number);
            return $"Read the changes of #{pr.Info.Number}.";
        });
        if (text == null) return;
        _host.Dialogs.ShowText(pr.Display, text.Length == 0 ? "(No changes to show.)" : text);
    }

    [RelayCommand(CanExecute = nameof(CanReview))]
    private async Task ApproveAsync()
    {
        var pr = SelectedPullRequest;
        var name = _host.GitHubRepoFullName;
        if (pr == null || name == null) return;
        if (_host.Role is not { } r || !RolePolicy.CanApproveWork(r)) { _host.AddLog("Your club role does not allow approving work."); return; }
        if (string.Equals(pr.Info.Author, _host.Login, StringComparison.OrdinalIgnoreCase))
        { _host.AddLog("You cannot approve your own work. Ask someone else to review it."); return; }
        if (!await _host.Dialogs.ConfirmAsync("Approve?",
                $"Approve {pr.Display}?\n\nThis tells the team the work is ready to be merged.", "Yes, approve"))
            return;
        await _host.RunJobAsync("Approving", () =>
        {
            _host.Gh.ApprovePullRequest(name, pr.Info.Number);
            return $"Approved #{pr.Info.Number}.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanReview))]
    private async Task RequestChangesAsync()
    {
        var pr = SelectedPullRequest;
        var name = _host.GitHubRepoFullName;
        if (pr == null || name == null) return;
        var note = ReviewNote.Trim();
        if (note.Length == 0) { _host.AddLog("Write a note saying what should change first."); return; }
        var sent = await _host.RunJobAsync("Asking for changes", () =>
        {
            _host.Gh.RequestChanges(name, pr.Info.Number, note);
            return $"Asked for changes on #{pr.Info.Number}.";
        });
        if (sent) ReviewNote = "";
    }

    [RelayCommand(CanExecute = nameof(CanCommentNow))]
    private async Task CommentAsync()
    {
        var pr = SelectedPullRequest;
        var name = _host.GitHubRepoFullName;
        if (pr == null || name == null) return;
        var note = ReviewNote.Trim();
        if (note.Length == 0) { _host.AddLog("Write a comment first."); return; }
        var sent = await _host.RunJobAsync("Sending the comment", () =>
        {
            _host.Gh.CommentOnPullRequest(name, pr.Info.Number, note);
            return $"Commented on #{pr.Info.Number}.";
        });
        if (sent) ReviewNote = "";
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(IShellHost.IsBusy) or nameof(IShellHost.AccountText)
            or nameof(IShellHost.GitHubRepoFullName))) return;
        ShowRequestsCommand.NotifyCanExecuteChanged();
        ReadChangesCommand.NotifyCanExecuteChanged();
        ApproveCommand.NotifyCanExecuteChanged();
        RequestChangesCommand.NotifyCanExecuteChanged();
        CommentCommand.NotifyCanExecuteChanged();
    }
}
