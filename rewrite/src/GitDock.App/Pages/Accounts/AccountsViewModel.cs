using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;

namespace GitDock.App.Pages.Accounts;

/// <summary>Accounts page: who is signed in to GitHub, and which account to use.</summary>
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
    public ObservableCollection<string> Accounts { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseAccountCommand))]
    private string? _selectedAccount;

    private bool CanRun() => !_host.IsBusy;

    private bool CanUse() => !_host.IsBusy && SelectedAccount != null;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task CheckSignInAsync() => _host.CheckAccountAsync();

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task ShowAccountsAsync()
    {
        IReadOnlyList<string>? found = null;
        await _host.RunJobAsync("Reading the accounts", () =>
        {
            found = _host.Gh.ListAccounts();
            return $"{found.Count} account(s) signed in.";
        });
        if (found == null) return;
        Accounts.Clear();
        foreach (var a in found) Accounts.Add(a);
    }

    /// <summary>Switches GitHub CLI to the picked account (after asking) and checks the sign-in again.</summary>
    [RelayCommand(CanExecute = nameof(CanUse))]
    private async Task UseAccountAsync()
    {
        var login = SelectedAccount;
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
        await _host.CheckAccountAsync();
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IShellHost.IsBusy):
                CheckSignInCommand.NotifyCanExecuteChanged();
                ShowAccountsCommand.NotifyCanExecuteChanged();
                UseAccountCommand.NotifyCanExecuteChanged();
                break;
            case nameof(IShellHost.AccountText):
                OnPropertyChanged(nameof(AccountText));
                break;
        }
    }
}
