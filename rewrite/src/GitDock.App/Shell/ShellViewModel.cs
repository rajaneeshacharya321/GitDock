using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Pages.Accounts;
using GitDock.App.Pages.Activity;
using GitDock.App.Pages.Backups;
using GitDock.App.Pages.Build;
using GitDock.App.Pages.Club;
using GitDock.App.Pages.Explore;
using GitDock.App.Pages.Flow;
using GitDock.App.Pages.Gists;
using GitDock.App.Pages.History;
using GitDock.App.Pages.Inbox;
using GitDock.App.Pages.Issues;
using GitDock.App.Pages.Migrate;
using GitDock.App.Pages.People;
using GitDock.App.Pages.Pipeline;
using GitDock.App.Pages.Repos;
using GitDock.App.Pages.Releases;
using GitDock.App.Pages.Runs;
using GitDock.App.Pages.Settings;
using GitDock.App.Services;
using GitDock.App.ViewModels;
using GitDock.Core;

namespace GitDock.App.Shell;

/// <summary>The shell: repo bar, branch switcher, log, the one-job-at-a-time runner, and the page list.</summary>
public sealed class ShellViewModel : ObservableBase, IShellHost
{
    public ShellViewModel()
    {
        Pages = new PageRegistry()
            .Register(new PageDefinition("flow", "Simple flow", "WORK", false, false, () => new FlowViewModel(this)))
            .Register(new PageDefinition("history", "History & Branches", "WORK", true, false, () => new HistoryViewModel(this)))
            .Register(new PageDefinition("build", "Commit & Build", "WORK", false, true, () => new BuildViewModel(this)))
            .Register(new PageDefinition("repos", "Repositories", "GITHUB", false, true, () => new ReposViewModel(this)))
            .Register(new PageDefinition("runs", "Actions", "GITHUB", true, true, () => new RunsViewModel(this)))
        .Register(new PageDefinition("releases", "Releases", "GITHUB", true, true, () => new ReleasesViewModel(this)))
            .Register(new PageDefinition("issues", "Issues & PRs", "GITHUB", true, true, () => new IssuesViewModel(this)))
            .Register(new PageDefinition("gists", "Gists", "GITHUB", false, true, () => new GistsViewModel(this)))
            .Register(new PageDefinition("settings", "Repo settings", "GITHUB", false, true, () => new SettingsViewModel(this)))
            .Register(new PageDefinition("explore", "Explore", "GITHUB", false, true, () => new ExploreViewModel(this)))
            .Register(new PageDefinition("inbox", "Review inbox", "TEAM", true, true, () => new InboxViewModel(this)))
            .Register(new PageDefinition("pipeline", "Pipeline", "TEAM", true, true, () => new PipelineViewModel(this)))
            .Register(new PageDefinition("club", "Club setup", "TEAM", true, true, () => new ClubViewModel(this)))
            .Register(new PageDefinition("people", "People", "TEAM", true, true, () => new PeopleViewModel(this)))
            .Register(new PageDefinition("accounts", "Accounts", "ACCOUNTS", false, false, () => new AccountsViewModel(this)))
            .Register(new PageDefinition("activity", "Activity", "MORE", false, false, () => new ActivityViewModel(this, _activity)))
            .Register(new PageDefinition("backups", "Backups", "MORE", false, false, () => new BackupsViewModel(this)))
            .Register(new PageDefinition("migrate", "Migrate", "ACCOUNTS", false, true, () => new MigrateViewModel(this)));
        NavSections = Pages.Sections
            .Select(g => new NavSection(g.Key, g.Select(d => new NavItem(d)).ToList()))
            .ToList();
        ShowPageCommand = new RelayCommand<string>(id => { if (id != null) ShowPage(id); });
        CopyLogCommand = new AsyncRelayCommand(CopyLogAsync);
        _projects.Load();
        foreach (var p in _projects.Projects) ProjectList.Add(p);
        _selectedProject = _projects.Current;
        RemoveProjectCommand = new AsyncRelayCommand(RemoveProjectAsync, () => SelectedProject != null && !IsBusy);
        ShowPage("flow");
    }

    private readonly ProjectStore _projects = ProjectStore.Default();
    private ProjectSettings? _selectedProject;

    /// <summary>The projects shown in the project picker.</summary>
    public ObservableCollection<ProjectSettings> ProjectList { get; } = new();

    /// <inheritdoc />
    public IReadOnlyList<ProjectSettings> Projects => _projects.Projects;

    /// <inheritdoc />
    public ProjectSettings? CurrentProject => _projects.Current;

    /// <summary>The project picked in the picker; picking one opens it.</summary>
    public ProjectSettings? SelectedProject
    {
        get => _selectedProject;
        set
        {
            // The picker clears itself while its list changes; that is not a choice.
            if (value == null || value == _projects.Current || IsBusy)
            {
                if (value != _projects.Current) OnPropertyChanged(nameof(SelectedProject));
                return;
            }
            SaveProjects();
            _projects.Select(value);
            ShowCurrentProject();
        }
    }

    public IAsyncRelayCommand RemoveProjectCommand { get; }

    /// <summary>Adds a folder or ZIP to the project list (or picks it when it is there) and opens it.</summary>
    public void AddProject(string source)
    {
        if (IsBusy) return;
        SaveProjects();
        var project = _projects.Add(source);
        if (!ProjectList.Contains(project)) ProjectList.Add(project);
        ShowCurrentProject();
    }

    /// <inheritdoc />
    public void SaveProjects()
    {
        foreach (var page in Pages.OpenPages) page.OnSaving();
        if (!_projects.Save()) AddLog("Could not save the project list.");
    }

