using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.App.ViewModels;
using GitDock.Core;

namespace GitDock.App.Pages.Club;

/// <summary>Club setup: check or apply the safety rules (roles, CODEOWNERS, staging, branch protection) on GitHub.</summary>
public sealed partial class ClubViewModel : PageViewModel
{
    private readonly IShellHost _host;

    public ClubViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Club setup";

    [ObservableProperty] private bool _protectMain = true;
    [ObservableProperty] private bool _protectStaging = true;
    [ObservableProperty] private bool _blockForcePush = true;
    [ObservableProperty] private bool _useCodeOwners = true;
    [ObservableProperty] private bool _enforceAdmins;

    /// <summary>What the club rules are (Check) or what was just changed (Apply), one line each.</summary>
    public ObservableCollection<RuleLineItem> Report { get; } = new();

    private bool CanRunNow() => !_host.IsBusy && _host.GitHubRepoFullName != null;

    public override void OnSessionReset() => Report.Clear();

    /// <summary>Reads which club rules are on right now (team access, CODEOWNERS, protection of main and staging). Changes nothing.</summary>
    [RelayCommand(CanExecute = nameof(CanRunNow))]
    private Task CheckRulesAsync() => RunAsync("Checking the club rules", (club, org, name) => club.CheckRules(org, name));

    /// <summary>
    /// Sets up roles, CODEOWNERS, the staging branch and the protection rules chosen on the page. Asks first; GitHub
    /// still refuses what the signed-in account may not do (it needs organization owner rights and the team permission).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRunNow))]
    private async Task ApplyRulesAsync()
    {
        var login = _host.Login;
        if (login == null) { _host.AddLog("Check the GitHub sign-in first."); return; }
        if (!await _host.Dialogs.ConfirmAsync("Apply the safety rules?",
                $"Set up the club roles, the staging branch and the ticked rules on {_host.GitHubRepoFullName}?\n\nThis changes settings on GitHub. Only an organization owner can do it.",
                "Yes, apply them"))
            return;
        var options = new ApplyOptions(ProtectMain, ProtectStaging, BlockForcePush, EnforceAdmins, UseCodeOwners);
        await RunAsync("Applying the club rules", (club, org, name) => club.ApplyRules(org, name, options, login));
    }

    private async Task RunAsync(string what, Func<ClubClient, string, string, IReadOnlyList<RuleLine>> work)
    {
        var parts = _host.GitHubRepoFullName?.Split('/');
        if (parts is not { Length: 2 }) return;
        IReadOnlyList<RuleLine>? lines = null;
        await _host.RunJobAsync(what, () =>
        {
            try { lines = work(new ClubClient(_host.Gh), parts[0], parts[1]); }
            catch (GitException ex) { return ClubRules.Explain(ex.Message); }
            return $"{what}: done. {lines.Count} line(s) in the report.";
        });
        if (lines == null) return;
        Report.Clear();
        foreach (var l in lines) Report.Add(new RuleLineItem(l));
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(IShellHost.IsBusy) or nameof(IShellHost.AccountText)
            or nameof(IShellHost.GitHubRepoFullName))) return;
        CheckRulesCommand.NotifyCanExecuteChanged();
        ApplyRulesCommand.NotifyCanExecuteChanged();
    }
}
