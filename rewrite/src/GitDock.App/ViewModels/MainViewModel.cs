using System.Collections.ObjectModel;
using GitDock.App.Pages.Accounts;
using GitDock.App.Pages.Club;
using GitDock.App.Pages.Flow;
using GitDock.App.Pages.Inbox;
using GitDock.App.Pages.People;
using GitDock.App.Pages.Pipeline;
using GitDock.App.Services;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.ViewModels;

public sealed class MainViewModel : ObservableBase, IShellHost
{
    public MainViewModel()
    {
        Pages = new PageRegistry()
            .Register(new PageDefinition("flow", "Simple flow", "WORK", false, false, () => new FlowViewModel(this)))
            .Register(new PageDefinition("inbox", "Review inbox", "TEAM", true, true, () => new InboxViewModel(this)))
            .Register(new PageDefinition("pipeline", "Pipeline", "TEAM", true, true, () => new PipelineViewModel(this)))
            .Register(new PageDefinition("club", "Club setup", "TEAM", true, true, () => new ClubViewModel(this)))
            .Register(new PageDefinition("people", "People", "TEAM", true, true, () => new PeopleViewModel(this)))
            .Register(new PageDefinition("accounts", "Accounts", "ACCOUNTS", false, false, () => new AccountsViewModel(this)));
    }

    /// <summary>The Simple flow page view-model, built on first use.</summary>
    public PageViewModel FlowPage => Pages.Open("flow");

    /// <summary>The People page view-model, built on first use.</summary>
    public PageViewModel PeoplePage => Pages.Open("people");

    /// <summary>The Club setup page view-model, built on first use.</summary>
    public PageViewModel ClubPage => Pages.Open("club");

    /// <summary>The Review inbox page view-model, built on first use.</summary>
    public PageViewModel InboxPage => Pages.Open("inbox");

    /// <summary>The Pipeline page view-model, built on first use.</summary>
    public PageViewModel PipelinePage => Pages.Open("pipeline");

    /// <summary>The pages that already live on the new shell (the others are still in this class).</summary>
    public PageRegistry Pages { get; }

    /// <summary>The Accounts page view-model, built on first use.</summary>
    public PageViewModel AccountsPage => Pages.Open("accounts");

    /// <summary>Dialog service; the main window supplies the real one.</summary>
    public IDialogService Dialogs { get; set; } = new DenyDialogService();

    /// <inheritdoc />
    public GhClient Gh => _gh;

    /// <inheritdoc />
    public GitRunner Git => _git;

    private IReadOnlyList<StatusEntry> _changedFiles = Array.Empty<StatusEntry>();

    /// <inheritdoc />
    public IReadOnlyList<StatusEntry> ChangedFiles => _changedFiles;

    private string? _gitHubFullName;

    /// <inheritdoc />
    public string? GitHubRepoFullName => _gitHubFullName;

    /// <inheritdoc />
    public string? Login => _login;

    /// <inheritdoc />
    public ClubRole? Role => _role;

