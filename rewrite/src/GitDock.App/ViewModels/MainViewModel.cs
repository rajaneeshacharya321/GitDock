using System.Collections.ObjectModel;
using GitDock.Core;

namespace GitDock.App.ViewModels;

public sealed class MainViewModel : ObservableBase
{
    private readonly GitRunner _git = new();
    private readonly LastFolderStore _lastFolder = LastFolderStore.Default();
    private GitRepo? _repo;
    private string _repoPath = "";
    private string _status = "Pick a repository folder.";
    private string _branch = "";
    private string _gitHubRepo = "";
    private string _commitMessage = "";
    private string _taskName = "";
    private bool _busy;
    private bool _refreshing;
    private string _accountText = "GitHub sign-in not checked";
    private string _reviewTitle = "";
    private string _reviewNote = "";
    private string? _login;
    private ClubRole? _role;
    private PullRequestItem? _selectedPr;
    private readonly GhClient _gh = new(GhClient.CreateRunner());
    private string? _selectedBranch;
    private int _page;
    public string RepoPath { get => _repoPath; set => Set(ref _repoPath, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Branch { get => _branch; private set => Set(ref _branch, value); }
    public string GitHubRepoName { get => _gitHubRepo; private set => Set(ref _gitHubRepo, value); }
    public string CommitMessage { get => _commitMessage; set => Set(ref _commitMessage, value); }
    public string TaskName { get => _taskName; set => Set(ref _taskName, value); }
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) { OnPropertyChanged(nameof(CanAct)); OnPropertyChanged(nameof(NotBusy)); OnPropertyChanged(nameof(CanReview)); OnPropertyChanged(nameof(CanComment)); OnPropertyChanged(nameof(CanRead)); OnPropertyChanged(nameof(CanPromote)); OnPropertyChanged(nameof(CanManage)); OnPropertyChanged(nameof(CanRemovePerson)); } } }
    public bool CanAct => _repo != null && !IsBusy;
    public bool NotBusy => !IsBusy;
    public string AccountText { get => _accountText; private set => Set(ref _accountText, value); }
    public string ReviewTitle { get => _reviewTitle; set => Set(ref _reviewTitle, value); }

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

    /// <summary>Open review requests of the GitHub project, one line each.</summary>
    public ObservableCollection<PullRequestItem> PullRequests { get; } = new();

    /// <summary>Changed files, each with a checkbox for "part of the next save".</summary>
    public ObservableCollection<ChangeItem> Changes { get; } = new();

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
            Changes.Clear();
            Branches.Clear();
            Status = "Not a git repository.";
            Branch = "";
            GitHubRepoName = "";
            OnPropertyChanged(nameof(CanAct));
            OnPropertyChanged(nameof(CanPromote));
            OnPropertyChanged(nameof(CanManage));
            OnPropertyChanged(nameof(CanRemovePerson));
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
            GitHubRepoName = _repo.GitHubRepo() ?? "No GitHub origin";
            Branches.Clear();
            foreach (var b in _repo.LocalBranches()) Branches.Add(b);
            SelectedBranch = current;
            Changes.Clear();
            foreach (var e in _repo.Status())
                Changes.Add(new ChangeItem(e.Path, $"{e.Index}{e.WorkTree}", e.IsStaged, OnStageToggled));
        }
        finally { _refreshing = false; }
        Status = Changes.Count == 0 ? "Clean: nothing to commit." : $"{Changes.Count} changed file(s).";
        OnPropertyChanged(nameof(CanAct));
        OnPropertyChanged(nameof(CanPromote));
        OnPropertyChanged(nameof(CanManage));
        OnPropertyChanged(nameof(CanRemovePerson));
    }

    private void OnStageToggled(ChangeItem item, bool staged)
    {
        if (_refreshing) return;
        _ = RunAsync(staged ? "Collecting" : "Taking out", repo =>
        {
            var actions = new GitActions(_git, repo);
            if (staged) actions.Stage(item.Path); else actions.Unstage(item.Path);
            return $"{(staged ? "Collected" : "Took out")} {item.Path}.";
        });
    }

    private Task SwitchBranchAsync(string branch) => RunAsync("Switching branch", repo =>
    {
        new GitActions(_git, repo).SwitchTo(branch);
        return $"Switched to '{branch}'.";
    });

    /// <summary>Saves only the checked files as one commit using the typed message.</summary>
    public async Task CommitCheckedAsync()
    {
        var message = CommitMessage.Trim();
        if (message.Length == 0) { AddLog("Type a message for the commit first."); return; }
        var saved = false;
        await RunAsync("Saving the checked files", repo =>
        {
            var id = new GitActions(_git, repo).CommitStaged(message);
            if (id == null) return "No file is checked, so nothing was saved.";
            saved = true;
            return $"Saved as {id[..Math.Min(7, id.Length)]}: {message}";
        });
        if (saved) CommitMessage = "";
    }

    /// <summary>Saves every change as one commit using the typed message.</summary>
    public async Task CommitAllAsync()
    {
        var message = CommitMessage.Trim();
        if (message.Length == 0) { AddLog("Type a message for the commit first."); return; }
        var saved = false;
        await RunAsync("Saving the changes", repo =>
        {
            var id = new GitActions(_git, repo).CommitAll(message);
            if (id == null) return "Nothing to save.";
            saved = true;
            return $"Saved as {id[..Math.Min(7, id.Length)]}: {message}";
        });
        if (saved) CommitMessage = "";
    }

    /// <summary>Sends the current branch to GitHub. Refuses shared branches (main, staging, ...).</summary>
    public Task PushAsync() => RunAsync("Sending to GitHub", repo =>
    {
        var branch = repo.CurrentBranch();
        if (branch == null) return "There is no branch to send.";
        if (TaskRules.IsSharedBranch(branch, repo.BaseBranch()))
            return $"'{branch}' is a shared branch, so it is not sent directly. Start a task first.";
        new GitActions(_git, repo).Push(branch);
        return $"Sent '{branch}' to GitHub.";
    });

    /// <summary>Creates and switches to a new task branch from the newest shared work.</summary>
    public async Task StartTaskAsync()
    {
        var typed = TaskName;
        var started = false;
        await RunAsync("Starting the task", repo =>
        {
            var actions = new GitActions(_git, repo);
            actions.Fetch(out _); // offline is fine: it then starts from what the computer knows
            var branch = actions.StartTask(typed, repo.BaseBranch(), DateTime.Now);
            started = true;
            return $"Started task branch '{branch}'.";
        });
        if (started) TaskName = "";
    }

    /// <summary>Fetches from GitHub and brings the newest shared work into the current branch.</summary>
    public Task GetLatestAsync() => RunAsync("Getting the latest", repo =>
    {
        var actions = new GitActions(_git, repo);
        if (!actions.Fetch(out var why)) return "Could not reach GitHub: " + why;
        return actions.GetLatest(repo.BaseBranch()).Message;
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
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(CanComment));
        OnPropertyChanged(nameof(CanPromote));
        OnPropertyChanged(nameof(CanManage));
        OnPropertyChanged(nameof(CanRemovePerson));
    }

    private string? _selectedAccount;

    /// <summary>The accounts signed in to GitHub CLI (empty until <see cref="LoadAccountsAsync"/> ran).</summary>
    public ObservableCollection<string> Accounts { get; } = new();

    /// <summary>The account picked in the list.</summary>
    public string? SelectedAccount
    {
        get => _selectedAccount;
        set => Set(ref _selectedAccount, value);
    }

    /// <summary>Reads which accounts are signed in on this computer. Changes nothing.</summary>
    public async Task LoadAccountsAsync()
    {
        IReadOnlyList<string>? found = null;
        await RunCoreAsync("Reading the accounts", () =>
        {
            found = _gh.ListAccounts();
            return $"{found.Count} account(s) signed in.";
        });
        if (found == null) return;
        Accounts.Clear();
        foreach (var a in found) Accounts.Add(a);
    }

    /// <summary>
    /// Switches GitHub CLI to the picked account, forgets what was read as the previous one and checks the
    /// sign-in again. The caller asks first.
    /// </summary>
    public async Task SwitchAccountAsync()
    {
        var login = SelectedAccount;
        if (login == null || IsBusy) { AddLog("Pick an account in the list first."); return; }
        var switched = false;
        await RunCoreAsync("Switching the account", () =>
        {
            _gh.SwitchAccount(login);
            switched = true;
            return $"GitHub CLI now uses {login}.";
        });
        if (!switched) return;
        // The old role must not stay in force if the new check fails.
        _login = null;
        _role = null;
        AccountText = "GitHub sign-in not checked";
        PullRequests.Clear();
        SelectedPullRequest = null;
        People.Clear();
        SelectedPerson = null;
        ClubReport.Clear();
        Stages.Clear();
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(CanComment));
        OnPropertyChanged(nameof(CanPromote));
        OnPropertyChanged(nameof(CanManage));
        OnPropertyChanged(nameof(CanRemovePerson));
        await CheckAccountAsync();
    }

    /// <summary>True when the signed-in person's club role allows approving other people's work.</summary>
    public bool CanReview => _role is { } r && RolePolicy.CanApproveWork(r) && SelectedPullRequest != null && !IsBusy;

    /// <summary>True when someone is signed in and a review request is picked (commenting needs no club role).</summary>
    public bool CanComment => _login != null && SelectedPullRequest != null && !IsBusy;

    /// <summary>True when a review request is picked (reading its changes needs no role).</summary>
    public bool CanRead => SelectedPullRequest != null && !IsBusy;

    /// <summary>True for Leads (and admins) with a project open; Promote re-checks this against GitHub.</summary>
    public bool CanPromote => _role is { } r && RolePolicy.CanPromote(r) && CanAct;

    /// <summary>The review request picked in the list.</summary>
    public PullRequestItem? SelectedPullRequest
    {
        get => _selectedPr;
        set { if (Set(ref _selectedPr, value)) { OnPropertyChanged(nameof(CanReview)); OnPropertyChanged(nameof(CanComment)); OnPropertyChanged(nameof(CanRead)); } }
    }

    public string ReviewNote { get => _reviewNote; set => Set(ref _reviewNote, value); }

    /// <summary>Approves the picked review request (Developers and above; GitHub still has the last word).</summary>
    public async Task ApproveAsync()
    {
        var pr = SelectedPullRequest;
        if (pr == null) return;
        if (_role is not { } r || !RolePolicy.CanApproveWork(r)) { AddLog("Your club role does not allow approving work."); return; }
        if (string.Equals(pr.Info.Author, _login, StringComparison.OrdinalIgnoreCase))
        { AddLog("You cannot approve your own work. Ask someone else to review it."); return; }
        await RunAsync("Approving", repo =>
        {
            _gh.ApprovePullRequest(repo.GitHubRepo()!, pr.Info.Number);
            return $"Approved #{pr.Info.Number}.";
        });
    }

    /// <summary>Asks for changes on the picked review request; the note says what to change.</summary>
    public async Task RequestChangesAsync()
    {
        var pr = SelectedPullRequest;
        if (pr == null) return;
        if (_role is not { } r || !RolePolicy.CanApproveWork(r)) { AddLog("Your club role does not allow reviewing work."); return; }
        var note = ReviewNote.Trim();
        if (note.Length == 0) { AddLog("Write a note saying what should change first."); return; }
        var sent = false;
        await RunAsync("Asking for changes", repo =>
        {
            _gh.RequestChanges(repo.GitHubRepo()!, pr.Info.Number, note);
            sent = true;
            return $"Asked for changes on #{pr.Info.Number}.";
        });
        if (sent) ReviewNote = "";
    }

    /// <summary>Reads the changes of the picked review request into <see cref="DiffText"/>; false when it failed.</summary>
    public async Task<bool> ReadChangesAsync()
    {
        var pr = SelectedPullRequest;
        if (pr == null) return false;
        string? text = null;
        await RunAsync("Reading the changes", repo =>
        {
            text = _gh.GetPullRequestDiff(repo.GitHubRepo()!, pr.Info.Number);
            return $"Read the changes of #{pr.Info.Number}.";
        });
        if (text == null) return false;
        DiffText = text.Length == 0 ? "(No changes to show.)" : text;
        return true;
    }

    /// <summary>The changes last read with <see cref="ReadChangesAsync"/>, as plain diff text.</summary>
    public string DiffText { get; private set; } = "";

    /// <summary>Adds a plain comment to the picked review request; anyone signed in may comment.</summary>
    public async Task CommentAsync()
    {
        var pr = SelectedPullRequest;
        if (pr == null) return;
        if (_login == null) { AddLog("Check the GitHub sign-in first."); return; }
        var note = ReviewNote.Trim();
        if (note.Length == 0) { AddLog("Write a comment first."); return; }
        var sent = false;
        await RunAsync("Sending the comment", repo =>
        {
            _gh.CommentOnPullRequest(repo.GitHubRepo()!, pr.Info.Number, note);
            sent = true;
            return $"Commented on #{pr.Info.Number}.";
        });
        if (sent) ReviewNote = "";
    }

    /// <summary>
    /// Opens a release request from staging into the main branch (Leads only; GitHub and
    /// <see cref="Pipeline.Promote"/> check that). <paramref name="confirm"/> is asked, from the work thread,
    /// with the main branch's name and must answer true before anything is opened.
    /// </summary>
    public async Task PromoteAsync(Func<string, bool> confirm)
    {
        if (_login == null) { AddLog("Check the GitHub sign-in first."); return; }
        var login = _login;
        await RunAsync("Opening the release request", repo =>
        {
            var name = repo.GitHubRepo()!;
            var result = new Pipeline(_gh).Promote(name, login, DateTime.Now, confirm);
            return result.Outcome switch
            {
                PromoteOutcome.Opened => $"Opened a release request from staging. {result.Url}".Trim(),
                PromoteOutcome.AlreadyOpen => $"A release request is already open: {result.Url}",
                _ => "Cancelled. Nothing was opened.",
            };
        });
    }

    /// <summary>
    /// Opens a request that reverses the newest release (Leads only; GitHub and <see cref="Pipeline.UndoRelease"/>
    /// check that). <paramref name="confirm"/> is asked, from the work thread, with the release and the main
    /// branch's name and must answer true before anything is opened.
    /// </summary>
    public async Task UndoReleaseAsync(Func<MergedPullRequest, string, bool> confirm)
    {
        if (_login == null) { AddLog("Check the GitHub sign-in first."); return; }
        var login = _login;
        await RunAsync("Opening the undo request", repo =>
        {
            var name = repo.GitHubRepo()!;
            var result = new Pipeline(_gh).UndoRelease(name, login, confirm);
            return result.Outcome switch
            {
                UndoOutcome.Opened => $"Opened an undo request. {result.Url}".Trim()
                    + " Staging still holds the undone changes: fix them or take them off staging before the next promote, or they will go live again.",
                UndoOutcome.AlreadyOpen => $"An undo request is already open: {result.Url}",
                _ => "Cancelled. Nothing was opened.",
            };
        });
    }

    // ---- Club setup ----
    private bool _protectMain = true, _protectStaging = true, _blockForce = true, _enforceAdmins, _useCodeOwners = true;

    public bool ProtectMain { get => _protectMain; set => Set(ref _protectMain, value); }
    public bool ProtectStaging { get => _protectStaging; set => Set(ref _protectStaging, value); }
    public bool BlockForcePush { get => _blockForce; set => Set(ref _blockForce, value); }
    public bool EnforceAdmins { get => _enforceAdmins; set => Set(ref _enforceAdmins, value); }
    public bool UseCodeOwners { get => _useCodeOwners; set => Set(ref _useCodeOwners, value); }

    /// <summary>What the club rules are (Check) or what was just changed (Apply), one line each.</summary>
    public ObservableCollection<RuleLineItem> ClubReport { get; } = new();

    /// <summary>Reads which club rules are on right now (team access, CODEOWNERS, protection of main and staging). Changes nothing.</summary>
    public Task CheckRulesAsync() => RunClubAsync("Checking the club rules", (club, org, name) => club.CheckRules(org, name));

    /// <summary>
    /// Sets up roles, CODEOWNERS, the staging branch and the protection rules chosen on the page. The caller asks
    /// the person first; GitHub still refuses what the signed-in account may not do (it needs organization owner
    /// rights and the team permission).
    /// </summary>
    public Task ApplyRulesAsync()
    {
        if (_login == null) { AddLog("Check the GitHub sign-in first."); return Task.CompletedTask; }
        var login = _login;
        var options = new ApplyOptions(ProtectMain, ProtectStaging, BlockForcePush, EnforceAdmins, UseCodeOwners);
        return RunClubAsync("Applying the club rules", (club, org, name) => club.ApplyRules(org, name, options, login));
    }

    private async Task RunClubAsync(string what, Func<ClubClient, string, string, IReadOnlyList<RuleLine>> work)
    {
        IReadOnlyList<RuleLine>? lines = null;
        await RunAsync(what, repo =>
        {
            var parts = repo.GitHubRepo()?.Split('/');
            if (parts is not { Length: 2 }) return "This project has no GitHub origin.";
            try { lines = work(new ClubClient(_gh), parts[0], parts[1]); }
            catch (GitException ex) { return ClubRules.Explain(ex.Message); }
            return $"{what}: done. {lines.Count} line(s) in the report.";
        });
        if (lines == null) return;
        ClubReport.Clear();
        foreach (var l in lines) ClubReport.Add(new RuleLineItem(l));
    }

    /// <summary>The five stages of the pipeline board (empty until <see cref="LoadPipelineAsync"/> ran).</summary>
    public ObservableCollection<StageItem> Stages { get; } = new();

    /// <summary>Reads the pipeline board (Working, In review, Staging, Testing, Production) of the GitHub project.</summary>
    public async Task LoadPipelineAsync()
    {
        PipelineBoard? board = null;
        await RunAsync("Reading the pipeline", repo =>
        {
            var name = repo.GitHubRepo();
            if (name == null) return "This project has no GitHub origin.";
            board = new Pipeline(_gh).Read(name);
            return $"Read the pipeline of {name}.";
        });
        if (board == null) return;
        Stages.Clear();
        foreach (var s in board.Stages) Stages.Add(new StageItem(s));
        foreach (var note in board.Notes) AddLog(note);
    }

    // ---- People ----
    private string _personLogin = "";
    private ClubRole _personRole = ClubRole.Developer;
    private PersonItem? _selectedPerson;

    /// <summary>The club's people with their roles (empty until <see cref="LoadPeopleAsync"/> ran).</summary>
    public ObservableCollection<PersonItem> People { get; } = new();

    /// <summary>The roles that can be given, lowest first.</summary>
    public IReadOnlyList<ClubRole> RoleChoices { get; } = new[] { ClubRole.Intern, ClubRole.Developer, ClubRole.Lead, ClubRole.Admin };

    /// <summary>The GitHub user name to invite or change (filled in when a person is picked in the list).</summary>
    public string PersonLogin { get => _personLogin; set => Set(ref _personLogin, value); }

    /// <summary>The role to give <see cref="PersonLogin"/>.</summary>
    public ClubRole PersonRole { get => _personRole; set => Set(ref _personRole, value); }

    /// <summary>The person picked in the list.</summary>
    public PersonItem? SelectedPerson
    {
        get => _selectedPerson;
        set
        {
            if (!Set(ref _selectedPerson, value)) return;
            if (value != null)
            {
                PersonLogin = value.Info.Login;
                if (value.Info.Role is { } r) PersonRole = r;
            }
            OnPropertyChanged(nameof(CanRemovePerson));
        }
    }

    /// <summary>True for club admins with a project open; GitHub re-checks this.</summary>
    public bool CanManage => _role is { } r && RolePolicy.CanManageClub(r) && CanAct;

    /// <summary>True when an admin has picked a person in the list.</summary>
    public bool CanRemovePerson => CanManage && SelectedPerson != null;

    /// <summary>Reads everyone in the project's organization with their club role. Changes nothing.</summary>
    public async Task LoadPeopleAsync()
    {
        IReadOnlyList<ClubPerson>? found = null;
        await RunAsync("Reading the people", repo =>
        {
            var parts = repo.GitHubRepo()?.Split('/');
            if (parts is not { Length: 2 }) return "This project has no GitHub origin.";
            try { found = new ClubClient(_gh).ListPeople(parts[0]); }
            catch (GitException ex) { return ClubRules.Explain(ex.Message); }
            return $"{found.Count} people listed for {parts[0]}.";
        });
        if (found == null) return;
        People.Clear();
        foreach (var p in found) People.Add(new PersonItem(p));
    }

    /// <summary>
    /// Invites the typed person or gives an existing member the chosen role (club admins only; GitHub still
    /// has the last word). The caller asks first. Your own role cannot be lowered here: that could lock
    /// you out of the club.
    /// </summary>
    public async Task SetPersonRoleAsync()
    {
        var login = PersonLogin.Trim();
        var role = PersonRole;
        if (!CanManage) { AddLog("Only club admins can change roles. Check the GitHub sign-in first."); return; }
        if (!ClubClient.IsValidLogin(login)) { AddLog($"\"{login}\" is not a GitHub user name."); return; }
        if (string.Equals(login, _login, StringComparison.OrdinalIgnoreCase) && role != ClubRole.Admin)
        { AddLog("You cannot lower your own role here: it could lock you out of the club. Ask another admin."); return; }

        var done = false;
        await RunAsync("Setting the role", repo =>
        {
            var parts = repo.GitHubRepo()?.Split('/');
            if (parts is not { Length: 2 }) return "This project has no GitHub origin.";
            try { new ClubClient(_gh).SetRole(parts[0], login, role, parts[1]); }
            catch (GitException ex) { return ClubRules.Explain(ex.Message); }
            done = true;
            return $"{login} now has the role {role}. A new person has to accept the invitation from GitHub first.";
        });
        if (done) await LoadPeopleAsync();
    }

    /// <summary>
    /// Takes the picked person out of the organization (or cancels their invitation); club admins only.
    /// The caller asks first. You cannot remove yourself here.
    /// </summary>
    public async Task RemovePersonAsync()
    {
        var person = SelectedPerson;
        if (person == null) return;
        if (!CanManage) { AddLog("Only club admins can remove people."); return; }
        if (string.Equals(person.Info.Login, _login, StringComparison.OrdinalIgnoreCase))
        { AddLog("You cannot remove yourself here. Ask another admin."); return; }

        var done = false;
        await RunAsync("Removing the person", repo =>
        {
            var org = repo.GitHubRepo()?.Split('/')[0];
            if (org == null) return "This project has no GitHub origin.";
            try { new ClubClient(_gh).RemovePerson(org, person.Info.Login); }
            catch (GitException ex) { return ClubRules.Explain(ex.Message); }
            done = true;
            return $"Removed {person.Info.Login} from {org}.";
        });
        if (done) await LoadPeopleAsync();
    }

    /// <summary>Lists the open review requests of the GitHub project.</summary>
    public async Task LoadPullRequestsAsync()
    {
        IReadOnlyList<PullRequestInfo> found = Array.Empty<PullRequestInfo>();
        await RunAsync("Listing review requests", repo =>
        {
            var name = repo.GitHubRepo();
            if (name == null) return "This project has no GitHub origin.";
            found = _gh.ListPullRequests(name);
            return $"{found.Count} open review request(s).";
        });
        PullRequests.Clear();
        foreach (var p in found) PullRequests.Add(new PullRequestItem(p));
    }

    /// <summary>Sends the task branch to GitHub and opens a review request into the base branch (once).</summary>
    public Task SendForReviewAsync() => RunAsync("Sending for review", repo =>
    {
        var branch = repo.CurrentBranch();
        if (branch == null) return "There is no branch to send.";
        var baseBranch = repo.BaseBranch();
        if (TaskRules.IsSharedBranch(branch, baseBranch))
            return $"'{branch}' is a shared branch. Start a task first, then send that for review.";
        var name = repo.GitHubRepo();
        if (name == null) return "This project has no GitHub origin.";

        new GitActions(_git, repo).Push(branch);
        var existing = _gh.FindOpenPullRequest(name, branch);
        if (existing != null) return $"Sent '{branch}'. Review request #{existing.Number} already exists: {existing.Url}";

        var title = string.IsNullOrWhiteSpace(_reviewTitle) ? branch : _reviewTitle.Trim();
        var url = _gh.CreatePullRequest(name, branch, baseBranch, title, "Sent from GitDock.");
        return $"Sent '{branch}' for review into '{baseBranch}'. {url}".Trim();
    });

    private Task RunAsync(string what, Func<GitRepo, string> work)
    {
        var repo = _repo;
        if (repo == null || IsBusy) return Task.CompletedTask;
        return RunCoreAsync(what, () => work(repo));
    }

    /// <summary>Runs slow work off the UI thread, logs its message or error, then re-reads the project.</summary>
    private async Task RunCoreAsync(string what, Func<string> work)
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = what + "…";
        try
        {
            var message = await Task.Run(work);
            AddLog(message);
        }
        catch (GitException ex) { AddLog(ex.Message); }
        catch (Exception ex) { AddLog($"{what} failed: {ex.Message}"); }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    private void AddLog(string line) => Log.Insert(0, line);
}
