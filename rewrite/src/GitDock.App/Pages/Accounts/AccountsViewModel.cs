using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Accounts;

/// <summary>One line of the accounts table (ACC-01): account, in use, permissions.</summary>
public sealed class AccountRowItem
{
    public AccountRowItem(GhAccountRow row)
    {
        Row = row;
        Permissions = Describe(row);
    }

    public GhAccountRow Row { get; }
    public string Login => Row.Login;
    public string InUse => Row.IsActive ? "In use" : string.Empty;
    public string Permissions { get; }

    /// <summary>Plain words for one account's permissions; "unknown" never borrows another account's list.</summary>
    public static string Describe(GhAccountRow row)
    {
        if (!row.ScopesKnown) return "unknown - sign in to this account again";
        if (row.Missing.Count > 0) return "missing " + string.Join(", ", row.Missing);
        return row.HasTeamScope
            ? "everything GitDock needs"
            : "everything GitDock needs (team permission for Club setup: not granted)";
    }

    public override string ToString() => Login;
}

/// <summary>Accounts page: who is signed in to GitHub, which account is in use, add and sign out.</summary>
public sealed partial class AccountsViewModel : PageViewModel
{
    private readonly IShellHost _host;

    public AccountsViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Accounts";

    /// <summary>The shell's sign-in line.</summary>
    public string AccountText => _host.AccountText;

    /// <summary>The accounts signed in to GitHub CLI (empty until "Show accounts" ran).</summary>
    public ObservableCollection<AccountRowItem> Accounts { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseAccountCommand))]
    [NotifyCanExecuteChangedFor(nameof(SignOutCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenProfileCommand))]
    private AccountRowItem? _selectedAccount;

    /// <summary>The setup card (ACC-04); null until it was read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSetup))]
    [NotifyPropertyChangedFor(nameof(SignInText))]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    private SetupSummary? _setup;

    public bool HasSetup => Setup != null;

    /// <summary>The label of the one sign-in button that matters now.</summary>
    public string SignInText => Setup?.Action switch
    {
        SetupAction.GrantPermissions => "Grant permissions",
        SetupAction.SignInAgain => "Sign in again",
        _ => "Sign in to GitHub",
    };

    public override void OnSessionReset() => Setup = null;

    private bool CanRun() => !_host.IsBusy;

    private bool CanSignIn() => !_host.IsBusy && Setup is { CanSignIn: true };

    private bool CanUse() => !_host.IsBusy && SelectedAccount is { Row.IsActive: false };

    private bool CanPick() => !_host.IsBusy && SelectedAccount != null;

    /// <summary>Checks the sign-in (and club role) and re-reads the setup card.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task CheckSignInAsync()
    {
        await _host.CheckAccountAsync();
        await ReadSetupAsync();
    }

    private async Task ReadSetupAsync()
    {
        SetupSummary? found = null;
        await _host.RunJobAsync("Checking the setup", () =>
        {
            var git = ToolVersions.ReadGit(_host.Git);
            var gh = _host.Gh.ReadVersion();
            var account = gh == null ? null : _host.Gh.GetAccount(out _);
            found = SetupSummary.Describe(git, gh, account);
            return found.ToolsLine;
        });
        if (found != null) Setup = found;
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ShowAccountsAsync() => ReloadAsync();

    private async Task ReloadAsync()
    {
        IReadOnlyList<GhAccountRow>? found = null;
        await _host.RunJobAsync("Reading the accounts", () =>
        {
            found = _host.Gh.ListAccountRows();
            return $"{found.Count} account(s) signed in.";
        });
        if (found == null) return;
        var keep = SelectedAccount?.Login;
        Accounts.Clear();
        foreach (var row in found) Accounts.Add(new AccountRowItem(row));
        SelectedAccount = Accounts.FirstOrDefault(a => a.Login == keep);
    }

    /// <summary>Switches GitHub CLI to the picked account (after asking) and checks the sign-in again.</summary>
    [RelayCommand(CanExecute = nameof(CanUse))]
    private async Task UseAccountAsync()
    {
        var login = SelectedAccount?.Login;
        if (login == null) return;
        if (!await _host.Dialogs.ConfirmAsync("Switch account?",
                $"Use {login} from now on?\n\nThis also changes the account GitHub CLI uses in your terminal.",
                "Yes, switch"))
            return;
        var switched = await _host.RunJobAsync("Switching the account", () =>
        {
            _host.Gh.SwitchAccount(login);
            return $"GitHub CLI now uses {login}.";
        });
        if (!switched) return;
        // The old role must not stay in force if the new check fails.
        _host.ResetSession();
        await CheckSignInAsync();
        await ReloadAsync();
    }

    /// <summary>Adds another account: gh opens the browser sign-in in its own window.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task AddAccountAsync()
    {
        _host.AddLog("Adding another account. In the browser page that opens, make sure you are signed in to the NEW account on github.com (a private window is the easiest way).");
        await RunSignInWindowAsync(GhClient.LoginArguments());
    }

    /// <summary>The setup card's button: sign in, or ask for the missing everyday permissions.</summary>
    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private Task SignInAsync() => RunSignInWindowAsync(Setup?.Action == SetupAction.GrantPermissions
        ? GhClient.RefreshArguments()
        : GhClient.LoginArguments());

    private async Task RunSignInWindowAsync(IReadOnlyList<string> args)
    {
        bool ok;
        try
        {
            ok = await _host.Launcher.RunGhInWindowAsync(args);
        }
        catch (Exception ex)
        {
            _host.AddLog("ERROR: could not start GitHub CLI: " + ex.Message);
            return;
        }
        _host.AddLog(ok ? "Sign-in window closed." : "The sign-in did not finish. Nothing was changed.");
        _host.ResetSession();
        await CheckSignInAsync();
        await ReloadAsync();
    }

    /// <summary>Signs the picked account out of GitHub CLI on this computer (after asking).</summary>
    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task SignOutAsync()
    {
        var login = SelectedAccount?.Login;
        if (login == null) return;
        if (!await _host.Dialogs.ConfirmAsync("Sign out?",
                $"Sign out of {login} on this PC?\n\nYour GitHub account and its repositories are not affected.",
                "Yes, sign out"))
            return;
        var done = await _host.RunJobAsync("Signing out", () =>
        {
            _host.Gh.SignOut(login);
            return $"Signed out of {login}.";
        });
        if (!done) return;
        _host.ResetSession();
        await CheckSignInAsync();
        await ReloadAsync();
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private void OpenProfile()
    {
        var login = SelectedAccount?.Login;
        if (login == null) return;
        try { _host.Launcher.OpenUrl("https://github.com/" + login); }
        catch (Exception ex) { _host.AddLog("ERROR: could not open the browser: " + ex.Message); }
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IShellHost.IsBusy):
                CheckSignInCommand.NotifyCanExecuteChanged();
                ShowAccountsCommand.NotifyCanExecuteChanged();
                UseAccountCommand.NotifyCanExecuteChanged();
                AddAccountCommand.NotifyCanExecuteChanged();
                SignInCommand.NotifyCanExecuteChanged();
                SignOutCommand.NotifyCanExecuteChanged();
                OpenProfileCommand.NotifyCanExecuteChanged();
                break;
            case nameof(IShellHost.AccountText):
                OnPropertyChanged(nameof(AccountText));
                break;
        }
    }
}
