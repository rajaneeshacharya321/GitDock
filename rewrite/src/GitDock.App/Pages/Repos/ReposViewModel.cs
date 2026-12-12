using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Repos;

public sealed record RepoRow(
    string Name, string Details, string Description, string Url, bool IsPrivate = false, bool IsArchived = false);

/// <summary>Repositories: pick an owner, list, open on GitHub (REPO-01), change one (REPO-03).</summary>
public sealed partial class ReposViewModel : PageViewModel
{
    private readonly IShellHost _host;

    public ReposViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Repositories";

    [ObservableProperty] private IReadOnlyList<string> _owners = [];
    [ObservableProperty] private string? _owner;
    [ObservableProperty] private IReadOnlyList<RepoRow> _rows = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSettingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyLinkCommand))]
    [NotifyCanExecuteChangedFor(nameof(BackupCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseForProjectCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloneCommand))]
    [NotifyCanExecuteChangedFor(nameof(ChangeVisibilityCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleArchiveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(SyncForkCommand))]
    [NotifyCanExecuteChangedFor(nameof(StarCommand))]
    [NotifyCanExecuteChangedFor(nameof(UnstarCommand))]
    [NotifyCanExecuteChangedFor(nameof(WatchCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopWatchingCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadSettingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveSettingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ChangeDefaultBranchCommand))]
    [NotifyCanExecuteChangedFor(nameof(TransferCommand))]
    private RepoRow? _selected;

    /// <summary>The new name typed for Rename.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    private string _renameTo = "";

    /// <summary>The full name typed to unlock Delete (danger level 3).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private string _deleteWord = "";

    partial void OnSelectedChanged(RepoRow? value)
    {
        DeleteWord = "";
        RenameTo = "";
        TransferWord = "";
        EditDescription = "";
        EditWebsite = "";
        EditTopics = "";
        OnPropertyChanged(nameof(VisibilityButtonText));
        OnPropertyChanged(nameof(ArchiveButtonText));
    }

    /// <summary>The picked repository as "owner/name", or null.</summary>
    private string? FullName => Selected is { } row && (Owner ?? _host.Login) is { Length: > 0 } owner
        ? owner + "/" + row.Name
        : null;

    public string VisibilityButtonText => Selected is { IsPrivate: false } ? "Make private" : "Make public";
    public string ArchiveButtonText => Selected is { IsArchived: true } ? "Unarchive" : "Archive";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private string _newName = "";

    [ObservableProperty] private bool _newIsPrivate = true;

    partial void OnOwnerChanged(string? value) => Rows = [];

    private bool CanLoad() => !_host.IsBusy;

    [RelayCommand(CanExecute = nameof(CanLoad))]
    private async Task LoadAsync()
    {
        var me = _host.Login;
        if (string.IsNullOrEmpty(me)) return;
        var owner = Owner ?? me;
        IReadOnlyList<string> owners = [];
        IReadOnlyList<RepoRow> rows = [];
        var ok = await _host.RunJobAsync("Load repositories", () =>
        {
            owners = [me, .. RepoList.Organizations(_host.Gh)];
            rows = RepoList.Load(_host.Gh, me, owner)
                .Select(r => new RepoRow(r.Name, RepoList.Details(r), r.Description ?? "",
                    $"https://github.com/{owner}/{r.Name}", r.IsPrivate, r.IsArchived))
                .ToList();
            return $"{rows.Count} repositories for {owner}.";
        });
        if (!ok) return;
        Owners = owners;
        Owner = owner;
        Rows = rows;
    }

    private bool CanOpen() => Selected != null;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void Open() => _host.Launcher.OpenUrl(Selected!.Url);

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void OpenSettings() => _host.Launcher.OpenUrl(Selected!.Url + "/settings");

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task CopyLinkAsync()
    {
        if (Selected is not { } row) return;
        var link = row.Url + ".git";
        _host.AddLog(await _host.Dialogs.CopyTextAsync(link)
            ? "Link copied: " + link
            : "Could not copy. The link is " + link);
    }

    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task BackupAsync()
    {
        if ((Owner ?? _host.Login) is not { Length: > 0 } owner || Selected is not { } row) return;
        var parent = await _host.Dialogs.PickFolderAsync("Where should the backup go?");
        if (parent == null) return;
        await _host.RunJobAsync("Backup", () => new RepoActions(GhClient.CreateRunner()).Backup(owner, row.Name, parent).Message);
    }

    private bool CanCreate() => !_host.IsBusy && NewName.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreateAsync()
    {
        if ((Owner ?? _host.Login) is not { Length: > 0 } owner) return;
        var name = NewName.Trim();
        var isPrivate = NewIsPrivate;
        if (!isPrivate && !await _host.Dialogs.ConfirmAsync("Create a public repository?",
                $"Everyone on the internet will be able to see {owner}/{name}.", "Create public"))
            return;
        var created = false;
        await _host.RunJobAsync("New repository", () =>
        {
            var result = new RepoActions(GhClient.CreateRunner()).Create(owner, name, isPrivate);
            created = result.Ok;
            return result.Message;
        });
        if (!created) return;
        NewName = "";
        await LoadAsync();
    }

    private bool CanClone() => !_host.IsBusy && Selected != null;

    [RelayCommand(CanExecute = nameof(CanClone))]
    private async Task CloneAsync()
    {
        if ((Owner ?? _host.Login) is not { Length: > 0 } owner || Selected is not { } row) return;
        var parent = await _host.Dialogs.PickFolderAsync("Folder to put the repository in");
        if (parent == null) return;
        RepoActionResult? result = null;
        await _host.RunJobAsync("Clone", () =>
        {
            result = new RepoActions(GhClient.CreateRunner()).Clone(owner, row.Name, parent);
            return result.Message;
        });
        if (result?.Folder is { } folder) _host.Open(folder);
    }

    private bool CanChange() => !_host.IsBusy && Selected != null;

    private bool CanUseForProject() => _host.CanAct && Selected != null;

    /// <summary>Points the open project at the picked repository (level 2: asks first).</summary>
    [RelayCommand(CanExecute = nameof(CanUseForProject))]
    private async Task UseForProjectAsync()
    {
        if ((Owner ?? _host.Login) is not { Length: > 0 } owner || Selected is not { } row) return;
        var now = _host.GitHubRepoFullName;
        if (!await _host.Dialogs.ConfirmAsync("Use for project",
                (now == null ? "" : $"The open project points at {now}. ")
                + $"Point it at {owner}/{row.Name}? Pushes and pulls will use that repository.", "Use it"))
            return;
        var changed = false;
        await _host.RunProjectJobAsync("Use for project", project =>
        {
            var result = ProjectOrigin.Use(_host.Git, project.Directory, owner, row.Name);
            changed = result.Ok;
            return result.Message;
        });
        if (changed) await _host.CheckAccountAsync();
    }

    private async Task<RepoManageResult?> ChangeAsync(string title, Func<RepoManage, string, RepoManageResult> action)
    {
        if (FullName is not { } full) return null;
        RepoManageResult? result = null;
        await _host.RunJobAsync(title, () =>
        {
            result = action(new RepoManage(GhClient.CreateRunner()), full);
            return result.Message;
        });
        return result;
    }

    /// <summary>Public to private or back (level 2: asks first, with a stronger warning for public).</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task ChangeVisibilityAsync()
    {
        if (FullName is not { } full || Selected is not { } row) return;
        var makePublic = row.IsPrivate;
        var message = makePublic
            ? $"Make {full} public? Anyone on the internet will be able to see all of its code and history."
            : $"Make {full} private? Only you and the people you invited will be able to see it. Stars and watchers may be lost.";
        if (!await _host.Dialogs.ConfirmAsync("Change visibility", message, makePublic ? "Make public" : "Make private"))
            return;
        if (await ChangeAsync("Change visibility", (m, f) => m.SetVisibility(f, makePublic)) is { Ok: true })
            await LoadAsync();
    }

    /// <summary>Archive makes the repository read-only; Unarchive brings it back (level 2).</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task ToggleArchiveAsync()
    {
        if (FullName is not { } full || Selected is not { } row) return;
        var archive = !row.IsArchived;
        var message = archive
            ? $"Archive {full}? It becomes read-only: nobody can push, open issues or comment until you unarchive it."
            : $"Unarchive {full}? People can push and comment again.";
        if (!await _host.Dialogs.ConfirmAsync(archive ? "Archive repository" : "Unarchive repository", message,
                archive ? "Archive" : "Unarchive"))
            return;
        if (await ChangeAsync(archive ? "Archive" : "Unarchive", (m, f) => m.SetArchived(f, archive)) is { Ok: true })
            await LoadAsync();
    }

    private bool CanRename() => CanChange() && RenameTo.Trim().Length > 0;

    /// <summary>Gives the repository a new name (level 2). GitHub keeps redirects from the old address.</summary>
    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task RenameAsync()
    {
        if (FullName is not { } full) return;
        var newName = RenameTo.Trim();
        if (!await _host.Dialogs.ConfirmAsync("Rename repository",
                $"Rename {full} to {newName}? Projects that point at the old name need the new one.", "Rename"))
            return;
        if (await ChangeAsync("Rename", (m, f) => m.Rename(f, newName)) is { Ok: true })
        {
            RenameTo = "";
            await LoadAsync();
        }
    }

    private bool CanDelete()
        => CanChange() && FullName is { } full && RepoManage.DeleteConfirmed(full, DeleteWord);

    /// <summary>Deletes the repository for good (level 3: the full name must be typed first).</summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        if (FullName is not { } full) return;
        var typed = DeleteWord;
        DeleteWord = "";
        var result = await ChangeAsync("Delete repository", (m, f) => m.Delete(f, typed));
        if (result is { NeedsDeleteScope: true })
        {
            if (await _host.Dialogs.ConfirmAsync("One more permission",
                    "GitHub needs one more permission (delete_repo) for this. Open the sign-in window to grant it?",
                    "Open sign-in"))
            {
                var granted = false;
                try
                {
                    granted = await _host.Launcher.RunGhInWindowAsync(GhClient.RefreshArguments("delete_repo"));
                }
                catch (Exception ex)
                {
                    _host.AddLog("ERROR: could not start GitHub CLI: " + ex.Message);
                }
                _host.AddLog(granted
                    ? "Permission updated - type the name and press Delete again."
                    : "The sign-in did not finish. Nothing was changed.");
            }
            return;
        }
        if (result is { Ok: true }) await LoadAsync();
    }

    /// <summary>A repository to fork: owner/name or a GitHub link.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ForkCommand))]
    private string _forkText = "";

    private bool CanFork() => !_host.IsBusy && ForkText.Trim().Length > 0;

    /// <summary>Copies someone's repository into your account (nothing is downloaded).</summary>
    [RelayCommand(CanExecute = nameof(CanFork))]
    private async Task ForkAsync()
    {
        var text = ForkText;
        RepoManageResult? result = null;
        await _host.RunJobAsync("Fork", () =>
        {
            result = new RepoSocial(GhClient.CreateRunner()).Fork(text);
            return result.Message;
        });
        if (result is not { Ok: true }) return;
        ForkText = "";
        await LoadAsync();
    }

    private async Task<RepoManageResult?> SocialAsync(string title, Func<RepoSocial, string, RepoManageResult> action)
    {
        if (FullName is not { } full) return null;
        RepoManageResult? result = null;
        await _host.RunJobAsync(title, () =>
        {
            result = action(new RepoSocial(GhClient.CreateRunner()), full);
            return result.Message;
        });
        return result;
    }

    /// <summary>Brings the selected fork up to date with its original (level 2: asks first).</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task SyncForkAsync()
    {
        if (FullName is not { } full) return;
        if (!await _host.Dialogs.ConfirmAsync("Sync fork",
                $"Bring {full} up to date with the repository it was forked from?", "Sync"))
            return;
        await SocialAsync("Sync fork", (s, f) => s.SyncFork(f));
    }

    [RelayCommand(CanExecute = nameof(CanChange))]
    private Task StarAsync() => SocialAsync("Star", (s, f) => s.SetStar(f, true));

    [RelayCommand(CanExecute = nameof(CanChange))]
    private Task UnstarAsync() => SocialAsync("Unstar", (s, f) => s.SetStar(f, false));

    [RelayCommand(CanExecute = nameof(CanChange))]
    private Task WatchAsync() => SocialAsync("Watch", (s, f) => s.SetWatch(f, true));

    [RelayCommand(CanExecute = nameof(CanChange))]
    private Task StopWatchingAsync() => SocialAsync("Stop watching", (s, f) => s.SetWatch(f, false));

    /// <summary>Reads description, website and topics of the selected repository into the boxes below.</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task LoadSettingsAsync()
    {
        if (FullName is not { } full) return;
        RepoDetails? details = null;
        await _host.RunJobAsync("Read settings", () =>
        {
            var result = new RepoSettings(GhClient.CreateRunner()).Read(full);
            details = result.Details;
            return result.Message;
        });
        if (details == null) return;
        EditDescription = details.Description;
        EditWebsite = details.Website;
        EditTopics = string.Join(", ", details.Topics);
    }

    [ObservableProperty] private string _editDescription = "";
    [ObservableProperty] private string _editWebsite = "";
    [ObservableProperty] private string _editTopics = "";

    /// <summary>Saves description, website and topics (what the boxes hold now) to GitHub.</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task SaveSettingsAsync()
    {
        if (FullName is not { } full) return;
        var (d, w, t) = (EditDescription, EditWebsite, EditTopics);
        RepoManageResult? result = null;
        await _host.RunJobAsync("Save settings", () =>
        {
            result = new RepoSettings(GhClient.CreateRunner()).Save(full, d, w, t);
            return result.Message;
        });
        if (result is { Ok: true }) await LoadAsync();
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangeDefaultBranchCommand))]
    private string _newDefaultBranch = "";

    private bool CanChangeDefaultBranch() => CanChange() && NewDefaultBranch.Trim().Length > 0;

    /// <summary>Makes another existing branch the default one (level 2: asks first).</summary>
    [RelayCommand(CanExecute = nameof(CanChangeDefaultBranch))]
    private async Task ChangeDefaultBranchAsync()
    {
        if (FullName is not { } full) return;
        var branch = NewDefaultBranch.Trim();
        if (!await _host.Dialogs.ConfirmAsync("Change default branch",
                $"Make {branch} the default branch of {full}? New clones and requests will use it.", "Change"))
            return;
        RepoManageResult? result = null;
        await _host.RunJobAsync("Change default branch", () =>
        {
            result = new RepoSettings(GhClient.CreateRunner()).SetDefaultBranch(full, branch);
            return result.Message;
        });
        if (result is { Ok: true }) NewDefaultBranch = "";
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TransferCommand))]
    private string _transferOwner = "";

    /// <summary>The full name typed to unlock Transfer (danger level 3).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TransferCommand))]
    private string _transferWord = "";

    private bool CanTransfer()
        => CanChange() && TransferOwner.Trim().Length > 0 && FullName is { } full
           && RepoManage.DeleteConfirmed(full, TransferWord);

    /// <summary>Gives the repository to another user or organization (level 3: type the full name first).</summary>
    [RelayCommand(CanExecute = nameof(CanTransfer))]
    private async Task TransferAsync()
    {
        if (FullName is not { } full) return;
        var (owner, typed) = (TransferOwner, TransferWord);
        TransferWord = "";
        RepoManageResult? result = null;
        await _host.RunJobAsync("Transfer repository", () =>
        {
            result = new RepoSettings(GhClient.CreateRunner()).Transfer(full, owner, typed);
            return result.Message;
        });
        if (result is { Ok: true }) TransferOwner = "";
    }

    public override void OnSessionReset()
    {
        Owners = [];
        Owner = null;
        Rows = [];
        DeleteWord = "";
        RenameTo = "";
        TransferWord = "";
        TransferOwner = "";
        NewDefaultBranch = "";
        ForkText = "";
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IShellHost.CanAct) or nameof(IShellHost.IsBusy))
            UseForProjectCommand.NotifyCanExecuteChanged();
        if (e.PropertyName != nameof(IShellHost.IsBusy)) return;
        LoadCommand.NotifyCanExecuteChanged();
        CreateCommand.NotifyCanExecuteChanged();
        CloneCommand.NotifyCanExecuteChanged();
        BackupCommand.NotifyCanExecuteChanged();
        ChangeVisibilityCommand.NotifyCanExecuteChanged();
        ToggleArchiveCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        ForkCommand.NotifyCanExecuteChanged();
        SyncForkCommand.NotifyCanExecuteChanged();
        StarCommand.NotifyCanExecuteChanged();
        UnstarCommand.NotifyCanExecuteChanged();
        WatchCommand.NotifyCanExecuteChanged();
        StopWatchingCommand.NotifyCanExecuteChanged();
        LoadSettingsCommand.NotifyCanExecuteChanged();
        SaveSettingsCommand.NotifyCanExecuteChanged();
        ChangeDefaultBranchCommand.NotifyCanExecuteChanged();
        TransferCommand.NotifyCanExecuteChanged();
    }
}