    private void ShowCurrentProject()
    {
        var project = _projects.Current;
        _selectedProject = project;
        OnPropertyChanged(nameof(SelectedProject));
        OnPropertyChanged(nameof(CurrentProject));
        RemoveProjectCommand.NotifyCanExecuteChanged();
        if (project == null) OpenFolder("");
        else OpenFolder(project.Source);
        if (!_projects.Save()) AddLog("Could not save the project list.");
    }

    private async Task RemoveProjectAsync()
    {
        if (_projects.Current is not { } project) return;
        if (!await Dialogs.ConfirmAsync("Remove project",
                $"Take \"{project.Name}\" off the list? Its files stay where they are.", "Remove")) return;
        _projects.Remove(project);
        ProjectList.Remove(project);
        ShowCurrentProject();
    }

    private readonly ActivityLog _activity = ActivityLog.Default();

    /// <summary>Copies the log shown at the bottom of the window.</summary>
    public IAsyncRelayCommand CopyLogCommand { get; }

    private async Task CopyLogAsync()
    {
        var ok = await Dialogs.CopyTextAsync(string.Join('\n', Log.Reverse()));
        if (!ok) AddLog("Could not copy the log.");
    }

    /// <summary>The pages of the app; the sidebar is generated from it.</summary>
    public PageRegistry Pages { get; }

    /// <summary>The sidebar: sections of buttons, one per registered page.</summary>
    public IReadOnlyList<NavSection> NavSections { get; }

    /// <summary>Shows the page whose id is the command parameter.</summary>
    public IRelayCommand<string> ShowPageCommand { get; }

    private PageViewModel? _currentPage;

    /// <summary>The page shown next to the sidebar.</summary>
    public PageViewModel? CurrentPage { get => _currentPage; private set => Set(ref _currentPage, value); }

    /// <summary>Shows one page by id and tells it it is shown; unknown ids are ignored.</summary>
    public void ShowPage(string id)
    {
        if (Pages.Find(id) == null) return;
        var page = Pages.Open(id);
        CurrentPage = page;
        foreach (var section in NavSections)
            foreach (var item in section.Items)
                item.IsActive = item.Id == id;
        _ = page.OnShownAsync();
    }

    /// <summary>Dialog service; the main window supplies the real one.</summary>
    public IDialogService Dialogs { get; set; } = new DenyDialogService();

    public IExternalLauncher Launcher { get; set; } = new ProcessLauncher();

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
    public string RepoPath { get => _repoPath; set => Set(ref _repoPath, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Branch { get => _branch; private set => Set(ref _branch, value); }
    public string GitHubRepoName { get => _gitHubRepo; private set => Set(ref _gitHubRepo, value); }
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) { OnPropertyChanged(nameof(CanAct)); OnPropertyChanged(nameof(NotBusy)); } } }
    public bool CanAct => _repo != null && !IsBusy;
    public bool NotBusy => !IsBusy;
    public string AccountText { get => _accountText; private set => Set(ref _accountText, value); }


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
        // A git folder opened any way (cloned, "use for project") joins the list.
        if (new GitRepo(_git, path).IsRepository()) AddProject(path);
        else OpenFolder(path);
    }

    private void OpenFolder(string path)
    {
        RepoPath = path;
        var repo = new GitRepo(_git, path);
        if (!Directory.Exists(path) || !repo.IsRepository())
        {
            _repo = null;
            SetChangedFiles(Array.Empty<StatusEntry>());
            Branches.Clear();
            Status = path.Length == 0 ? "Pick a repository folder." : "Not a git repository.";
            Branch = "";
            GitHubRepoName = "";
            _gitHubFullName = null;
            OnPropertyChanged(nameof(GitHubRepoFullName));
            OnPropertyChanged(nameof(CanAct));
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
        if (_projects.Current is { } project)
        {
            OpenFolder(project.Source);
            return;
        }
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
    }

    /// <inheritdoc />
    public void ResetSession()
    {
        _login = null;
        _role = null;
        AccountText = "GitHub sign-in not checked";
        foreach (var page in Pages.OpenPages) page.OnSessionReset();
    }

    /// <summary>Runs slow work as one job (see <see cref="IShellHost.RunJobAsync"/>).</summary>
    public Task<bool> RunJobAsync(string title, Func<string> work) => RunCoreAsync(title, work);

    private CancellationTokenSource? _cts;

    /// <inheritdoc />
    public bool CanCancel => _cts != null;

    /// <inheritdoc />
    public void CancelJob() => _cts?.Cancel();

    /// <inheritdoc />
    public async Task<bool> RunCancellableJobAsync(string title, Func<CancellationToken, string> work)
    {
        if (IsBusy) return false;
        using var cts = new CancellationTokenSource();
        _cts = cts;
        OnPropertyChanged(nameof(CanCancel));
        try { return await RunCoreAsync(title, () => work(cts.Token)); }
        finally
        {
            _cts = null;
            OnPropertyChanged(nameof(CanCancel));
        }
    }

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
        catch (OperationCanceledException) { AddLog("Cancelled."); }
        catch (GitException ex) { AddLog(ex.Message); }
        catch (Exception ex) { AddLog($"{what} failed: {ex.Message}"); }
        finally
        {
            IsBusy = false;
            // Without a project Refresh leaves the status alone, so the job's name would stay there.
            if (_repo == null) Status = "Pick a repository folder.";
            Refresh();
        }
        return ok;
    }

    public void AddLog(string line)
    {
        var safe = ActivityLog.Redact(line);
        _activity.Append(safe);
        Log.Insert(0, $"[{DateTime.Now:HH:mm:ss}] {safe}");
    }
}
