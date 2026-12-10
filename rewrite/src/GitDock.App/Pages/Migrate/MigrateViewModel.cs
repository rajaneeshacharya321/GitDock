using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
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

/// <summary>Migrate page (MIG-01): pick the two accounts and the repositories to copy. Read-only.</summary>
public sealed partial class MigrateViewModel : PageViewModel
{
    private const string StartText = "Pick the two accounts, then press \"Load repositories\".";

    private readonly IShellHost _host;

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
    private string? _fromAccount;

    [ObservableProperty]
    private string? _toAccount;

    [ObservableProperty]
    private bool _includeForks = true;

    [ObservableProperty]
    private bool _includeArchived = true;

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
