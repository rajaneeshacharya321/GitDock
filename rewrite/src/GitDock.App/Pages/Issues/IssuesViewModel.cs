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
    [NotifyCanExecuteChangedFor(nameof(CommentCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReopenCommand))]
    [NotifyCanExecuteChangedFor(nameof(MergeCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddLabelsCommand))]
    [NotifyCanExecuteChangedFor(nameof(AssignToMeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestChangesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ViewDiffCommand))]
    [NotifyCanExecuteChangedFor(nameof(CheckoutCommand))]
    private IssueRow? _selected;

    // Merge options
    public IReadOnlyList<string> MergeMethods => IssueActions.MergeMethodTexts;

    [ObservableProperty] private int _mergeIndex;

    [ObservableProperty] private bool _deleteBranchAfter = true;

    // New issue / pull request form
    [ObservableProperty] private string _newTitle = "";
    [ObservableProperty] private string _newBody = "";

    // Comment box for the picked item
    [ObservableProperty] private string _commentText = "";

    // Labels to add to the picked item
    [ObservableProperty] private string _labelText = "";

    /// <summary>True while the page changes the kind itself, so the change does not start a second read.</summary>
    private bool _quiet;

    private IssueKind Kind => KindIndex == 1 ? IssueKind.PullRequest : IssueKind.Issue;

    private bool CanRead() => !_host.IsBusy && _host.GitHubRepoFullName != null;

    private bool CanPick() => !_host.IsBusy && Selected != null && _repo != null;

    partial void OnKindIndexChanged(int value) => _ = RefreshIfShownAsync();

    partial void OnStateChanged(string value) => _ = RefreshIfShownAsync();

    /// <summary>A change of the drop-downs reads the list again, but only after the person has read it once.</summary>
    private async Task RefreshIfShownAsync()
    {
        if (_quiet || _repo == null || !CanRead()) return;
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

    private bool CanCreate() => !_host.IsBusy && _host.GitHubRepoFullName != null;

    private async Task ShowKindAndRefreshAsync(int kindIndex)
    {
        _quiet = true;
        try { KindIndex = kindIndex; }
        finally { _quiet = false; }
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreateIssueAsync()
    {
        if (_host.GitHubRepoFullName is not { } repo) return;
        var (title, body) = (NewTitle, NewBody);
        RepoManageResult? result = null;
        await _host.RunJobAsync("Create issue", () =>
        {
            result = new IssueActions(GhClient.CreateRunner()).CreateIssue(repo, title, body);
            return result.Message;
        });
        if (result is not { Ok: true }) return;
        NewTitle = "";
        NewBody = "";
        await ShowKindAndRefreshAsync(0);
    }

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreatePullRequestAsync()
    {
        if (_host.GitHubRepoFullName is not { } repo) return;
        var (title, body, branch) = (NewTitle, NewBody, _host.Branch);
        RepoManageResult? result = null;
        await _host.RunProjectJobAsync("Create pull request", project =>
        {
            result = new IssueActions(GhClient.CreateRunner(), _host.Git).CreatePullRequest(repo, project.Directory, branch, title, body);
            return result.Message;
        });
        if (result is not { Ok: true }) return;
        NewTitle = "";
        NewBody = "";
        await ShowKindAndRefreshAsync(1);
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task CommentAsync()
    {
        if (_repo is not { } repo || Selected is not { } row) return;
        var (kind, text) = (_rowsKind, CommentText);
        RepoManageResult? result = null;
        await _host.RunJobAsync("Add comment", () =>
        {
            result = new IssueActions(GhClient.CreateRunner()).Comment(repo, kind, row.Number, text);
            return result.Message;
        });
        if (result is { Ok: true }) CommentText = "";
    }

    private bool CanMergePicked() => CanPick() && IssueActions.CanMerge(_rowsKind, Selected);

    [RelayCommand(CanExecute = nameof(CanMergePicked))]
    private async Task MergeAsync()
    {
        if (_repo is not { } repo || Selected is not { } row || !IssueActions.CanMerge(_rowsKind, row)) return;
        var method = (MergeMethod)Math.Clamp(MergeIndex, 0, IssueActions.MergeMethodTexts.Count - 1);
        var delete = DeleteBranchAfter;
        var ask = $"Merge #{row.Number} \"{row.Title}\" into the shared version?\n{IssueActions.MergeMethodTexts[(int)method]}"
            + (delete ? "\nThe branch is deleted afterwards." : "");
        if (!await _host.Dialogs.ConfirmAsync("Merge pull request", ask, "Merge")) return;
        RepoManageResult? result = null;
        await _host.RunJobAsync("Merge pull request", () =>
        {
            result = new IssueActions(GhClient.CreateRunner()).Merge(repo, row.Number, method, delete);
            return result.Message;
        });
        if (result is { Ok: true }) await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private Task CloseAsync() => ChangeAsync("Close", (a, repo, kind, n) => a.Close(repo, kind, n));

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task AddLabelsAsync()
    {
        var text = LabelText;
        if (await ActAsync("Add labels", (a, repo, kind, n) => a.AddLabels(repo, kind, n, text)) is not { Ok: true }) return;
        LabelText = "";
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private Task AssignToMeAsync() => ActAsync("Assign to me", (a, repo, kind, n) => a.AssignToMe(repo, kind, n));

    private bool CanReview() => CanPick() && _rowsKind == IssueKind.PullRequest;

    [RelayCommand(CanExecute = nameof(CanReview))]
    private async Task ApproveAsync()
    {
        if (Selected is not { } row) return;
        if (!await _host.Dialogs.ConfirmAsync("Approve pull request", $"Say that #{row.Number} \"{row.Title}\" is good to join the shared version?", "Approve")) return;
        await ActAsync("Approve", (a, repo, _, n) => a.Approve(repo, n));
    }

    [RelayCommand(CanExecute = nameof(CanReview))]
    private async Task RequestChangesAsync()
    {
        var note = CommentText;
        if (await ActAsync("Request changes", (a, repo, _, n) => a.RequestChanges(repo, n, note)) is { Ok: true }) CommentText = "";
    }

    [RelayCommand(CanExecute = nameof(CanReview))]
    private async Task ViewDiffAsync()
    {
        if (_repo is not { } repo || Selected is not { } row) return;
        IssueDiff? diff = null;
        await _host.RunJobAsync("Read the changes", () =>
        {
            diff = new IssueActions(GhClient.CreateRunner()).Diff(repo, row.Number);
            return diff.Message;
        });
        if (diff is { Ok: true } && diff.Text.Length > 0) _host.Dialogs.ShowText($"Changes in #{row.Number}", diff.Text);
    }

    [RelayCommand(CanExecute = nameof(CanReview))]
    private async Task CheckoutAsync()
    {
        if (_repo is not { } repo || Selected is not { } row) return;
        if (!await _host.Dialogs.ConfirmAsync("Check out pull request", $"Switch your project folder to the changes of #{row.Number}?", "Switch")) return;
        await _host.RunProjectJobAsync("Check out pull request", project =>
            new IssueActions(GhClient.CreateRunner()).Checkout(repo, row.Number, project.Directory).Message);
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private Task ReopenAsync() => ChangeAsync("Reopen", (a, repo, kind, n) => a.Reopen(repo, kind, n));

    private async Task ChangeAsync(string title, Func<IssueActions, string, IssueKind, int, RepoManageResult> change)
    {
        if (await ActAsync(title, change) is { Ok: true }) await RefreshAsync();
    }

    /// <summary>Runs one action on the picked item. Null when nothing is picked.</summary>
    private async Task<RepoManageResult?> ActAsync(string title, Func<IssueActions, string, IssueKind, int, RepoManageResult> change)
    {
        if (_repo is not { } repo || Selected is not { } row) return null;
        var kind = _rowsKind;
        RepoManageResult? result = null;
        await _host.RunJobAsync(title, () =>
        {
            result = change(new IssueActions(GhClient.CreateRunner()), repo, kind, row.Number);
            return result.Message;
        });
        return result;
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
        CreateIssueCommand.NotifyCanExecuteChanged();
        CreatePullRequestCommand.NotifyCanExecuteChanged();
        CommentCommand.NotifyCanExecuteChanged();
        CloseCommand.NotifyCanExecuteChanged();
        ReopenCommand.NotifyCanExecuteChanged();
        MergeCommand.NotifyCanExecuteChanged();
        AddLabelsCommand.NotifyCanExecuteChanged();
        AssignToMeCommand.NotifyCanExecuteChanged();
        ApproveCommand.NotifyCanExecuteChanged();
        RequestChangesCommand.NotifyCanExecuteChanged();
        ViewDiffCommand.NotifyCanExecuteChanged();
        CheckoutCommand.NotifyCanExecuteChanged();
    }
}
