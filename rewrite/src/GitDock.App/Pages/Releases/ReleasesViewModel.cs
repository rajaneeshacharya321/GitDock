using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Releases;

/// <summary>Releases of the open project's repository (REL-01..03).</summary>
public sealed partial class ReleasesViewModel : PageViewModel
{
    private readonly IShellHost _host;

    /// <summary>The repository the rows were read from; actions on a picked release go to this one.</summary>
    private string? _repo;

    /// <summary>The tag being edited; null when the edit card is closed.</summary>
    private string? _editTag;

    public ReleasesViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Releases";

    [ObservableProperty] private IReadOnlyList<ReleaseRow> _rows = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyLinkCommand))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(UploadCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private ReleaseRow? _selected;

    // New release form
    [ObservableProperty] private string _newTag = "";
    [ObservableProperty] private string _newTitle = "";
    [ObservableProperty] private string _newNotes = "";
    [ObservableProperty] private bool _newGenerate;
    [ObservableProperty] private bool _newDraft;
    [ObservableProperty] private bool _newPrerelease;
    [ObservableProperty] private string _attachedText = "No files attached.";
    private IReadOnlyList<string> _attached = [];

    // Edit form
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private string _editHeading = "";
    [ObservableProperty] private string _editTitle = "";
    [ObservableProperty] private string _editNotes = "";
    [ObservableProperty] private bool _editDraft;
    [ObservableProperty] private bool _editPrerelease;

    /// <summary>How many of the newest "build-N" releases a clean-up keeps (typed text).</summary>
    [ObservableProperty] private string _keepText = "3";

    private bool CanRead() => !_host.IsBusy && _host.GitHubRepoFullName != null;

    private bool CanPick() => !_host.IsBusy && Selected != null && _repo != null;

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task RefreshAsync()
    {
        if (_host.GitHubRepoFullName is not { } repo) return;
        ReleaseList? list = null;
        await _host.RunJobAsync("Read releases", () =>
        {
            list = new ReleaseActions(GhClient.CreateRunner()).List(repo);
            return list.Message;
        });
        if (list is not { Ok: true }) return;
        _repo = repo;
        Rows = list.Releases;
        Selected = null;
        if (NewTag.Length == 0) NewTag = ReleaseActions.NextTag(list.Releases.Select(r => r.Tag));
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private void Open()
    {
        if (_host.GitHubRepoFullName is { } repo) _host.Launcher.OpenUrl(ReleaseActions.Link(repo, Selected?.Tag));
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task CopyLinkAsync()
    {
        if (_repo is not { } repo || Selected is not { } rel) return;
        var ok = await _host.Dialogs.CopyTextAsync(ReleaseActions.Link(repo, rel.Tag));
        _host.AddLog(ok ? "Link copied." : "Could not copy the link.");
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task DownloadAsync()
    {
        if (_repo is not { } repo || Selected is not { } rel) return;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "GitDock Builds");
        var folder = ReleaseActions.FreeFolder(root, repo, rel.Tag);
        RepoActionResult? result = null;
        await _host.RunJobAsync("Download release files", () =>
        {
            result = new ReleaseActions(GhClient.CreateRunner()).Download(repo, rel.Tag, folder);
            return result.Message;
        });
        if (result is { Ok: true }) _host.Launcher.OpenFolder(folder);
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task UploadAsync()
    {
        if (_repo is not { } repo || Selected is not { } rel) return;
        var files = await _host.Dialogs.PickFilesAsync("Files to add to the release");
        if (files.Count == 0) return;
        await _host.RunJobAsync("Add files to release",
            () => new ReleaseActions(GhClient.CreateRunner()).Upload(repo, rel.Tag, files).Message);
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task EditAsync()
    {
        if (_repo is not { } repo || Selected is not { } rel) return;
        ReleaseDetails? details = null;
        await _host.RunJobAsync("Read release", () =>
        {
            details = new ReleaseActions(GhClient.CreateRunner()).Details(repo, rel.Tag);
            return details.Message;
        });
        if (details is not { Ok: true }) return;
        _editTag = rel.Tag;
        EditHeading = "Edit " + rel.Tag;
        EditTitle = details.Title;
        EditNotes = details.Notes.Replace("\r\n", "\n");
        EditDraft = details.Draft;
        EditPrerelease = details.Prerelease;
        IsEditing = true;
        SaveEditCommand.NotifyCanExecuteChanged();
    }

    private bool CanSaveEdit() => !_host.IsBusy && IsEditing && _editTag != null && _repo != null;

    partial void OnIsEditingChanged(bool value) => SaveEditCommand.NotifyCanExecuteChanged();

    [RelayCommand(CanExecute = nameof(CanSaveEdit))]
    private async Task SaveEditAsync()
    {
        if (_repo is not { } repo || _editTag is not { } tag) return;
        var (title, notes, draft, pre) = (EditTitle, EditNotes, EditDraft, EditPrerelease);
        RepoManageResult? result = null;
        await _host.RunJobAsync("Save release", () =>
        {
            result = new ReleaseActions(GhClient.CreateRunner()).Edit(repo, tag, title, notes, draft, pre);
            return result.Message;
        });
        if (result is not { Ok: true }) return;
        CloseEdit();
        await RefreshAsync();
    }

    [RelayCommand]
    private void CancelEdit() => CloseEdit();

    private void CloseEdit()
    {
        IsEditing = false;
        _editTag = null;
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task DeleteAsync()
    {
        if (_repo is not { } repo || Selected is not { } rel) return;
        if (!await _host.Dialogs.ConfirmAsync("Delete release",
                $"Delete release \"{rel.Tag}\" and its tag from {repo}?\nThis cannot be undone.", "Delete"))
            return;
        RepoManageResult? result = null;
        await _host.RunJobAsync("Delete release", () =>
        {
            result = new ReleaseActions(GhClient.CreateRunner()).Delete(repo, rel.Tag);
            return result.Message;
        });
        if (result is { Ok: true })
        {
            if (_editTag == rel.Tag) CloseEdit();
            await RefreshAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task CleanOldAsync()
    {
        if (_host.GitHubRepoFullName is not { } repo) return;
        if (!int.TryParse(KeepText.Trim(), out var keep) || keep < 0)
        {
            _host.AddLog("Please type a number for how many builds to keep.");
            return;
        }
        OldBuilds? found = null;
        await _host.RunJobAsync("Look for old builds", () =>
        {
            found = new ReleaseActions(GhClient.CreateRunner()).FindOldBuilds(repo, keep);
            return found.Message;
        });
        if (found is not { Ok: true, Tags.Count: > 0 }) return;
        var old = found.Tags;
        if (!await _host.Dialogs.ConfirmAsync("Clean old builds",
                $"Delete {old.Count} old build releases (and their tags) from {repo}?\nThe newest {keep} stay.", "Delete"))
            return;
        CleanResult? cleaned = null;
        await _host.RunCancellableJobAsync("Clean old builds", ct =>
        {
            cleaned = new ReleaseActions(GhClient.CreateRunner()).DeleteAll(repo, old, tag => _host.AddLog("Deleting " + tag + "..."), ct);
            foreach (var failure in cleaned.Failures) _host.AddLog("Could not delete " + failure);
            return $"Deleted {cleaned.Deleted} old build releases.";
        });
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task AttachFilesAsync()
    {
        var files = await _host.Dialogs.PickFilesAsync("Files to attach to the new release");
        if (files.Count == 0) return;
        _attached = files;
        AttachedText = files.Count == 1 ? "1 file attached: " + Path.GetFileName(files[0]) : $"{files.Count} files attached.";
    }

    [RelayCommand]
    private void ClearFiles()
    {
        _attached = [];
        AttachedText = "No files attached.";
    }

    private bool CanPublish() => !_host.IsBusy && _host.GitHubRepoFullName != null;

    [RelayCommand(CanExecute = nameof(CanPublish))]
    private async Task PublishAsync()
    {
        if (_host.GitHubRepoFullName is not { } repo) return;
        if (ReleaseActions.CheckTag(NewTag) is { } problem)
        {
            _host.AddLog(problem);
            return;
        }
        var form = new ReleaseForm(NewTag, NewTitle, NewNotes, NewGenerate, NewDraft, NewPrerelease);
        var files = _attached;
        RepoManageResult? result = null;
        await _host.RunJobAsync("Publish release", () =>
        {
            result = new ReleaseActions(GhClient.CreateRunner()).Create(repo, form, files);
            return result.Message;
        });
        if (result is not { Ok: true }) return;
        NewTag = "";
        NewTitle = "";
        NewNotes = "";
        NewGenerate = NewDraft = NewPrerelease = false;
        ClearFiles();
        await RefreshAsync();
    }

    public override void OnSessionReset()
    {
        Rows = [];
        Selected = null;
        _repo = null;
        CloseEdit();
        NewTag = "";
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IShellHost.GitHubRepoFullName) && _host.GitHubRepoFullName != _repo)
            OnSessionReset();
        if (e.PropertyName is not (nameof(IShellHost.IsBusy) or nameof(IShellHost.GitHubRepoFullName))) return;
        RefreshCommand.NotifyCanExecuteChanged();
        OpenCommand.NotifyCanExecuteChanged();
        CopyLinkCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
        UploadCommand.NotifyCanExecuteChanged();
        EditCommand.NotifyCanExecuteChanged();
        SaveEditCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        CleanOldCommand.NotifyCanExecuteChanged();
        PublishCommand.NotifyCanExecuteChanged();
    }
}
