using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Migrate;

/// <summary>One repository in the list, with its tick.</summary>
public sealed partial class MigrationRepoItem : ObservableObject
{
    public MigrationRepoItem(MigrationRepo repo) => Repo = repo;

    public MigrationRepo Repo { get; }
    public string Name => Repo.Name;
    public string Details => MigrationSource.Describe(Repo);
    public string Updated => Repo.PushedAt?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    [ObservableProperty]
    private bool _isChecked = true;
}

/// <summary>
/// Migrate page (MIG-01..MIG-03): pick the two accounts and the repositories, choose what to copy, preview the plan
/// and run the copy. The old account is only read; the run changes the new account.
/// </summary>
public sealed partial class MigrateViewModel : PageViewModel
{
    private const string StartText = "Pick the two accounts, then press \"Load repositories\".";

    private readonly IShellHost _host;
    private CancellationTokenSource? _cts;

    public MigrateViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Migrate account";

    /// <summary>The accounts signed in to GitHub CLI.</summary>
    public ObservableCollection<string> Accounts { get; } = new();

    public ObservableCollection<MigrationRepoItem> Repositories { get; } = new();

    public bool NotBusy => !_host.IsBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(PlanCommand))]
    [NotifyCanExecuteChangedFor(nameof(BackupCommand))]
    private string? _fromAccount;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(PlanCommand))]
    private string? _toAccount;

    [ObservableProperty]
    private bool _includeForks = true;

    [ObservableProperty]
    private bool _includeArchived = true;

    // The "what to copy" boxes; the defaults are those of the old app (MigrationOptions).
    [ObservableProperty]
    private bool _copyWiki = true;

    [ObservableProperty]
    private bool _copyReleases = true;

    [ObservableProperty]
    private bool _copyLabels = true;

    [ObservableProperty]
    private bool _copyIssues;

    [ObservableProperty]
    private bool _copyPullRequests;

    [ObservableProperty]
    private bool _copyVariables = true;

    [ObservableProperty]
    private bool _copyCollaborators;

    [ObservableProperty]
    private bool _copyPages = true;

    [ObservableProperty]
    private bool _copyStars = true;

    [ObservableProperty]
    private bool _copyGists = true;

    [ObservableProperty]
    private bool _makePrivate;

    [ObservableProperty]
    private bool _overwrite;

    /// <summary>True while a copy runs; the Stop button needs it because the page is "busy" then.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    private bool _isCopying;

    [ObservableProperty]
    private string _statusText = StartText;

    // A list loaded for another account or filter must never stay on screen.
    partial void OnFromAccountChanged(string? value) => ClearRepositories();

    partial void OnIncludeForksChanged(bool value) => ClearRepositories();

    partial void OnIncludeArchivedChanged(bool value) => ClearRepositories();

    public override Task OnShownAsync() => _host.IsBusy ? Task.CompletedTask : ReadAccountsAsync();

    public override void OnSessionReset()
    {
        Accounts.Clear();
        FromAccount = null;
        ToAccount = null;
        ClearRepositories();
    }

    private bool CanRun() => !_host.IsBusy;

    private bool CanLoad() => !_host.IsBusy && FromAccount != null;

    private bool CanTick() => !_host.IsBusy && Repositories.Count > 0;

    private bool CanStart() => !_host.IsBusy && FromAccount != null && ToAccount != null && Repositories.Count > 0;

    private bool CanBackup() => !_host.IsBusy && FromAccount != null && Repositories.Count > 0;

    private MigrationOptions BuildOptions() => new()
    {
        Wiki = CopyWiki,
        Releases = CopyReleases,
        Labels = CopyLabels,
        Issues = CopyIssues,
        PullRequests = CopyPullRequests,
        Variables = CopyVariables,
        Collaborators = CopyCollaborators,
        Pages = CopyPages,
        Stars = CopyStars,
        Gists = CopyGists,
        MakePrivate = MakePrivate,
        Overwrite = Overwrite,
    };

    /// <summary>The ticked repositories and the two accounts, or null (with a plain-words status) when the choice is not usable.</summary>
    private (string From, string To, List<MigrationRepo> Repos)? ReadChoice()
    {
        var from = FromAccount;
        var to = ToAccount;
        if (from == null || to == null) return null;
        if (!ClubClient.IsValidLogin(from) || !ClubClient.IsValidLogin(to))
        {
            StatusText = "One of the account names is not a valid GitHub user name.";
            return null;
        }
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            StatusText = "The From and To accounts must be different.";
            return null;
        }
        var repos = Repositories.Where(r => r.IsChecked).Select(r => r.Repo).ToList();
        if (repos.Count == 0)
        {
            StatusText = "Tick at least one repository.";
            return null;
        }
        return (from, to, repos);
    }

    /// <summary>Shows what a run would copy and what GitHub does not allow. Changes nothing.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Plan()
    {
        if (ReadChoice() is not { } choice) return;
        _host.Dialogs.ShowText("Migration plan", MigrationRun.Plan(choice.From, choice.To, choice.Repos, BuildOptions()));
    }

    /// <summary>Copies the ticked repositories (and the account extras) to the To account. CHANGES the new account.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (ReadChoice() is not { } choice) return;
        var (from, to, repos) = choice;
        var options = BuildOptions();

        var question = MigrationRun.ConfirmText(from, to, repos.Count, options);
        if (options.Overwrite)
            question = $"Repositories that already exist on {to} will be OVERWRITTEN to match {from} (force push).\n\n" + question;
        if (!await _host.Dialogs.ConfirmAsync("Copy repositories", question, "Start copying")) return;

        using var cts = new CancellationTokenSource();
        _cts = cts;
        IsCopying = true;
        StatusText = "Copying… press Stop to end it after the current step.";
        var started = DateTimeOffset.Now;
        MigrationOutcome? outcome = null;
        string? reportFile = null;
        try
        {
            await _host.RunJobAsync("Copying repositories", () =>
            {
                var folder = MigrationStore.DefaultFolder();
                var tokenFrom = _host.Gh.GetToken(from);
                var tokenTo = _host.Gh.GetToken(to);
                var steps = new MigrationSteps(
                    from, to,
                    MigrationCodeStep.CreateGitRunnerAs(tokenFrom), MigrationCodeStep.CreateGitRunnerAs(tokenTo),
                    GhClient.CreateRunnerAs(tokenFrom), GhClient.CreateRunnerAs(tokenTo));
                var work = Path.Combine(Path.GetTempPath(), "GitDock-migrate-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                try
                {
                    var result = new MigrationRun(steps, from, to).Run(
                        repos, options, work,
                        MigrationStore.ReadGists(folder, from, to),
                        id => MigrationStore.AddGist(folder, from, to, id),
                        line => Dispatcher.UIThread.Post(() => _host.AddLog(line)),
                        started, cts.Token);
                    outcome = result;
                    reportFile = MigrationStore.SaveReport(folder, from, to, result.Report, started);
                    return $"Copy finished: {result.Done} done, {result.Failed} failed"
                        + (result.Cancelled ? ", stopped before the end" : string.Empty) + $". Report: {reportFile}";
                }
                finally
                {
                    TryDeleteFolder(work);
                }
            });
        }
        finally
        {
            _cts = null;
            IsCopying = false;
        }

        if (outcome == null)
        {
            StatusText = "The copy did not run to the end. See the log.";
            return;
        }
        StatusText = $"Copy finished: {outcome.Done} done, {outcome.Failed} failed"
            + (outcome.Cancelled ? ", stopped before the end." : ".");
        _host.Dialogs.ShowText("Migration report", outcome.Report);
    }

    /// <summary>Ends the copy after the current step. Nothing already copied is undone.</summary>
    [RelayCommand(CanExecute = nameof(IsCopying))]
    private void Stop()
    {
        _cts?.Cancel();
        StatusText = "Stopping after the current step…";
    }

    /// <summary>Saves a full mirror of each ticked repository of the From account to a folder on this PC. Only reads GitHub.</summary>
    [RelayCommand(CanExecute = nameof(CanBackup))]
    private async Task BackupAsync()
    {
        var from = FromAccount;
        if (from == null) return;
        if (!ClubClient.IsValidLogin(from))
        {
            StatusText = "The account name is not a valid GitHub user name.";
            return;
        }
        var repos = Repositories.Where(r => r.IsChecked).Select(r => r.Repo).ToList();
        if (repos.Count == 0)
        {
            StatusText = "Tick at least one repository.";
            return;
        }
        var parent = await _host.Dialogs.PickFolderAsync("Where should the backups go? (one sub-folder per repository)");
        if (parent == null) return;

        using var cts = new CancellationTokenSource();
        _cts = cts;
        IsCopying = true;
        StatusText = "Saving backups… press Stop to end it after the current repository.";
        MigrationBackupResult? result = null;
        try
        {
            await _host.RunJobAsync("Saving backups", () =>
            {
                var backup = new MigrationBackup(MigrationCodeStep.CreateGitRunnerAs(_host.Gh.GetToken(from)));
                result = backup.Run(from, repos, parent, DateTimeOffset.Now,
                    line => Dispatcher.UIThread.Post(() => _host.AddLog(line)), cts.Token);
                return $"Backups: {result.Saved} saved, {result.Failed} failed. Folder: {result.Folder}";
            });
        }
        finally
        {
            _cts = null;
            IsCopying = false;
        }

        StatusText = result == null
            ? "The backup did not run to the end. See the log."
            : $"Backups: {result.Saved} saved, {result.Failed} failed" + (result.Cancelled ? ", stopped before the end." : ".");
    }

    /// <summary>Shows the folder with the reports of earlier copies.</summary>
    [RelayCommand]
    private void OpenReports()
    {
        var folder = MigrationStore.DefaultFolder();
        try
        {
            Directory.CreateDirectory(folder);
            _host.Launcher.OpenFolder(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            StatusText = "Could not open the reports folder: " + ex.Message;
        }
    }

    private static void TryDeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RefreshAccountsAsync() => ReadAccountsAsync();

    private async Task ReadAccountsAsync()
    {
        IReadOnlyList<GhAccountRow>? found = null;
        await _host.RunJobAsync("Reading the accounts", () =>
        {
            found = _host.Gh.ListAccountRows();
            return $"{found.Count} account(s) signed in.";
        });
        if (found == null) return;

        var logins = found.Select(a => a.Login).ToList();
        if (!logins.SequenceEqual(Accounts))
        {
            var from = FromAccount;
            var to = ToAccount;
            Accounts.Clear();
            foreach (var login in logins) Accounts.Add(login);
            FromAccount = from != null && logins.Contains(from) ? from : logins.FirstOrDefault();
            ToAccount = to != null && logins.Contains(to) && to != FromAccount
                ? to
                : logins.FirstOrDefault(l => l != FromAccount);
        }
        if (Accounts.Count < 2)
            StatusText = "You need two signed-in accounts. Add the other one on the Accounts page.";
        else if (Repositories.Count == 0)
            StatusText = StartText;
    }

    /// <summary>Lists the repositories the From account owns; every one starts ticked.</summary>
    [RelayCommand(CanExecute = nameof(CanLoad))]
    private async Task LoadAsync()
    {
        var from = FromAccount;
        if (from == null) return;
        var forks = IncludeForks;
        var archived = IncludeArchived;
        IReadOnlyList<MigrationRepo>? found = null;
        await _host.RunJobAsync("Loading the repositories", () =>
        {
            var client = new GhClient(GhClient.CreateRunnerAs(_host.Gh.GetToken(from)));
            found = MigrationSource.Load(client, from, forks, archived);
            return $"{found.Count} repositories of {from}.";
        });
        if (found == null || from != FromAccount) return;

        Repositories.Clear();
        foreach (var repo in found) Repositories.Add(new MigrationRepoItem(repo));
        StatusText = $"{found.Count} repositories of {from}.";
        NotifyTickCommands();
    }

    [RelayCommand(CanExecute = nameof(CanTick))]
    private void TickAll() => SetAll(true);

    [RelayCommand(CanExecute = nameof(CanTick))]
    private void TickNone() => SetAll(false);

    private void SetAll(bool value)
    {
        foreach (var item in Repositories) item.IsChecked = value;
    }

    private void ClearRepositories()
    {
        Repositories.Clear();
        StatusText = StartText;
        NotifyTickCommands();
    }

    private void NotifyTickCommands()
    {
        TickAllCommand.NotifyCanExecuteChanged();
        TickNoneCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        PlanCommand.NotifyCanExecuteChanged();
        BackupCommand.NotifyCanExecuteChanged();
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IShellHost.IsBusy)) return;
        OnPropertyChanged(nameof(NotBusy));
        RefreshAccountsCommand.NotifyCanExecuteChanged();
        LoadCommand.NotifyCanExecuteChanged();
        NotifyTickCommands();
    }
}