    private readonly GitRunner _git = new();
    private readonly LastFolderStore _lastFolder = LastFolderStore.Default();
    private GitRepo? _repo;
    private string _repoPath = "";
    private string _status = "Pick a repository folder.";
    private string _branch = "";
    private string _gitHubRepo = "";
    private bool _busy;
    private bool _refreshing;
    private string _accountText = "GitHub sign-in not checked";
    private string? _login;
    private ClubRole? _role;
    private readonly GhClient _gh = new(GhClient.CreateRunner());
    private string? _selectedBranch;
    private int _page;
    public string RepoPath { get => _repoPath; set => Set(ref _repoPath, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Branch { get => _branch; private set => Set(ref _branch, value); }
    public string GitHubRepoName { get => _gitHubRepo; private set => Set(ref _gitHubRepo, value); }
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) { OnPropertyChanged(nameof(CanAct)); OnPropertyChanged(nameof(NotBusy)); OnPropertyChanged(nameof(CanPromote)); } } }
    public bool CanAct => _repo != null && !IsBusy;
    public bool NotBusy => !IsBusy;
    public string AccountText { get => _accountText; private set => Set(ref _accountText, value); }

    /// <summary>The page shown next to the sidebar: 0 Simple flow, 1 Review inbox, 2 Pipeline, 3 Accounts, 4 Club setup, 5 People.</summary>
    public int Page
    {
        get => _page;
        private set
        {
            if (!Set(ref _page, value)) return;
            OnPropertyChanged(nameof(IsFlowPage));
            OnPropertyChanged(nameof(IsInboxPage));
            OnPropertyChanged(nameof(IsPipelinePage));
            OnPropertyChanged(nameof(IsAccountsPage));
            OnPropertyChanged(nameof(IsClubPage));
            OnPropertyChanged(nameof(IsPeoplePage));
        }
    }
    public bool IsFlowPage => _page == 0;
    public bool IsInboxPage => _page == 1;
    public bool IsPipelinePage => _page == 2;
    public bool IsAccountsPage => _page == 3;
    public bool IsClubPage => _page == 4;
    public bool IsPeoplePage => _page == 5;

    /// <summary>Shows one page of the sidebar; numbers outside 0-5 are ignored.</summary>
    public void ShowPage(int page)
    {
        if (page is >= 0 and <= 5) Page = page;
    }

    /// <summary>Local branches, for the branch switcher.</summary>
    public ObservableCollection<string> Branches { get; } = new();

    /// <summary>The branch chosen in the switcher; picking another one switches to it.</summary>
    public string? SelectedBranch
    {
        get => _selectedBranch;
        set
        {
            if (!Set(ref _selectedBranch, value) || _refreshing || value == null) return;
            if (value != _repo?.CurrentBranch()) _ = SwitchBranchAsync(value);
        }
    }

    /// <summary>What the app did, newest first.</summary>
    public ObservableCollection<string> Log { get; } = new();

    /// <summary>Opens a folder and reads branch, GitHub project and changed files through GitDock.Core.</summary>
    public void Open(string path)
    {
        RepoPath = path;
        var repo = new GitRepo(_git, path);
        if (!repo.IsRepository())
        {
            _repo = null;
            SetChangedFiles(Array.Empty<StatusEntry>());
            Branches.Clear();
            Status = "Not a git repository.";
            Branch = "";
            GitHubRepoName = "";
            _gitHubFullName = null;
            OnPropertyChanged(nameof(GitHubRepoFullName));
            OnPropertyChanged(nameof(CanAct));
            OnPropertyChanged(nameof(CanPromote));
            return;
        }

        _repo = repo;
        _lastFolder.Save(path);
        Refresh();
        AddLog($"Opened {path}");
    }

    /// <summary>Opens the folder that was open last time, if it is still there.</summary>
    public void OpenLast()
    {
        var folder = _lastFolder.Load();
        if (folder != null) Open(folder);
    }

    /// <summary>Re-reads branch, branch list and changed files.</summary>
    public void Refresh()
    {
        if (_repo == null) return;
        _refreshing = true;
        try
        {
            var current = _repo.CurrentBranch();
            Branch = current ?? "(no branch)";
            _gitHubFullName = _repo.GitHubRepo();
            GitHubRepoName = _gitHubFullName ?? "No GitHub origin";
            OnPropertyChanged(nameof(GitHubRepoFullName));
            Branches.Clear();
            foreach (var b in _repo.LocalBranches()) Branches.Add(b);
            SelectedBranch = current;
            SetChangedFiles(_repo.Status());
        }
        finally { _refreshing = false; }
        Status = _changedFiles.Count == 0 ? "Clean: nothing to commit." : $"{_changedFiles.Count} changed file(s).";
        OnPropertyChanged(nameof(CanAct));
        OnPropertyChanged(nameof(CanPromote));
    }

    private void SetChangedFiles(IReadOnlyList<StatusEntry> files)
    {
        _changedFiles = files;
        OnPropertyChanged(nameof(ChangedFiles));
    }

    /// <inheritdoc />
    public Task<bool> RunProjectJobAsync(string title, Func<GitRepo, string> work)
    {
        var repo = _repo;
        if (repo == null || IsBusy) return Task.FromResult(false);
        return RunCoreAsync(title, () => work(repo));
    }

    private Task SwitchBranchAsync(string branch) => RunAsync("Switching branch", repo =>
    {
        new GitActions(_git, repo).SwitchTo(branch);
        return $"Switched to '{branch}'.";
    });

    /// <summary>Asks GitHub CLI who is signed in and, for a club project, what role that person has.</summary>
    public async Task CheckAccountAsync()
    {
        string text = "";
        string? login = null;
        ClubRole? role = null;
        var org = _repo?.GitHubRepo()?.Split('/')[0];
        await RunCoreAsync("Checking the GitHub sign-in", () =>
        {
            var account = _gh.GetAccount(out var note);
            if (account is null)
            {
                text = "Not signed in to GitHub";
                return "Not signed in to GitHub: " + note;
            }
            login = account.Login;
            text = "Signed in as " + account.Login;
            if (org != null) role = new ClubClient(_gh).GetRole(org, account.Login);
            return text;
        });
        if (text.Length == 0) return; // another job was running; nothing was checked
        _login = login;
        _role = role;
        AccountText = role is null ? text : $"{text} ({role})";
        OnPropertyChanged(nameof(CanPromote));
    }

    /// <inheritdoc />
    public void ResetSession()
    {
        _login = null;
        _role = null;
        AccountText = "GitHub sign-in not checked";
        foreach (var page in Pages.OpenPages) page.OnSessionReset();
        OnPropertyChanged(nameof(CanPromote));
    }

    /// <summary>Runs slow work as one job (see <see cref="IShellHost.RunJobAsync"/>).</summary>
    public Task<bool> RunJobAsync(string title, Func<string> work) => RunCoreAsync(title, work);

    /// <summary>True for Leads (and admins) with a project open; Promote re-checks this against GitHub.</summary>
    public bool CanPromote => _role is { } r && RolePolicy.CanPromote(r) && CanAct;

    private Task RunAsync(string what, Func<GitRepo, string> work)
    {
        var repo = _repo;
        if (repo == null || IsBusy) return Task.CompletedTask;
        return RunCoreAsync(what, () => work(repo));
    }

    /// <summary>Runs slow work off the UI thread, logs its message or error, then re-reads the project.</summary>
    private async Task<bool> RunCoreAsync(string what, Func<string> work)
    {
        if (IsBusy) return false;
        IsBusy = true;
        Status = what + "…";
        var ok = false;
        try
        {
            var message = await Task.Run(work);
            AddLog(message);
            ok = true;
        }
        catch (GitException ex) { AddLog(ex.Message); }
        catch (Exception ex) { AddLog($"{what} failed: {ex.Message}"); }
        finally
        {
            IsBusy = false;
            Refresh();
        }
        return ok;
    }

    public void AddLog(string line) => Log.Insert(0, line);
}
