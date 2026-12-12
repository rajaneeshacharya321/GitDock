using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Repos;

public sealed record RepoRow(string Name, string Details, string Description, string Url);

/// <summary>Repositories: pick an owner, list, open on GitHub (REPO-01).</summary>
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
    [NotifyCanExecuteChangedFor(nameof(CloneCommand))]
    private RepoRow? _selected;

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
                    $"https://github.com/{owner}/{r.Name}"))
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

    public override void OnSessionReset()
    {
        Owners = [];
        Owner = null;
        Rows = [];
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IShellHost.IsBusy)) return;
        LoadCommand.NotifyCanExecuteChanged();
        CreateCommand.NotifyCanExecuteChanged();
        CloneCommand.NotifyCanExecuteChanged();
    }
}
