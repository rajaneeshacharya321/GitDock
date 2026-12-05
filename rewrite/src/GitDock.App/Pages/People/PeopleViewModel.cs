using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.App.ViewModels;
using GitDock.Core;

namespace GitDock.App.Pages.People;

/// <summary>People: who is in the club's organization and what role they have; invite, change role, remove (admins only).</summary>
public sealed partial class PeopleViewModel : PageViewModel
{
    private readonly IShellHost _host;

    public PeopleViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "People";

    /// <summary>The club's people with their roles (empty until "Show the people" ran).</summary>
    public ObservableCollection<PersonItem> People { get; } = new();

    /// <summary>The roles that can be given, lowest first.</summary>
    public IReadOnlyList<ClubRole> RoleChoices { get; } = new[] { ClubRole.Intern, ClubRole.Developer, ClubRole.Lead, ClubRole.Admin };

    /// <summary>The GitHub user name to invite or change (filled in when a person is picked in the list).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SetRoleCommand))]
    private string _personLogin = "";

    /// <summary>The role to give <see cref="PersonLogin"/>.</summary>
    [ObservableProperty]
    private ClubRole _personRole = ClubRole.Developer;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    private PersonItem? _selectedPerson;

    partial void OnSelectedPersonChanged(PersonItem? value)
    {
        if (value == null) return;
        PersonLogin = value.Info.Login;
        if (value.Info.Role is { } r) PersonRole = r;
    }

    private bool HasProject => _host.GitHubRepoFullName != null;

    /// <summary>True for club admins with a project open; GitHub re-checks this.</summary>
    private bool CanManage => !_host.IsBusy && HasProject && _host.Role is { } r && RolePolicy.CanManageClub(r);

    private bool CanShow() => !_host.IsBusy && HasProject;

    private bool CanSetRole() => CanManage;

    private bool CanRemove() => CanManage && SelectedPerson != null;

    public override void OnSessionReset()
    {
        People.Clear();
        SelectedPerson = null;
    }

    private string? Org => _host.GitHubRepoFullName?.Split('/')[0];

    /// <summary>Reads everyone in the project's organization with their club role. Changes nothing.</summary>
    [RelayCommand(CanExecute = nameof(CanShow))]
    private async Task ShowPeopleAsync()
    {
        var org = Org;
        if (org == null) return;
        IReadOnlyList<ClubPerson>? found = null;
        await _host.RunJobAsync("Reading the people", () =>
        {
            try { found = new ClubClient(_host.Gh).ListPeople(org); }
            catch (GitException ex) { return ClubRules.Explain(ex.Message); }
            return $"{found.Count} people listed for {org}.";
        });
        if (found == null) return;
        People.Clear();
        foreach (var p in found) People.Add(new PersonItem(p));
    }

    /// <summary>
    /// Invites the typed person or gives an existing member the chosen role (asks first; GitHub has the last word).
    /// Your own role cannot be lowered here: that could lock you out of the club.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSetRole))]
    private async Task SetRoleAsync()
    {
        var org = Org;
        var repo = _host.GitHubRepoFullName?.Split('/') is { Length: 2 } p ? p[1] : null;
        var login = PersonLogin.Trim();
        var role = PersonRole;
        if (org == null || repo == null) return;
        if (!ClubClient.IsValidLogin(login)) { _host.AddLog($"\"{login}\" is not a GitHub user name."); return; }
        if (string.Equals(login, _host.Login, StringComparison.OrdinalIgnoreCase) && role != ClubRole.Admin)
        { _host.AddLog("You cannot lower your own role here: it could lock you out of the club. Ask another admin."); return; }
        if (!await _host.Dialogs.ConfirmAsync("Set this role?",
                $"Give {login} the role {role} in the organization of {_host.GitHubRepoFullName}?\n\nA person who is not a member yet gets an invitation from GitHub. Admins become organization owners.",
                "Yes, do it"))
            return;
        var applied = false;
        await _host.RunJobAsync("Setting the role", () =>
        {
            try { new ClubClient(_host.Gh).SetRole(org, login, role, repo); }
            catch (GitException ex) { return ClubRules.Explain(ex.Message); }
            applied = true;
            return $"{login} now has the role {role}. A new person has to accept the invitation from GitHub first.";
        });
        if (applied) await ShowPeopleAsync();
    }

    /// <summary>Takes the picked person out of the organization (or cancels their invitation). Asks first.</summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync()
    {
        var person = SelectedPerson;
        var org = Org;
        if (person == null || org == null) return;
        if (string.Equals(person.Info.Login, _host.Login, StringComparison.OrdinalIgnoreCase))
        { _host.AddLog("You cannot remove yourself here. Ask another admin."); return; }
        if (!await _host.Dialogs.ConfirmAsync("Remove this person?",
                $"Remove {person.Info.Login} from the organization of {_host.GitHubRepoFullName}?\n\nThey lose access to all its projects. You can invite them again later.",
                "Yes, remove"))
            return;
        var removed = false;
        await _host.RunJobAsync("Removing the person", () =>
        {
            try { new ClubClient(_host.Gh).RemovePerson(org, person.Info.Login); }
            catch (GitException ex) { return ClubRules.Explain(ex.Message); }
            removed = true;
            return $"Removed {person.Info.Login} from {org}.";
        });
        if (removed) await ShowPeopleAsync();
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(IShellHost.IsBusy) or nameof(IShellHost.AccountText)
            or nameof(IShellHost.GitHubRepoFullName))) return;
        ShowPeopleCommand.NotifyCanExecuteChanged();
        SetRoleCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
    }
}
